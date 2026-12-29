# Input

What a person presses reaches the app as routed events on the focused element, from where they bubble up:

| From | Events |
|---|---|
| A controller | `GamePad.ButtonDownEvent`, `ButtonUpEvent`, `ThumbStickMovedEvent`, `TriggerMovedEvent` |
| The media remote, a Windows Media Center remote | the same button events for the buttons a controller has too, `GamePad.MediaCommandEvent` for the rest, which then act as buttons where nothing handles them, and the digits as keys |
| A USB keyboard, a controller's chatpad | Avalonia's `KeyDown`, `TextInput` and `KeyUp`, as on a PC; a key nothing handles then acts as a controller's button |
| A USB mouse | Avalonia's pointer events, as on a PC; the right button is also B |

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

## The remotes

The console takes the Xbox's own media remotes and those made for Windows Media Center, on the same infrared receiver:

| Button | Event |
|---|---|
| Arrows, and the Xbox remotes' A, B, X, Y | the controller's own; a held arrow repeats after 400 ms, then every 150 ms |
| OK | A |
| Back | B |
| Channel up, channel down on an Xbox remote | the left and the right trigger, pulled and let go |
| Channel up, channel down, Live TV, Guide on a Media Center remote | A, X, B and Y: the console's own choice for the buttons it lacks |
| Green, blue, red, yellow on a Media Center remote | A, X, B and Y |
| Play, Pause, Stop, Record, Fast forward, Rewind, Next, Previous | `MediaCommandEvent`, with `IsRepeat` while held |
| Display, Title, DVD Menu, Info, Angle, Audio, Subtitle, the volume | `MediaCommandEvent` |
| 0 to 9, Clear, Enter | the keys 0 to 9, Esc and Enter |

A remote has no shoulders, triggers, START or BACK. So a `MediaCommandEvent` that nothing handled (`e.Handled`) acts as a
button, and an app made for a controller can be used from the sofa:

| Button | Acts as |
|---|---|
| Play | A |
| Previous, Next | LB, RB, and again while held |
| Rewind, Fast forward | the left and the right trigger, pulled and let go, and again while held |
| Info, Display | START |
| DVD Menu | BACK |

An app that takes a media command itself sets `e.Handled`, or its button comes too.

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
| F1, F2 | X, Y |
| F3, F4 | LB, RB |
| F5, F6 or the Menu key | START, BACK |
| F7, F8 | the left and the right stick, pressed |
| Media keys | `MediaCommandEvent`, as from a remote |

Letters don't press buttons, as they don't on a PC. An app that wants its own shortcuts takes `KeyDown`, or gives the
window `KeyBindings`. `OnScreenKeyboard` takes typed characters, Backspace and Delete, and raises `Submitted` for Enter.

The controllers' buttons also reach a title as keystrokes; the kit doesn't ask for those, so a press comes once. The
Big Button pads aren't read.

## The left stick as a D-pad

A `TileGrid`, and so a list, moves by the left stick by itself. A page or control of the app's own that moves by the D-pad's
buttons gets the stick too when it asks for it:

```csharp
StickDirections.SetIsEnabled(page, true);
```

A push then raises `GamePad.ButtonDownEvent` with `DPadLeft`, `DPadRight`, `DPadUp` or `DPadDown` on the focused element, again
375 ms later while it's held (`IsRepeat`), and then faster the further it's pushed; letting go raises `ButtonUpEvent`. It's
off unless asked for, as a game reads the stick itself. A `TileGrid` inside the page still takes the stick on its own, and
isn't moved twice; a push that takes the focus from one to the other goes on there as a held one, and isn't a new push. For the directions without the button events, such as in a game's menu, make a `StickDirections` and give
it each of the stick's events: `Moved(e, out bool isRepeat)` returns the way to move now, or null.

## Avalonia's own controls

