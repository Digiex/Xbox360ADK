// usbmouse: finds the USB mouse, logs what it says and does, and draws a cursor that follows it (docs/usb-mouse.md).
// The screen is grey with no mouse, blue with one, red with one that can't be read; left, right and middle turn the
// cursor green, red and yellow, and the wheel moves the bar at the right. It runs until Back on controller 1, both
// mouse buttons together with the middle one, Xbox Home, or the seconds in seconds.txt beside the .xex.
#include <stdbool.h>
#include <stdio.h>
#include <string.h>

#include "usb_mouse.h"
#include "xsdk/gpu.h"
#include "xsdk/kernel.h"
#include "xsdk/log.h"
#include "xsdk/present.h"
#include "xsdk/terminate.h"
#include "xsdk/texture.h"

enum {
	BUFFERS = 2,
	BEGIN_TIMEOUT_MS = 5000,
	FENCE_TIMEOUT_MS = 1000,
	CURSOR = 24,
	BAR_WIDTH = 16,
	BAR_HEIGHT = 96,
	WHEEL_STEP = 16,
	LOGGED_REPORTS = 200,
	ALL_BUTTONS = 7,
	ORDINAL_XAM_LOADER_LAUNCH_TITLE_EX = 0x1A5,
	SCREEN_NONE = 0xFF303030,
	SCREEN_MOUSE = 0xFF102860,
	SCREEN_FAILED = 0xFF601010,
};

static const char *const state_names[] = { "no mouse", "asking the mouse", "reading", "the kernel is reading", "failed" };

static uint32_t passed_count, failed_count;

static void check(const char *name, bool passed)
{
	xsdk_log_write("%s: %s", passed ? "PASS" : "FAIL", name);
	passed_count += passed;
	failed_count += !passed;
}

static void log_bytes(const char *name, const uint8_t *bytes, uint32_t count)
{
	char line[16 * 3 + 1];
	for (uint32_t at = 0; at < count; at += 16) {
		uint32_t used = 0;
		for (uint32_t i = at; i < count && i < at + 16; i++)
			used += snprintf(line + used, sizeof line - used, " %02X", bytes[i]);
		xsdk_log_write("  %s %03X:%s", name, (unsigned)at, line);
	}
}

static void log_state(const UsbMouseInfo *info)
{
	xsdk_log_write("mouse: %s (%s: 0x%08X)", state_names[info->state], info->step, (unsigned)info->status);
	if (info->state == USB_MOUSE_NONE || info->state == USB_MOUSE_ASKING)
		return;
	xsdk_log_write("mouse: device %04X:%04X, interface %u, endpoint %02X, %u bytes, interval %u, report descriptor %u bytes",
		info->vendor, info->product, info->interface.interface_number, info->interface.endpoint_address,
		info->interface.max_packet, info->interface.interval, info->interface.report_descriptor_bytes);
	log_bytes("configuration", info->configuration, info->configuration_bytes);
	log_bytes("reports", info->report_descriptor, info->report_descriptor_bytes);
	const HidMouseLayout *const l = &info->layout;
	xsdk_log_write("mouse: %s protocol, report %u, %u buttons at %u, x %u+%u, y %u+%u, wheel %u+%u",
		info->boot_protocol ? "boot" : "report", l->report_id, l->button_count, l->buttons_bit, l->x.bit, l->x.bits,
		l->y.bit, l->y.bits, l->wheel.bit, l->wheel.bits);
}

static void draw_block(XsdkTexture *frame, int32_t x, int32_t y, uint32_t width, uint32_t height, uint32_t argb)
{
	static uint32_t pixels[BAR_HEIGHT * CURSOR];
	for (uint32_t i = 0; i < width * height; i++)
		pixels[i] = __builtin_bswap32(argb);
	xsdk_texture_upload_slice_rect(frame, 0, 0, x, y, width, height, pixels, width * sizeof(uint32_t));
}

static int32_t clamp(int32_t value, int32_t limit)
{
	return value < 0 ? 0 : value > limit ? limit : value;
}

static uint32_t seconds_to_run(void)
{
	unsigned seconds = 0;
	FILE *const file = fopen("game:\\seconds.txt", "r");
	if (file) {
		if (fscanf(file, "%u", &seconds) != 1)
			seconds = 0;
		fclose(file);
	}
	return seconds;
}

static uint64_t now_ms(void)
{
	uint64_t time;
	KeQuerySystemTime(&time);
	return time / 10000;
}

static void on_home(void)
{
#ifdef USB_MOUSE_TRACE
	DbgPrint("[usbmouse] the title is ending\n");
#endif
	usb_mouse_stop();
#ifdef USB_MOUSE_TRACE
	DbgPrint("[usbmouse] the terminate routine is done\n");
#endif
}


