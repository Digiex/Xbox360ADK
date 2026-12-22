// What a USB mouse says of itself, read out of its descriptors, and its reports by that. Plain C on bytes, with no
// kernel call, no floating point and no library call: usb_mouse.c runs it in a DPC, and test.c on a PC.
#ifndef HID_MOUSE_H
#define HID_MOUSE_H

#include <stdbool.h>
#include <stdint.h>

// The mouse's interface, from the configuration descriptor (USB 2.0, 9.6; HID 1.11, 6.2.1).
typedef struct {
	uint8_t interface_number;
	uint8_t endpoint_address;
	uint8_t interval;
	uint16_t max_packet;
	uint16_t report_descriptor_bytes;
} HidMouseInterface;

typedef struct {
	uint16_t bit;
	uint8_t bits;
} HidField;

// Where a report holds what (HID 1.11, 6.2.2). A field of 0 bits isn't there.
typedef struct {
	// 0: the device's reports have no ID byte.
	uint8_t report_id;
	uint8_t button_count;
	uint16_t buttons_bit;
	HidField x, y, wheel;
} HidMouseLayout;

typedef struct {
	// Bit 0 left, bit 1 right, bit 2 middle, then the mouse's others.
	uint16_t buttons;
	int16_t x, y, wheel;
} HidMouseReport;

// Finds the interface that is a boot mouse (class 3, protocol 2) with an interrupt IN endpoint.
bool hid_find_mouse(const uint8_t *configuration, uint32_t bytes, HidMouseInterface *mouse);
// Finds the report with relative X and Y inside a mouse's collection.
bool hid_parse_layout(const uint8_t *descriptor, uint32_t bytes, HidMouseLayout *layout);
// The layout of the boot protocol: three buttons, X, Y, and the wheel most mice add.
void hid_boot_layout(HidMouseLayout *layout);
// Reads one report; false when it's another report's or too short. A wheel past the report's end reads as 0.
bool hid_read_report(const HidMouseLayout *layout, const uint8_t *report, uint32_t bytes, HidMouseReport *mouse);

#endif