A `Button`, a `Slider`, a `ListBox` and Avalonia's other controls take keys, not a controller's buttons. `PadKeys`, on with
`XboxTheme`, gives the focused one the button nobody handled as its key: A is Enter, B is Escape, and the D-pad the arrows,
or a move of the focus to the nearest control that way ([Controls](controls.md#avalonias-own-controls)). After 1.3.1.

## Scrolling a page

The right stick scrolls an Avalonia `ScrollViewer`, faster the further it's pushed, and a mouse's wheel does too. It's the
`ScrollViewer` the focus is in, or else the nearest one to it on the page, so a page of text with nothing to focus scrolls
as well. `XboxTheme` turns it on; an app with another theme calls `StickScroll.Enable()` once.

```csharp
var page = new ScrollViewer { Content = new TextBlock { Text = longText, TextWrapping = TextWrapping.Wrap } };
StickScroll.SetIsEnabled(page, false);   // this one stays still
StickScroll.Speed = 2000;                // pixels a second, pushed all the way; 1500 by default
```

An app that uses the right stick for something else sets `Handled` in its own `ThumbStickMovedEvent` handler, on the page or
anything else below the window: the scrolling comes before a handler on the window itself. A long list
is still a `TileGrid`'s job: it makes only the tiles in view, where a `ScrollViewer` holds every row.

## The mouse

A USB mouse works as it does in an Avalonia app on a PC: `PointerMoved`, `PointerPressed`, `PointerReleased` and
`PointerWheelChanged`, hover, clicks, dragging, text selection, the wheel in a `ScrollViewer`. An app does nothing for it.
The kit's controls take it too: pointing at a tile selects it, a click is A, the wheel moves a grid a line, a hub's
section names and a `ButtonLegend`'s buttons are clicked, and the right button or the mouse's Back button is B anywhere.

The right button is offered first to what's under the pointer. A `TileGrid` whose page handles `ItemMenu` selects the
tile there and raises it with the tile's item, for opening the item's menu or details; set `Handled` on its
`ItemEventArgs` and the press isn't B. A control of your own takes it by handling `PointerMenu.RequestedEvent`, which
bubbles from the control under the pointer.

```csharp
grid.ItemMenu += (_, e) => { OpenMenuOf(e.Item); e.Handled = true; };
```

- **The cursor** is a round, see-through spot, smaller and fuller while a button is down. It shows once the mouse is moved
  or clicked, and goes as soon as a controller, a keyboard or a remote is used, or the Guide opens. A knock on the table
  doesn't bring it back.
- **`MouseInput`** (`Adk360.Input`) says whether a mouse is there (`IsConnected`), whether the cursor shows
  (`IsCursorVisible`) and where (`Position`). `Speed` is how far it goes. `Send` does what a mouse's report does, for tests.
- **The screen** isn't dimmed while the mouse is used, though the console itself doesn't see it.

The mouse may be plugged in before the app starts or while it runs. [USB mice](usb-mouse.md) has how it's read, and what
has been tried.

## Which device was used last

`LastInput.Device` is what the last press came from: `Controller`, `Keyboard`, `Remote`, `XboxRemote` or
`MediaCenterRemote`, and `LastInput.DeviceChanged` says when it changes. A chatpad counts as its controller. A stick or a
trigger counts as it leaves its rest.

A `ButtonLegend` follows it by itself: written for the controller (`A select   LB RB sections`), it shows Enter, F3 and
F4 after a key, and OK and the skip buttons after a remote's button. For text of the app's own, `ButtonGlyph.NameOf(button,
device)` is the button's name on that device. Where a page takes keys its own way, the attached `ButtonLegend.Keys` says
so: `Keys="A= X=Backspace"` leaves A out under a keyboard, and has Backspace for X.

Most buttons send the same code from either kind of remote. The ones only one kind has tell which it is: A, X and the
channel buttons of an Xbox remote, and the channel buttons, the colours and My TV, Music, Pictures and Videos of a Media
Center remote. Until one of them has been pressed the device is `Remote`, and the legend has both ways for X and Y: the
Xbox remotes' X and Y, and Media Center's CH - and Guide. After that it's remembered.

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

`Guide.ShowNotification("Download finished")` shows one of the console's popups, which takes no controller and goes by
itself. It can be called from any thread. A user can have notifications turned off, and the app isn't told. `Guide.NotificationPosition`
says where on the screen popups come up, the console's own too ([The console](console.md#popups), after 1.3.1).

A dialog answers to one controller. `Guide.ShowKeyboardAsync`, `ShowMessageBoxAsync` and `OnScreenKeyboard`'s Y give it to
the one that last pressed a button, or the `userIndex` they're given.
