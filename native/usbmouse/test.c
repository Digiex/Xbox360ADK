// hid_mouse.c on a PC: `make test`. The descriptors are written out from the HID specification's items (HID 1.11, 6.2.2
// and appendix E.10), in the shapes mice and keyboard-and-mouse receivers use.
#include <stdio.h>
#include <string.h>

#include "hid_mouse.h"

static int failed;

static void check(const char *name, bool passed)
{
	printf("%s: %s\n", passed ? "PASS" : "FAIL", name);
	failed += !passed;
}

// A receiver: interface 0 a keyboard, interface 1 a mouse.
static const uint8_t combo[] = {
	9, 2, 59, 0, 2, 1, 0, 0xA0, 49,
	9, 4, 0, 0, 1, 3, 1, 1, 0, 9, 0x21, 0x11, 1, 0, 1, 0x22, 65, 0, 7, 5, 0x81, 3, 8, 0, 10,
	9, 4, 1, 0, 1, 3, 1, 2, 0, 9, 0x21, 0x11, 1, 0, 1, 0x22, 0x94, 0, 7, 5, 0x82, 3, 20, 0, 2,
};

// The specification's own mouse, with a wheel after Y.
static const uint8_t plain[] = {
	0x05, 1, 0x09, 2, 0xA1, 1, 0x09, 1, 0xA1, 0,
	0x05, 9, 0x19, 1, 0x29, 3, 0x15, 0, 0x25, 1, 0x95, 3, 0x75, 1, 0x81, 2, 0x95, 1, 0x75, 5, 0x81, 1,
	0x05, 1, 0x09, 0x30, 0x09, 0x31, 0x09, 0x38, 0x15, 0x81, 0x25, 0x7F, 0x75, 8, 0x95, 3, 0x81, 6,
	0xC0, 0xC0,
};

// Reports with IDs: keys the mouse's interface carries in report 1, the mouse in report 2 with 16 buttons, X and Y of
// 12 bits, a wheel and a sideways wheel; then a system-control report.
static const uint8_t receiver[] = {
	0x05, 0x0C, 0x09, 1, 0xA1, 1, 0x85, 1, 0x15, 0, 0x26, 0xFF, 3, 0x19, 0, 0x2A, 0xFF, 3, 0x75, 16, 0x95, 1, 0x81, 0,
	0xC0,
	0x05, 1, 0x09, 2, 0xA1, 1, 0x85, 2, 0x09, 1, 0xA1, 0,
	0x05, 9, 0x19, 1, 0x29, 16, 0x15, 0, 0x25, 1, 0x95, 16, 0x75, 1, 0x81, 2,
	0x05, 1, 0x16, 1, 0xF8, 0x26, 0xFF, 7, 0x75, 12, 0x95, 2, 0x09, 0x30, 0x09, 0x31, 0x81, 6,
	0x15, 0x81, 0x25, 0x7F, 0x75, 8, 0x95, 1, 0x09, 0x38, 0x81, 6,
	0x05, 0x0C, 0x0A, 0x38, 2, 0x95, 1, 0x81, 6,
	0xC0, 0xC0,
	0x05, 1, 0x09, 0x80, 0xA1, 1, 0x85, 3, 0x19, 0x81, 0x29, 0x83, 0x75, 1, 0x95, 3, 0x81, 2, 0x95, 5, 0x81, 1, 0xC0,
};

// A tablet's absolute X and Y: not a mouse to read as one.
static const uint8_t absolute[] = {
	0x05, 1, 0x09, 2, 0xA1, 1, 0x09, 0x30, 0x09, 0x31, 0x75, 16, 0x95, 2, 0x81, 2, 0xC0,
};

int main(void)
{
	HidMouseInterface mouse;
	check("the receiver's mouse is interface 1, endpoint 82, 20 bytes, every 2, a 148 byte descriptor",
		sizeof combo == 59 && hid_find_mouse(combo, sizeof combo, &mouse) && mouse.interface_number == 1
			&& mouse.endpoint_address == 0x82 && mouse.max_packet == 20 && mouse.interval == 2
			&& mouse.report_descriptor_bytes == 148);
	check("a keyboard alone has no mouse", !hid_find_mouse(combo, 34, &mouse));
	bool cut = false;
	for (uint32_t bytes = 0; bytes < sizeof combo; bytes++)
		cut |= hid_find_mouse(combo, bytes, &mouse);
	check("a configuration cut short has no mouse", !cut);
	const uint8_t stuck[] = { 0, 4, 0, 0 };
	check("a descriptor of length 0 ends the search", !hid_find_mouse(stuck, sizeof stuck, &mouse));

	HidMouseLayout layout;
	HidMouseReport report;
	check("the plain mouse's layout", hid_parse_layout(plain, sizeof plain, &layout) && layout.report_id == 0
		&& layout.button_count == 3 && layout.buttons_bit == 0 && layout.x.bit == 8 && layout.y.bit == 16
		&& layout.wheel.bit == 24 && layout.wheel.bits == 8);
	HidMouseLayout boot;
	hid_boot_layout(&boot);
	check("the boot layout is the plain mouse's", memcmp(&boot, &layout, sizeof boot) == 0);
	const uint8_t moved[] = { 5, 0xFF, 0x7F, 0x80 };
	check("the plain mouse's report", hid_read_report(&layout, moved, 4, &report) && report.buttons == 5
		&& report.x == -1 && report.y == 127 && report.wheel == -128);
	check("without the wheel's byte the wheel is 0",
		hid_read_report(&layout, moved, 3, &report) && report.y == 127 && report.wheel == 0);
	check("two bytes aren't a report", !hid_read_report(&layout, moved, 2, &report));

	check("the receiver's layout", hid_parse_layout(receiver, sizeof receiver, &layout) && layout.report_id == 2
		&& layout.button_count == 16 && layout.buttons_bit == 8 && layout.x.bit == 24 && layout.x.bits == 12
		&& layout.y.bit == 36 && layout.y.bits == 12 && layout.wheel.bit == 48 && layout.wheel.bits == 8);
	// X -2 (0xFFE) and Y 0x123 share the middle byte.
	const uint8_t packed[] = { 2, 0x01, 0x80, 0xFE, 0x3F, 0x12, 0x01, 0 };
	check("the receiver's report", hid_read_report(&layout, packed, sizeof packed, &report)
		&& report.buttons == 0x8001 && report.x == -2 && report.y == 0x123 && report.wheel == 1);
	const uint8_t key[] = { 1, 0xE9, 0 };
	check("another report's bytes aren't the mouse's", !hid_read_report(&layout, key, sizeof key, &report));

	check("absolute X and Y aren't a mouse's", !hid_parse_layout(absolute, sizeof absolute, &layout));

	// Any bytes at all: no read outside the buffer (built with -fsanitize=address,undefined).
	uint32_t seed = 1;
	for (int round = 0; round < 200000; round++) {
		uint8_t noise[96];
		memcpy(noise, receiver, sizeof noise);
		for (int i = 0; i < 6; i++) {
			seed = seed * 1103515245 + 12345;
			noise[(seed >> 8) % sizeof noise] = seed >> 16;
		}
		const uint32_t bytes = (seed >> 20) % (sizeof noise + 1);
		if (hid_parse_layout(noise, bytes, &layout))
			hid_read_report(&layout, noise, bytes, &report);
		hid_find_mouse(noise, bytes, &mouse);
	}
	check("200000 damaged descriptors", true);
	printf("%d failed\n", failed);
	return failed != 0;
}
