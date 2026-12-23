// The kernel's USB driver claims a mouse that's plugged in, in a slot of its own beside the keyboard's. A console's
// kernel does no more with it: HidReadMouseChanges says that there is one and never what it did. A development
// kernel reads it. So where the kernel reads the mouse this takes the kernel's reports, and where it doesn't it opens
// the mouse's interrupt endpoint in the kernel's slot and reads it itself. Nothing in the kernel is patched, no driver
// is registered, a mouse plugged in before the title started works, and a keyboard on the same receiver stays the
// kernel's (docs/usb-mouse.md).
//
// The kernel's USB driver takes no locks: all its calls are made from DPCs on one hardware thread. So everything here
// that touches it or the slot runs there too, called by KeCallAndWaitForDpcRoutine or as a transfer's completion. A DPC
// has no floating-point or VMX state: this file is built without either, and the Makefile checks it.
#include "usb_mouse.h"

#include <stddef.h>

#include "xsdk/kernel.h"

enum {
	// xboxkrnl.exe's ordinals (xenia:src/xenia/kernel/xboxkrnl/xboxkrnl_table.inc).
	ORDINAL_HID_READ_MOUSE_CHANGES = 0x273,
	ORDINAL_USBD_CANCEL_ASYNC_TRANSFER = 0x2E5,
	ORDINAL_USBD_OPEN_ENDPOINT = 0x2EB,
	ORDINAL_USBD_QUEUE_ASYNC_TRANSFER = 0x2EC,
	ORDINAL_USBD_QUEUE_CLOSE_ENDPOINT = 0x2EE,
	ORDINAL_KE_CALL_AND_WAIT_FOR_DPC_ROUTINE = 0x376,

	USBD_PROCESSOR = 2,
	TRANSFER_INTERRUPT = 3,

	REQUEST_GET_DESCRIPTOR = 6,
	REQUEST_SET_PROTOCOL = 0x0B,
	PROTOCOL_BOOT = 0,
	PROTOCOL_REPORT = 1,
	FROM_DEVICE = 0x80,
	FROM_INTERFACE = 0x81,
	TO_INTERFACE = 0x21,
	DESCRIPTOR_DEVICE = 0x100,
	DESCRIPTOR_CONFIGURATION = 0x200,
	DESCRIPTOR_REPORT = 0x2200,

	DEVICE_BYTES = 18,
	CONFIGURATION_HEAD_BYTES = 9,
	MAX_DESCRIPTOR_BYTES = 1024,
	MAX_PACKET_BYTES = 64,
	QUEUED_REPORTS = 128,
	// In a row, before the mouse is left alone. A mouse being unplugged fails a few before the kernel says it's gone.
	MAX_ERRORS = 32,

	// The kernels whose slot is known to be laid out as MouseSlot.
	FIRST_BUILD = 17489,
	LAST_BUILD = 17559,

	POLL_MS = 10,
	STOP_POLLS = 100,

	STATUS_NOT_FOUND_HERE = (int32_t)0xC0000225,
	STATUS_WRONG_KERNEL = (int32_t)0xC0000059,
	STATUS_IN_USE = (int32_t)0xC00000A2,
};

typedef struct Transfer Transfer;
typedef void TransferDone(Transfer *transfer, int32_t status);

// A request to the kernel's USB driver, as hiddriver360 and Xbox360-Series-Controllers-Native describe it
// (docs/usb-mouse.md, "Sources").
struct Transfer {
	uint32_t endpoint;
	TransferDone *done;
	// The endpoint again, for the request about to be queued.
	uint32_t queued_endpoint;
	uint32_t link;
	uint8_t flags;
	uint8_t written_by_usbd[3];
	void *buffer;
	uint32_t length;
};

typedef struct {
	Transfer transfer;
	uint32_t reserved;
	// The setup packet, whose 16-bit fields are little-endian.
	uint8_t request_type, request;
	uint8_t value[2], index[2], length[2];
} ControlTransfer;

