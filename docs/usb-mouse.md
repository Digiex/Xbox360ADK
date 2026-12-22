# USB mice

**An experiment: apps can't use a mouse on the console yet.** `native/usbmouse` has a small driver that finds a USB
mouse and reads it, and a test title, `usbmouse.xex`, that logs what the mouse does and draws a cursor. Both are plain C
built with [xsdk](https://github.com/xenosworks/xsdk), and xsdk itself has nothing of it.

## What works

| | Development kernel | Retail kernel |
|---|---|---|
| Finding the mouse, plugged in before the title starts | Works | Works |
| Reading its descriptors | Works | Works |
| Taking its reports | The kernel's | The driver opens the endpoint and waits, without an error |
| Movement, buttons and wheel | Nobody has moved the mouse yet | Nobody has moved the mouse yet |
| Ending the title, and running it again | Works | Works |
| Starting another title over it | Works | Not tried |
| Unplugging and plugging in again | Not tried | Not tried |

Run on 2026-12-23 with kernel 2.0.17559 and a wireless keyboard-and-mouse set on one USB receiver.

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

`usbmouse.log`, beside the `.xex`, has the mouse's descriptors, the first 200 reports and every click.

## How it works

The console's kernel claims a mouse that's plugged in, in a slot of its own beside the keyboard's.

- **A development kernel** also reads it, and `HidReadMouseChanges` gives buttons, movement and wheel. It takes every
  report for one of the boot protocol, so the driver asks a mouse whose reports differ, by a report ID for one, to use
  that protocol.
- **A retail kernel** does nothing more: `HidReadMouseChanges` says only whether there's a mouse. There the driver opens
  the mouse's interrupt endpoint itself and puts it in the kernel's slot, so the kernel closes it should the mouse be
  unplugged. It reads the reports by the mouse's own report descriptor, or in the boot protocol where that can't be read.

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

## What an app would need

- The driver in the app's host, or in a DLL as [media playback](media.md) has.
- Its reports given to Avalonia's `MouseDevice`, none while the Guide is open.
- A cursor drawn over the app, hidden when the mouse is still.
- The controls' mouse handling, now on a PC only, on the console too (`XboxApp.IsDesktop` in the hub, the tile grid, the
  button legend and the dialogs).

## Limits

One mouse at a time, and it has to be a boot mouse, as nearly all are. A Bluetooth mouse needs its own USB receiver that
shows up as a mouse. Games don't see the mouse: this is for titles that read it themselves.

## Sources

The layout of the kernel's USB requests and its threading rules are described by
[hiddriver360](https://github.com/EinTim23/hiddriver360) and
[Xbox360-Series-Controllers-Native](https://github.com/Jacckii/Xbox360-Series-Controllers-Native) (both GPL-3.0; facts
used, no code). The kernel's function names and ordinals are as Xenia lists them. Descriptors and reports follow the USB
2.0 and HID 1.11 specifications.
