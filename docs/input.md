# Input

What a person presses reaches the app as routed events on the focused element, from where they bubble up:

| From | Events |
|---|---|
| A controller | `GamePad.ButtonDownEvent`, `ButtonUpEvent`, `ThumbStickMovedEvent`, `TriggerMovedEvent` |
| The media remote | the same button events for the buttons a controller has too, `GamePad.MediaCommandEvent` for the rest, its digits as keys |
| A USB keyboard, a controller's chatpad | Avalonia's `KeyDown`, `TextInput` and `KeyUp`, as on a PC; a key nothing handles then acts as a controller's button |

```csharp
AddHandler(GamePad.ButtonDownEvent, (object _, GamePadButtonEventArgs e) => { if (e.Button == GamePadButton.X) ... });
AddHandler(GamePad.MediaCommandEvent, (object _, GamePadMediaCommandEventArgs e) =>
{
    if (e.Command == MediaCommand.PlayPause && !e.IsRepeat) ...
});
```

Every event has a `UserIndex`, the controller it's from. The remote and a USB keyboard belong to no controller: theirs is
the one that last pressed a button.

## The controllers

- **Dead zones** are the Xbox Silverlight runtime's. A stick reads 0 up to 15000 of 32767 from its centre (46% of the
  way) in any direction, and what's left of the way is stretched to 0 to 1. A trigger reads 0 up to 30 of 255, and the
  rest is 0 to 1. So a stick that reads 0.55 is pushed 76% of the way, and a trigger that reads 0.5 is pulled 56%.
- **A quick press isn't lost.** A thread of the kit's own reads the controllers every 8 ms, on hardware thread 5, and a
  frame raises every press and release since the frame before, in order.
- **A held D-pad direction** repeats its down event after 375 ms, then every 30 ms. `TileGrid` makes the sticks' and
  triggers' repeats.
- **The Guide button** belongs to the console, and raises nothing.

## The media remote

| Button | Event |
|---|---|
| Arrows, A, B, X, Y | the controller's own; a held arrow repeats after 400 ms, then every 150 ms |
| OK | A |
| Back | B |
| Channel up, channel down | the left and the right trigger, pulled and let go |
| Play, Pause, Stop, Record, Fast forward, Rewind, Next, Previous | `MediaCommandEvent`, with `IsRepeat` while held |
| Display, Title, DVD Menu, Info, Angle, Audio, Subtitle, the volume | `MediaCommandEvent` |
| 0 to 9, Clear, Enter | the keys 0 to 9, Esc and Enter |

## Keyboards and chatpads

A key goes the way it does in an Avalonia app on a PC:

1. the window's key bindings, then `KeyDown` on the focused element;
2. `TextInput` with the character, when nothing handled the key and neither Ctrl nor Alt is down;
3. `KeyUp` as it comes up.

So a `TextBox` types, with its arrows, Backspace, Delete, selection and Ctrl+C, Ctrl+X and Ctrl+V (a clipboard of the
app's own: the console has none), Tab and Shift+Tab move the focus, and Enter and Space click a `Button`. The console
gives the character, with Shift, Caps Lock, AltGr, the chatpad's coloured keys and the keyboard's layout in it, and
repeats a held key after 400 ms, then every 100 ms.

A key that nothing handled acts as a controller's button, as in the console's own UI:

| Key | Button |
|---|---|
| Arrows | the D-pad, with its repeats |
| Enter, Space | A |
| Esc, Backspace | B |
| Page Up, Page Down | the left and the right trigger |
| Media keys | `MediaCommandEvent` |

Letters don't press buttons, as they don't on a PC. An app that wants its own shortcuts takes `KeyDown`, or gives the
window `KeyBindings`. `OnScreenKeyboard` takes typed characters, Backspace and Delete, and raises `Submitted` for Enter.

The controllers' buttons also reach a title as keystrokes; the kit doesn't ask for those, so a press comes once. The
Big Button pads aren't read.

## The Guide

As the Guide or one of the console's dialogs opens, everything held is let go in the app at once: button ups, sticks at
0, 0 and triggers at 0. Nothing reaches the app while it's open, or after it closes until every button, stick and trigger
on that controller is let go, so the press that closed it isn't the app's too.

Meanwhile the app's animations stand still, and go on from where they were (`XboxApp.PausesForGuide`, on by default):
Avalonia's animations and transitions, and what the kit's controls move. The frames go on, as the console's UI shows only
while the app presents them. What the app moves itself takes its time from `XboxApp.AnimationNow` to stand still too, and a
video is paused from the event:

```csharp
Guide.IsSystemUiOpenChanged += open => { if (open) player.Pause(); else player.Play(); };
```

A dialog answers to one controller. `Guide.ShowKeyboardAsync`, `ShowMessageBoxAsync` and `OnScreenKeyboard`'s Y give it to
the one that last pressed a button, or the `userIndex` they're given.