// The kernel's own record of its mouse.
typedef struct {
	void *node;
	// `endpoint` is the mouse's interrupt endpoint, 0 while it isn't open. The kernel closes it as the mouse leaves.
	Transfer interrupt;
	uint32_t reserved_20;
	// `endpoint` is the device's default endpoint, which the kernel opens for every mouse.
	ControlTransfer control;
	uint8_t reserved_4c[0x20];
	void *queue;
	uint8_t claimed;
	uint8_t connected;
	uint8_t kernel_reads;
	uint8_t leaving;
	uint8_t closing;
	uint8_t reserved_75[3];
} MouseSlot;

_Static_assert(sizeof(Transfer) == 0x1C && sizeof(ControlTransfer) == 0x28, "the kernel's transfer blocks");
_Static_assert(offsetof(MouseSlot, interrupt) == 4 && offsetof(MouseSlot, control) == 0x24
	&& offsetof(MouseSlot, queue) == 0x6C && offsetof(MouseSlot, connected) == 0x71
	&& offsetof(MouseSlot, leaving) == 0x73, "the kernel's mouse slot");

typedef void DpcRoutine(void *dpc, void *context, void *argument_1, void *argument_2);

static struct {
	int32_t (*read_mouse_changes)(uint32_t unused, uint8_t *buttons, int16_t *x, int16_t *y, int16_t *wheel);
	void (*cancel)(void *transfer);
	int32_t (*open_endpoint)(void *node, uint32_t type, uint32_t address, uint32_t max_packet, uint32_t interval,
		Transfer *transfer);
	void (*queue)(void *node, void *transfer);
	void (*queue_close)(void *node, Transfer *transfer);
	void (*call_on_processor)(DpcRoutine *routine, void *context, uint32_t processor, void *argument_1,
		void *argument_2);
} kernel;

static volatile MouseSlot *slot;

// All of this is the DPC's, but for the reports' tail.
static UsbMouseInfo info;
static enum { ASK_DEVICE, ASK_CONFIGURATION_HEAD, ASK_CONFIGURATION, ASK_REPORTS, ASK_REPORT_PROTOCOL, ASK_BOOT } asking;
static ControlTransfer control;
static Transfer interrupt, closing;
static volatile bool control_queued, interrupt_queued, close_queued, stopping;
static uint32_t endpoint;
static uint32_t errors_in_a_row;
static HidMouseReport queue[QUEUED_REPORTS];
static uint32_t queue_head, queue_tail;

// The USB controller writes these. Each lies within a page, so a transfer is one piece.
static uint8_t descriptor[MAX_DESCRIPTOR_BYTES] __attribute__((aligned(MAX_DESCRIPTOR_BYTES)));
static uint8_t packet[MAX_PACKET_BYTES] __attribute__((aligned(128)));
static uint8_t configuration[MAX_DESCRIPTOR_BYTES], report_descriptor[MAX_DESCRIPTOR_BYTES];

static void control_done(Transfer *transfer, int32_t status);
static void interrupt_done(Transfer *transfer, int32_t status);

static bool here(void)
{
	return slot->connected && !slot->leaving;
}

static void fail(int32_t status)
{
	info.status = status;
	info.state = USB_MOUSE_FAILED;
}

static void ask(const char *step, uint8_t type, uint8_t request, uint16_t value, uint16_t index, uint16_t length)
{
	info.step = step;
	control.transfer.endpoint = slot->control.transfer.endpoint;
	control.transfer.queued_endpoint = control.transfer.endpoint;
	control.transfer.done = control_done;
	control.transfer.flags = 1;
	// With a buffer there's a data stage, even one of no bytes, which a request without data never ends.
	control.transfer.buffer = length ? descriptor : NULL;
	control.transfer.length = length;
	control.request_type = type;
	control.request = request;
	control.value[0] = value;
	control.value[1] = value >> 8;
	control.index[0] = index;
	control.index[1] = index >> 8;
	control.length[0] = length;
	control.length[1] = length >> 8;
	for (uint32_t i = 0; i < length; i++)
		descriptor[i] = 0;
	control_queued = true;
	kernel.queue(slot->node, &control);
}

