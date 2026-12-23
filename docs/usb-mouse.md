# USB mice

An app takes a USB mouse without doing anything for it ([Input](input.md#the-mouse)). This page is about how the kit reads
one: the console's kernel knows a mouse when it's plugged in, but gives a title nothing of it. The driver is in
`native/usbmouse`, with a test title, `usbmouse.xex`, that logs what the mouse does. `native/xenon_mouse.c` puts it in the
app's host, and `MouseInput` (`library/Adk360.Platform/MouseInput.cs`) turns its reports into Avalonia's events. It's plain
C built with [xsdk](https://github.com/xenosworks/xsdk), and xsdk itself has nothing of it.

## What has been tried

On 2026-12-23, kernel 2.0.17559, with a wireless keyboard-and-mouse set on one USB receiver (Logitech Unifying,
046D:C52B). On the retail kernel the mouse was moved, clicked and scrolled by hand; on the development kernel its reports
were made up in the app (`MouseInput.Send`).

| | Development kernel | Retail kernel |
|---|---|---|
| Finding the mouse, plugged in before the title starts | Works | Works |
| Reading its descriptors | Works | Works |
| Waiting for its reports | Works, the kernel's way and the retail way | Works |
| Movement, the left and right buttons and the wheel, from the mouse | Not tried | Works |
| The cursor, clicks, the wheel, made up in the app | Works, 60 frames a second while it moves | Works, 60 frames a second |
| Ending the title | Works | Works |
| Starting another title with the mouse held | Works: 23 of 23 in a row in the test title, 8 of 8 in Silverdash360, read the retail way | Works: a game started from Silverdash360, and Silverdash360 again after it |
| Unplugging and plugging in again | Not tried | Works |

Starting a title from another one hung the retail console several times that night. That wasn't the mouse: the system was
waiting for an answer to its own "Update Required" message, and it stopped once the update was in.

## Building and running it

In WSL, with xsdk built in `~/xsdk`:

```sh
cd native/usbmouse
make test    # the descriptor reader's checks, on the PC
make         # build/usbmouse.xex
```

Copy `usbmouse.xex` to a folder of its own on the console and start it. The screen is grey without a mouse, blue with
one and red with one it can't read. The cursor follows the mouse: the left button turns it green, the right one red and
the middle one yellow, and the wheel moves the bar at the right. It ends with Back on controller 1, with the three mouse
buttons held together, with Xbox Home, or after the seconds in a `seconds.txt` beside it.

`usbmouse.log`, beside the `.xex`, has the mouse's descriptors, the first 200 reports and every click. A `mode.txt` beside
it changes the run: `off` leaves the mouse alone, and `leave` ends by starting the title again with the mouse still held,
over and over with a `seconds.txt`.

Built with `make TRACE="-DUSB_MOUSE_TRACE -DUSB_MOUSE_AS_RETAIL"` it says over the debug channel how the mouse was let go,
and has a development kernel give the mouse up first, so that the driver reads it as it does on a retail one.

## How it works

The console's kernel claims a mouse that's plugged in, in a slot of its own beside the keyboard's.

- **A development kernel** also reads it, and `HidReadMouseChanges` gives buttons, movement and wheel. It takes every
  report for one of the boot protocol, so the driver asks a mouse whose reports differ, by a report ID for one, to use
  that protocol.
- **A retail kernel** does nothing more: `HidReadMouseChanges` says only whether there's a mouse. There the driver opens
  the mouse's interrupt endpoint itself and puts it in the kernel's slot, so the kernel closes it should the mouse be
  unplugged. It reads the reports by the mouse's own report descriptor, or in the boot protocol where that can't be read.
  The kernel has asked for the boot protocol as the mouse came, though it reads nothing, so the driver first asks for the
  report protocol: a mouse left in the other sends reports that don't fit its descriptor, and nothing moves.

Nothing in the kernel is patched and no driver is registered with it. A mouse plugged in before the title started is read
like any other, and the keyboard of a shared receiver stays the kernel's, so its keys come as before ([Input](input.md)).

Rules the driver keeps:

- **The kernel's USB driver takes no locks**, and is called from DPCs on hardware thread 2 only. Everything that touches
  it goes there through `KeCallAndWaitForDpcRoutine`, or runs as a transfer completes.
- **A DPC has no floating-point or VMX registers.** The driver is built without either, and the build fails if its code
  has one, or if code a DPC runs calls out of the driver.
- **The mouse is let go before the title ends**, `usb_mouse_stop`, also from `xsdk_on_terminate`. Until then the USB
  controller writes into the title's memory.
- **The slot isn't exported.** Its address is read out of `HidReadMouseChanges`'s first instructions, and only kernels
  2.0.17489 to 2.0.17559 are accepted. On any other `usb_mouse_start` fails and there's no mouse.

## Limits

One mouse at a time, and it has to be a boot mouse, as nearly all are. A Bluetooth mouse needs its own USB receiver that
shows up as a mouse. Games don't see the mouse, only apps built with the kit.
Ctrl and Shift held on a keyboard don't reach
the mouse's events, so a click with one of them is a plain click.

## Sources

The layout of the kernel's USB requests and its threading rules are described by
[hiddriver360](https://github.com/EinTim23/hiddriver360) and
[Xbox360-Series-Controllers-Native](https://github.com/Jacckii/Xbox360-Series-Controllers-Native) (both GPL-3.0; facts
used, no code). The kernel's function names and ordinals are as Xenia lists them. Descriptors and reports follow the USB
2.0 and HID 1.11 specifications.
