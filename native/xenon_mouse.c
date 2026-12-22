// The USB mouse for an app: usbmouse's driver behind functions the kit P/Invokes (Adk360.Platform's ConsoleMouse.cs).
// The input thread calls all but the stop.
//
// The driver lets the mouse go before the title ends, whichever way that is: xenon_mouse_stop as the app ends itself, and
// a routine of the kernel's title-terminate list as another title, the dashboard or the Guide's Xbox Home takes its place.
#include <stdbool.h>
#include <stdint.h>

#include "usbmouse/usb_mouse.h"
#include "xsdk/kernel.h"
#include "xsdk/log.h"

int mono_xsdk_pinvoke_register(const char *module, const char *name, void *address);

enum {
	// The input thread reads every 8 ms: a mouse is looked for four times a second.
	READS_A_LOOK = 32,
	REPORT_INTS = 4,
};

static EX_TITLE_TERMINATE_REGISTRATION registration;
static bool registered, started;
static uint32_t reads;
static UsbMouseState logged_state;

static void unregister(void)
{
	if (__atomic_exchange_n(&registered, false, __ATOMIC_ACQ_REL))
		ExRegisterTitleTerminateNotification(&registration, 0);
}

// On a thread of the console's, with the title's frozen. The registration comes out, or the next title's start would find
// it in memory that's gone.
static void on_terminate(void)
{
	if (__atomic_exchange_n(&started, false, __ATOMIC_ACQ_REL))
		usb_mouse_stop();
	unregister();
}

// 0, or an NTSTATUS where the kernel isn't one the driver knows (or is Xenia's): there's no mouse then.
int xenon_mouse_start(void)
{
	const int32_t status = usb_mouse_start();
	if (status < 0) {
		xsdk_log_write("mouse: none on this kernel (0x%08X)", (unsigned)status);
		return status;
	}
	reads = 0;
	logged_state = USB_MOUSE_NONE;
	registration.notification_routine = on_terminate;
	registration.priority = 0;
	__atomic_store_n(&registered, true, __ATOMIC_RELEASE);
	ExRegisterTitleTerminateNotification(&registration, 1);
	__atomic_store_n(&started, true, __ATOMIC_RELEASE);
	return 0;
}

// Copies up to `count` reports, oldest first: buttons (bit 0 left, 1 right, 2 middle, 3 back, 4 forward), x, y and wheel.
// How many there were, or -1 where there's no mouse to read.
int xenon_mouse_read(int32_t *reports, int count)
{
	if (!__atomic_load_n(&started, __ATOMIC_ACQUIRE))
		return -1;
	usb_mouse_poll(reads++ % READS_A_LOOK == 0);
	const UsbMouseState state = usb_mouse_state();
	if (state != logged_state && state != USB_MOUSE_ASKING) {
		UsbMouseInfo info;
		usb_mouse_info(&info);
		if (state == USB_MOUSE_NONE)
			xsdk_log_write("mouse: unplugged");
		else if (state == USB_MOUSE_FAILED)
			xsdk_log_write("mouse: %04X:%04X can't be read: %s: 0x%08X", info.vendor, info.product, info.step,
				(unsigned)info.status);
		else
			xsdk_log_write("mouse: %04X:%04X, read by the %s in the %s protocol", info.vendor, info.product,
				state == USB_MOUSE_READING ? "app" : "kernel", info.boot_protocol ? "boot" : "report");
		logged_state = state;
	}
	int read = 0;
	HidMouseReport report;
	while (read < count && usb_mouse_read(&report)) {
		int32_t *const out = reports + REPORT_INTS * read++;
		out[0] = report.buttons;
		out[1] = report.x;
		out[2] = report.y;
		out[3] = report.wheel;
	}
	return read || state == USB_MOUSE_READING || state == USB_MOUSE_KERNEL_READING ? read : -1;
}

void xenon_mouse_stop(void)
{
	if (__atomic_exchange_n(&started, false, __ATOMIC_ACQ_REL) && !usb_mouse_stop())
		xsdk_log_write("mouse: the kernel still holds a request of ours");
	unregister();
}

int adk_mouse_register(void)
{
	static const struct {
		const char *name;
		void *address;
	} functions[] = {
		{ "xenon_mouse_start", (void *)xenon_mouse_start },
		{ "xenon_mouse_read", (void *)xenon_mouse_read },
		{ "xenon_mouse_stop", (void *)xenon_mouse_stop },
	};
	for (uint32_t i = 0; i < sizeof functions / sizeof functions[0]; i++) {
		if (mono_xsdk_pinvoke_register("__Internal", functions[i].name, functions[i].address) != 0)
			return -1;
	}
	return 0;
}