static void queue_interrupt(void)
{
	interrupt.queued_endpoint = interrupt.endpoint;
	interrupt.done = interrupt_done;
	interrupt.flags = 1;
	interrupt.buffer = packet;
	interrupt.length = info.interface.max_packet;
	interrupt_queued = true;
	kernel.queue(slot->node, &interrupt);
}

static void read_reports(void)
{
	if (slot->kernel_reads) {
		info.step = "take the kernel's reports";
		info.state = USB_MOUSE_KERNEL_READING;
		return;
	}
	info.step = "open the interrupt endpoint";
	if (slot->interrupt.endpoint) {
		fail(STATUS_IN_USE);
		return;
	}
	const int32_t status = kernel.open_endpoint(slot->node, TRANSFER_INTERRUPT, info.interface.endpoint_address,
		info.interface.max_packet, info.interface.interval, &interrupt);
	if (status < 0) {
		fail(status);
		return;
	}
	endpoint = interrupt.endpoint;
	// From here the kernel closes it should the mouse be unplugged.
	slot->interrupt.endpoint = endpoint;
	info.status = 0;
	info.state = USB_MOUSE_READING;
	errors_in_a_row = 0;
	queue_interrupt();
}

static void copy(uint8_t *to, const uint8_t *from, uint32_t bytes)
{
	for (uint32_t i = 0; i < bytes; i++)
		to[i] = from[i];
}

static bool same_field(HidField a, HidField b)
{
	return a.bit == b.bit && a.bits == b.bits;
}

static bool is_boot_layout(const HidMouseLayout *layout)
{
	HidMouseLayout boot;
	hid_boot_layout(&boot);
	return layout->report_id == 0 && layout->buttons_bit == boot.buttons_bit && same_field(layout->x, boot.x)
		&& same_field(layout->y, boot.y) && (layout->wheel.bits == 0 || same_field(layout->wheel, boot.wheel));
}

static void control_done(Transfer *transfer, int32_t status)
{
	(void)transfer;
	control_queued = false;
	if (stopping || !here())
		return;
	info.status = status;
	// A mouse that refuses to change its protocol has only the one its descriptor tells of.
	if (status < 0 && asking != ASK_REPORT_PROTOCOL) {
		fail(status);
		return;
	}
	switch (asking) {
	case ASK_DEVICE:
		info.vendor = descriptor[8] | descriptor[9] << 8;
		info.product = descriptor[10] | descriptor[11] << 8;
		asking = ASK_CONFIGURATION_HEAD;
		ask("read the configuration's size", FROM_DEVICE, REQUEST_GET_DESCRIPTOR, DESCRIPTOR_CONFIGURATION, 0,
			CONFIGURATION_HEAD_BYTES);
		break;
	case ASK_CONFIGURATION_HEAD: {
		const uint32_t bytes = descriptor[2] | descriptor[3] << 8;
		info.configuration_bytes = bytes < MAX_DESCRIPTOR_BYTES ? bytes : MAX_DESCRIPTOR_BYTES;
		if (info.configuration_bytes < CONFIGURATION_HEAD_BYTES) {
			fail(STATUS_NOT_FOUND_HERE);
			break;
		}
		asking = ASK_CONFIGURATION;
		ask("read the configuration", FROM_DEVICE, REQUEST_GET_DESCRIPTOR, DESCRIPTOR_CONFIGURATION, 0,
			info.configuration_bytes);
		break;
	}
	case ASK_CONFIGURATION:
		copy(configuration, descriptor, info.configuration_bytes);
		if (!hid_find_mouse(configuration, info.configuration_bytes, &info.interface)
			|| info.interface.max_packet > MAX_PACKET_BYTES) {
			info.step = "find the mouse in the configuration";
			fail(STATUS_NOT_FOUND_HERE);
			break;
		}
		info.report_descriptor_bytes = info.interface.report_descriptor_bytes;
		asking = ASK_REPORTS;
		if (info.report_descriptor_bytes && info.report_descriptor_bytes <= MAX_DESCRIPTOR_BYTES) {
			ask("read the report descriptor", FROM_INTERFACE, REQUEST_GET_DESCRIPTOR, DESCRIPTOR_REPORT,
				info.interface.interface_number, info.report_descriptor_bytes);
			break;
		}
		info.report_descriptor_bytes = 0;
		__attribute__((fallthrough));
	case ASK_REPORTS:
		copy(report_descriptor, descriptor, info.report_descriptor_bytes);
		if (hid_parse_layout(report_descriptor, info.report_descriptor_bytes, &info.layout)
			&& (!slot->kernel_reads || is_boot_layout(&info.layout))) {
			if (slot->kernel_reads) {
				read_reports();
				break;
			}
			// The kernel asked for the boot protocol as the mouse came, also where it doesn't read it. Its reports have
			// no report ID and other fields than the descriptor's.
			asking = ASK_REPORT_PROTOCOL;
			ask("ask for the report protocol", TO_INTERFACE, REQUEST_SET_PROTOCOL, PROTOCOL_REPORT,
				info.interface.interface_number, 0);
			break;
		}
		// The kernel that reads mice takes every report for a boot one, so it would misread one with a report ID.
		asking = ASK_BOOT;
		ask("ask for the boot protocol", TO_INTERFACE, REQUEST_SET_PROTOCOL, PROTOCOL_BOOT, info.interface.interface_number, 0);
		break;
	case ASK_REPORT_PROTOCOL:
		read_reports();
		break;
	case ASK_BOOT:
		hid_boot_layout(&info.layout);
		info.boot_protocol = true;
		read_reports();
		break;
	}
}