static bool run(uint32_t width, uint32_t height)
{
	const uint32_t seconds = seconds_to_run();
	const uint64_t start = now_ms();
	int32_t x = width / 2, y = height / 2, wheel = 0;
	uint16_t buttons = 0;
	uint32_t logged = 0, cleared = SCREEN_NONE;
	UsbMouseInfo info, before = { .state = USB_MOUSE_FAILED };
	bool reached = false;
	XsdkTexture frame;
	if (!NT_SUCCESS(xsdk_texture_init(&frame, XSDK_FORMAT_A8R8G8B8, width, height, 1, true)))
		return false;

	for (;;) {
		usb_mouse_poll(true);
		usb_mouse_info(&info);
		if (info.state != before.state)
			log_state(&info);
		before = info;
		reached |= info.state == USB_MOUSE_READING || info.state == USB_MOUSE_KERNEL_READING;

		HidMouseReport report;
		while (usb_mouse_read(&report)) {
			x = clamp(x + report.x, width - CURSOR);
			y = clamp(y + report.y, height - CURSOR);
			wheel = clamp(wheel - report.wheel * WHEEL_STEP, height - BAR_HEIGHT);
			if (logged < LOGGED_REPORTS || report.buttons != buttons || report.wheel) {
				logged++;
				xsdk_log_write("report: buttons %04X, x %d, y %d, wheel %d", report.buttons, report.x, report.y,
					report.wheel);
				if (info.state == USB_MOUSE_READING && logged <= 20)
					log_bytes("bytes", info.last_report, info.last_report_bytes);
			}
			buttons = report.buttons;
		}

		INPUT_STATE pad = { 0 };
		if (XamInputGetState(0, 0, &pad) == ERROR_SUCCESS && pad.gamepad.buttons & INPUT_GAMEPAD_BACK)
			break;
		if ((buttons & ALL_BUTTONS) == ALL_BUTTONS || (seconds && now_ms() - start > seconds * 1000ull))
			break;

		uint32_t address;
		if (!NT_SUCCESS(xsdk_present_begin(&address, BEGIN_TIMEOUT_MS))) {
			xsdk_log_write("usbmouse: no buffer to draw in");
			break;
		}
		const uint32_t screen = info.state == USB_MOUSE_FAILED ? SCREEN_FAILED
			: info.state == USB_MOUSE_NONE ? SCREEN_NONE : SCREEN_MOUSE;
		// The resolve copies the colour the frame before cleared to.
		xsdk_gpu_resolve(address, width, height, screen);
		if (cleared == screen && NT_SUCCESS(xsdk_gpu_wait(xsdk_gpu_fence(), FENCE_TIMEOUT_MS))) {
			xsdk_texture_attach(&frame, xsdk_present_pixels(address));
			draw_block(&frame, width - BAR_WIDTH, wheel, BAR_WIDTH, BAR_HEIGHT, 0xFFC0C0C0);
			draw_block(&frame, x, y, CURSOR, CURSOR, buttons & 1 ? 0xFF20E020 : buttons & 2 ? 0xFFE02020
				: buttons & 4 ? 0xFFE0E020 : 0xFFFFFFFF);
		}
		cleared = screen;
		xsdk_present_end();
	}
	usb_mouse_info(&info);
	xsdk_log_write("mouse: %u reports, %u others, %u errors, %u dropped", (unsigned)info.reports,
		(unsigned)info.ignored, (unsigned)info.errors, (unsigned)info.dropped);
	return reached;
}

// Starts this title again by XAM's own call, which ends it where it stands: no exit, so nothing lets the mouse go first.
static void leave(void)
{
	void (*launch)(const char *path, const char *drive, const char *command_line, uint32_t flags) = NULL;
	HANDLE xam;
	char folder[256];
	snprintf(folder, sizeof folder, "%s", ExLoadedImageName);
	char *const last = strrchr(folder, '\\');
	if (!last || XexGetModuleHandle("xam.xex", &xam) != 0
		|| !NT_SUCCESS(XexGetProcedureAddress(xam, ORDINAL_XAM_LOADER_LAUNCH_TITLE_EX, (void **)&launch)))
		return;
	*last = 0;
	xsdk_log_write("usbmouse: starting %s again with the mouse held", ExLoadedImageName);
	launch(ExLoadedImageName, folder, NULL, 0);
	KeDelayExecutionThread(0, 0, &(const int64_t){ -10000LL * 60000 });
}

int main(void)
{
	xsdk_log_write("usbmouse: kernel %u.%u.%u.%u", XboxKrnlVersion->major, XboxKrnlVersion->minor,
		XboxKrnlVersion->build, XboxKrnlVersion->qfe);
	// mode.txt beside the .xex: "off" leaves the mouse alone, to tell what it changes; "leave" ends by starting another
	// title with the mouse still held, as Xbox Home does.
	char mode[16] = "";
	FILE *const file = fopen("game:\\mode.txt", "r");
	if (file) {
		if (fscanf(file, "%15s", mode) != 1)
			mode[0] = 0;
		fclose(file);
	}
	xsdk_log_write("usbmouse: mode '%s'", mode);
	const int32_t started = strcmp(mode, "off") == 0 ? -1 : usb_mouse_start();
	xsdk_log_write("usbmouse: usb_mouse_start returned 0x%08X", (unsigned)started);
	check("the kernel's mouse slot was found", started >= 0);
	xsdk_on_terminate(on_home);

	uint32_t width = 0, height = 0;
	if (!NT_SUCCESS(xsdk_gpu_open()) || !NT_SUCCESS(xsdk_present_open(XSDK_DISPLAY_720P, BUFFERS, 1, &width, &height))) {
		xsdk_log_write("usbmouse: no display");
		usb_mouse_stop();
		return 1;
	}
	check("a mouse was ready to read", run(width, height));
	if (strcmp(mode, "leave") == 0)
		leave();
	check("the mouse was let go", usb_mouse_stop());
	xsdk_present_close();
	xsdk_gpu_close();
	xsdk_log_write("checks: %u passed, %u failed", (unsigned)passed_count, (unsigned)failed_count);
	return 0;
}
