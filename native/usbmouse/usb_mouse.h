// A USB mouse on the console, for a title built with xsdk (docs/usb-mouse.md).
//
// Call everything but usb_mouse_stop from one thread. usb_mouse_stop takes no lock and calls only the kernel, so it's
// also what a title's xsdk_on_terminate routine calls. It must run before the title ends: until it has, the kernel's USB
// driver writes into the title's memory.
#ifndef USB_MOUSE_H
#define USB_MOUSE_H

#include <stdbool.h>
#include <stdint.h>

#include "hid_mouse.h"

typedef enum {
	USB_MOUSE_NONE,
	// Asking the mouse for its descriptors.
	USB_MOUSE_ASKING,
	// Reports come in: read by us, or by the kernel where it reads mice itself.
	USB_MOUSE_READING,
	USB_MOUSE_KERNEL_READING,
	// It's plugged in and can't be read; `status` and `step` say why. Unplugging it starts over.
	USB_MOUSE_FAILED,
} UsbMouseState;

typedef struct {
	UsbMouseState state;
	// The last request made of the mouse, and the kernel's answer.
	const char *step;
	int32_t status;
	uint16_t vendor, product;
	HidMouseInterface interface;
	HidMouseLayout layout;
	// Whether it speaks the boot protocol, its report descriptor being none we can read.
	bool boot_protocol;
	uint32_t reports, errors, ignored, dropped;
	uint8_t last_report[16];
	uint8_t last_report_bytes;
	uint16_t configuration_bytes, report_descriptor_bytes;
	const uint8_t *configuration, *report_descriptor;
} UsbMouseInfo;

// Finds the kernel's side of it. Negative where this kernel isn't one we know: then there's no mouse.
int32_t usb_mouse_start(void);
// Has the reports the kernel read ready for usb_mouse_read, where it's the kernel that reads the mouse. With `look`, first
// takes a mouse that has come and lets one go that has left: a few times a second is enough.
void usb_mouse_poll(bool look);
// The next report, oldest first; false when there's none.
bool usb_mouse_read(HidMouseReport *report);
UsbMouseState usb_mouse_state(void);
void usb_mouse_info(UsbMouseInfo *info);
// Lets the mouse go. False when the kernel still holds a request of ours after a second.
bool usb_mouse_stop(void);

#endif