static void put_report(const HidMouseReport *report)
{
	const uint32_t tail = __atomic_load_n(&queue_tail, __ATOMIC_ACQUIRE);
	if (queue_head - tail == QUEUED_REPORTS) {
		info.dropped++;
		return;
	}
	queue[queue_head % QUEUED_REPORTS] = *report;
	__atomic_store_n(&queue_head, queue_head + 1, __ATOMIC_RELEASE);
}

static void interrupt_done(Transfer *transfer, int32_t status)
{
	interrupt_queued = false;
	if (stopping || !here())
		return;
	if (status < 0) {
		info.errors++;
		if (++errors_in_a_row == MAX_ERRORS) {
			info.step = "read a report";
			fail(status);
			return;
		}
	} else {
		errors_in_a_row = 0;
		// What came, or what was asked for should the kernel leave the length as it was.
		const uint32_t bytes = transfer->length < info.interface.max_packet ? transfer->length
			: info.interface.max_packet;
		info.last_report_bytes = bytes < sizeof info.last_report ? bytes : sizeof info.last_report;
		copy(info.last_report, packet, info.last_report_bytes);
		HidMouseReport report;
		if (hid_read_report(&info.layout, packet, bytes, &report)) {
			info.reports++;
			put_report(&report);
		} else {
			info.ignored++;
		}
	}
	queue_interrupt();
}

// Starts on a mouse that has come, and forgets one that has left once nothing of ours is queued on it.
static void poll_on_processor(void *dpc, void *context, void *argument_1, void *argument_2)
{
	(void)dpc, (void)context, (void)argument_1, (void)argument_2;
	const bool gone = !here() || (endpoint && slot->interrupt.endpoint != endpoint);
	if (info.state != USB_MOUSE_NONE && gone && !control_queued && !interrupt_queued) {
		info.state = USB_MOUSE_NONE;
		info.boot_protocol = false;
		endpoint = 0;
	}
	if (info.state == USB_MOUSE_NONE && here() && !stopping && slot->control.transfer.endpoint) {
		info.state = USB_MOUSE_ASKING;
		info.reports = info.errors = info.ignored = info.dropped = 0;
		info.vendor = info.product = 0;
		info.configuration_bytes = info.report_descriptor_bytes = 0;
		asking = ASK_DEVICE;
		ask("read the device descriptor", FROM_DEVICE, REQUEST_GET_DESCRIPTOR, DESCRIPTOR_DEVICE, 0, DEVICE_BYTES);
	}
}

static void close_done(Transfer *transfer, int32_t status)
{
	(void)transfer, (void)status;
	close_queued = false;
}

static void stop_on_processor(void *dpc, void *context, void *argument_1, void *argument_2)
{
	(void)dpc, (void)context, (void)argument_1, (void)argument_2;
	stopping = true;
	if (control_queued)
		kernel.cancel(&control);
	// Where the mouse is leaving, the kernel closes the endpoint. Closing it ends the request queued on it.
	if (endpoint && here() && slot->interrupt.endpoint == endpoint) {
		slot->interrupt.endpoint = 0;
		closing.queued_endpoint = endpoint;
		closing.done = close_done;
		close_queued = true;
		kernel.queue_close(slot->node, &closing);
	}
	endpoint = 0;
}

// The slot's address, which HidReadMouseChanges builds with a lis and an addi, then uses at 0x60 (its lock) and 0x71
// (connected). NULL where the code isn't that.
static volatile MouseSlot *find_slot(const uint32_t *code)
{
	uint32_t high[32] = { 0 };
	uint32_t base = 0, address = 0;
	bool lock = false, connected = false;
	for (uint32_t i = 0; i < 24; i++) {
		const uint32_t opcode = code[i] >> 26;
		const uint32_t d = code[i] >> 21 & 31, a = code[i] >> 16 & 31;
		const uint32_t immediate = (uint32_t)(int32_t)(int16_t)code[i];
		if (opcode == 15 && a == 0) {
			high[d] = immediate << 16;
		} else if (opcode == 14 && a && high[a] && !address) {
			address = high[a] + immediate;
			base = d;
		} else if (address && a == base) {
			lock |= opcode == 14 && d == 3 && immediate == 0x60;
			connected |= opcode == 34 && immediate == offsetof(MouseSlot, connected);
		}
	}
	const bool kernel_data = address >= 0x80040000 && address < 0x80400000 && address % 16 == 0;
	return lock && connected && kernel_data ? (volatile MouseSlot *)address : NULL;
}

#ifdef USB_MOUSE_AS_RETAIL
// For a test on a development kernel: has it stop reading the mouse, so that the driver reads it as on a retail one. The
// kernel's own completion asks for the next report unless the mouse is leaving, which it's told until its endpoint has
// closed.
static void taken_from_kernel(Transfer *transfer, int32_t status)
{
	(void)transfer, (void)status;
	slot->kernel_reads = 0;
	slot->leaving = 0;
	close_queued = false;
}

static void take_from_kernel(void *dpc, void *context, void *argument_1, void *argument_2)
{
	(void)dpc, (void)context, (void)argument_1, (void)argument_2;
	if (!slot->connected || !slot->kernel_reads || !slot->interrupt.endpoint)
		return;
	slot->leaving = 1;
	closing.queued_endpoint = slot->interrupt.endpoint;
	closing.done = taken_from_kernel;
	slot->interrupt.endpoint = 0;
	close_queued = true;
	kernel.queue_close(slot->node, &closing);
}
#endif

int32_t usb_mouse_start(void)
{
	if (XboxKrnlVersion->build < FIRST_BUILD || XboxKrnlVersion->build > LAST_BUILD)
		return STATUS_WRONG_KERNEL;
	const struct {
		uint32_t ordinal;
		void **address;
	} imports[] = {
		{ ORDINAL_HID_READ_MOUSE_CHANGES, (void **)&kernel.read_mouse_changes },
		{ ORDINAL_USBD_CANCEL_ASYNC_TRANSFER, (void **)&kernel.cancel },
		{ ORDINAL_USBD_OPEN_ENDPOINT, (void **)&kernel.open_endpoint },
		{ ORDINAL_USBD_QUEUE_ASYNC_TRANSFER, (void **)&kernel.queue },
		{ ORDINAL_USBD_QUEUE_CLOSE_ENDPOINT, (void **)&kernel.queue_close },
		{ ORDINAL_KE_CALL_AND_WAIT_FOR_DPC_ROUTINE, (void **)&kernel.call_on_processor },
	};
	HANDLE module;
	if (XexGetModuleHandle("xboxkrnl.exe", &module) != 0)
		return STATUS_NOT_FOUND_HERE;
	for (uint32_t i = 0; i < sizeof imports / sizeof imports[0]; i++) {
		const int32_t status = XexGetProcedureAddress(module, imports[i].ordinal, imports[i].address);
		if (status < 0)
			return status;
		if (!*imports[i].address)
			return STATUS_NOT_FOUND_HERE;
	}
	volatile MouseSlot *const found = find_slot((const uint32_t *)kernel.read_mouse_changes);
	if (!found)
		return STATUS_WRONG_KERNEL;
	info = (UsbMouseInfo){ .step = "wait for a mouse" };
	info.configuration = configuration;
	info.report_descriptor = report_descriptor;
	stopping = false;
	slot = found;
#ifdef USB_MOUSE_AS_RETAIL
	kernel.call_on_processor(take_from_kernel, NULL, USBD_PROCESSOR, NULL, NULL);
	const int64_t interval = -10000LL * POLL_MS;
	for (uint32_t i = 0; i < STOP_POLLS && close_queued; i++)
		KeDelayExecutionThread(0, 0, &interval);
	if (close_queued)
		return STATUS_IN_USE;
#endif
	return 0;
}

void usb_mouse_poll(bool look)
{
	if (!slot || stopping)
		return;
	if (look)
		kernel.call_on_processor(poll_on_processor, NULL, USBD_PROCESSOR, NULL, NULL);
	if (info.state != USB_MOUSE_KERNEL_READING)
		return;
	for (uint32_t i = 0; i < QUEUED_REPORTS; i++) {
		uint8_t buttons = 0;
		HidMouseReport report = { 0 };
		if (kernel.read_mouse_changes(0, &buttons, &report.x, &report.y, &report.wheel) != 0)
			break;
		report.buttons = buttons;
		info.reports++;
		put_report(&report);
	}
}

bool usb_mouse_read(HidMouseReport *report)
{
	if (queue_tail == __atomic_load_n(&queue_head, __ATOMIC_ACQUIRE))
		return false;
	*report = queue[queue_tail % QUEUED_REPORTS];
	__atomic_store_n(&queue_tail, queue_tail + 1, __ATOMIC_RELEASE);
	return true;
}

UsbMouseState usb_mouse_state(void)
{
	return *(volatile UsbMouseState *)&info.state;
}

void usb_mouse_info(UsbMouseInfo *copy_to)
{
	*copy_to = info;
}

#ifdef USB_MOUSE_TRACE
#define TRACE(...) DbgPrint(__VA_ARGS__)
#else
#define TRACE(...) ((void)0)
#endif

bool usb_mouse_stop(void)
{
	if (!slot)
		return true;
	TRACE("[usbmouse] stop: control %d interrupt %d endpoint %08X\n", control_queued, interrupt_queued, (unsigned)endpoint);
	kernel.call_on_processor(stop_on_processor, NULL, USBD_PROCESSOR, NULL, NULL);
	TRACE("[usbmouse] stop: queued: control %d interrupt %d close %d\n", control_queued, interrupt_queued, close_queued);
	const int64_t interval = -10000LL * POLL_MS;
	uint32_t i = 0;
	for (; i < STOP_POLLS && (control_queued || interrupt_queued || close_queued); i++)
		KeDelayExecutionThread(0, 0, &interval);
	TRACE("[usbmouse] stop: after %u waits: control %d interrupt %d close %d\n", (unsigned)i, control_queued, interrupt_queued, close_queued);
	const bool let_go = !control_queued && !interrupt_queued && !close_queued;
	if (let_go)
		slot = NULL;
	return let_go;
}
