# Controls

The kit's own controls, which look and move like the console's dashboard and are made for the controller. This page shows how
each is used; [below](#in-the-kit) is the whole list with what's been run on a console, and the
[API reference](reference/Adk360.Controls.md) has every member.

```csharp
using Adk360.Controls;      // the controls
using Adk360.Input;         // GamePad, GamePadButton
using Adk360.Platform;      // XboxApp, Guide
```

In XAML they're under `xmlns:adk="clr-namespace:Adk360.Controls;assembly=Adk360.Controls"` ([XAML or code](xaml.md)).

## A list

A `TileGrid` shows items as tiles, and moves through them with the D-pad, the left stick and the triggers. With one line, scrolling
down, and a `RowTemplate`, it's a list:

```csharp
record Song(string Name, string Artist, TimeSpan Length);

var list = new TileGrid
{
    TileWidth = 900,
    TileHeight = 76,
    Spacing = 6,
    Lines = 1,
    Direction = ScrollDirection.Vertical,
    EmptyText = "No songs yet.",
    TileTemplate = new RowTemplate(item =>
    {
        var song = (Song)item;
        return new RowData { Title = song.Name, Subtitle = song.Artist, Detail = $"{song.Length:m\\:ss}" };
    }),
};
list.Items = songs.Cast<object>().ToList();
list.ItemInvoked += (_, e) => Play((Song)e.Item);                       // A
list.ItemButton += (_, e) =>                                            // any other button, with the selected item
{
    if (e.Button == GamePadButton.Y)
    {
        ShowMenu((Song)e.Item);
        e.Handled = true;
    }
};
FocusHelper.Focus(list);
```

- **It makes only the tiles near the screen**, so thousands of items cost no more than a few ([ListApp](samples.md#listapp)).
- **It doesn't watch the list.** Set `Items` again to show a change. With a `TileKey`, a text that says what an item's tile shows,
  only the tiles that changed are made again and the selection stays on its item:
  `list.TileKey = item => ((Song)item).Name;`.
- **`RowData`** also has `Progress` (a bar), `Dimmed`, `Locked`, `NewMark` ("new"), and `Art`, which loads the row's picture:
  `Art = show => _ = LoadArt(song, show)`, calling `show(bitmap)` on the UI thread once it's there.

## A grid of tiles

A tile of your own is a class that makes it. `TileTemplateBase` draws the selection, an accent frame round a tile that grows a little:

```csharp
sealed class ColourTiles : TileTemplateBase
{
    public override Control Create(object item)
    {
        Grid tile = NewTile(new SolidColorBrush((Color)item));
        tile.Children.Add(Palette.TextBlock(item.ToString(), 20, Palette.Text));
        return Finish(tile);
    }
}

var grid = new TileGrid
{
    TileWidth = 180, TileHeight = 180, Spacing = 16,
    Lines = 2,                                      // two rows, scrolling sideways
    Direction = ScrollDirection.Horizontal,
    TileTemplate = new ColourTiles(),
};
grid.EdgeReached += (_, e) =>                       // the D-pad went past the last tile
{
    if (e.Edge == Edge.Bottom)
    {
        FocusHelper.Focus(list);
        e.Handled = true;
    }
};
```

## Pages

An `AppFrame` shows a page at a time, by address. B goes back:

```csharp
var frame = new AppFrame();
frame.Register("/", () => new HomePage());
frame.Register("/song", () => new SongPage());
frame.Navigate("/");                                // the app's content is the frame
```

```csharp
sealed class SongPage : AppPage
{
    protected override void OnNavigatedTo(NavigationArgs e)
    {
        Content = Palette.TextBlock("Song " + e.Query["id"], 40, Palette.Text);
        Focusable = true;
        FocusHelper.Focus(this);                    // something on the page has to have the focus
    }
}

// from another page:
Frame.Navigate("/song?id=7");
```

Going back makes the page before again. To have its list where the user left it, tell `BackSelection` as the page is left, and ask it when
the page is back:

```csharp
protected override void OnNavigatedFrom() => BackSelection.Leaving(Address, list);
protected override void OnNavigatedTo(NavigationArgs e)
{
    int row = BackSelection.Arrived(Address);       // -1 unless B brought the page back
    BackSelection.Restore(list, ref row);           // once the list has its items
    FocusHelper.Focus(list);
}
```

A page that's costly to make can be kept instead: `KeepWhenLeft`, with a factory that returns the same one.

## A hub

Sections side by side, as on the dashboard, with LB and RB to move between them. Each is built when it's first shown:

```csharp
var hub = new Hub(new List<HubSection>
{
    new() { Id = "music", Header = "music", Build = section => { section.Grid = list; return list; } },
    new() { Id = "colours", Header = "colours", Build = section => { section.Grid = grid; return grid; } },
}, wallpapers: null);
hub.Logo = Palette.TextBlock("my app", 30, Palette.Text);
```

`section.Grid` says which grid the section moves by: the D-pad past its edge goes to the next section. `wallpapers` is a picture for each
section, which crossfade. [HubApp](samples.md#hubapp) has a hub, pages, a dialog and the keyboard together.

## What the buttons do

A `ButtonLegend` is the row of buttons and words at the bottom of a screen. Written as text:

```csharp
new ButtonLegend { Text = "A play   Y menu   LB RB page" }
```

Or it follows the focus, each control saying what the buttons do on it. After a key or a remote's button, it shows theirs:

```csharp
var legend = new ButtonLegend { FollowsFocus = true };
ButtonLegend.SetAButtonText(list, "play");
ButtonLegend.SetYButtonText(list, "menu");
ButtonLegend.SetBButtonText(page, "back");          // for everything on the page
```

## A dialog

`OverlayDialog` asks over the page in the app's own look, with any number of buttons:

```csharp
int? answer = await OverlayDialog.ShowAsync("Delete the song?", "It can't be undone.",
    new[] { "Delete", "Keep", "Keep them all" }, focusButton: 1);
if (answer == 0)
    Delete(song);                                   // null: cancelled with B
FocusHelper.Focus(list);
```

The console's own box is [`Guide.ShowMessageBoxAsync`](console.md#message-boxes), with up to three.

## Typing

`OnScreenKeyboard` is a grid of keys on the page. It raises `TextChanged` on every key, so a search can follow the typing. A USB keyboard
or a chatpad types into it too, and Y opens the console's own keyboard:

```csharp
var keyboard = new OnScreenKeyboard { Height = 220 };          // capitals and digits, for searching
keyboard.TextChanged += (_, _) => Search(keyboard.Text);

var password = new OnScreenKeyboard { Height = 280, IsFull = true, MaxLength = 64 };   // small letters, shift and symbols too
password.Submitted += (_, _) => SignIn(password.Text);         // Enter on a real keyboard
```

For one line of text over the page, ask with the kit's own, `OverlayKeyboard`, or with
[the console's keyboard](console.md#the-keyboard):

```csharp
string name = await OverlayKeyboard.ShowAsync("Name the list", "", "", maxLength: 40);     // null when cancelled
```

## Text

`Palette.TextBlock(text, size, brush)` makes text in the kit's style, and `Palette` has its colours: `Accent`, `Text`, `SubText`, `Panel`,
`Success`. Text too long for its tile scrolls while the tile is selected with a `Marquee`; `RowTemplate` does it by itself:

```csharp
// in a TileTemplateBase:
public override Control Create(object item)
{
    Grid tile = NewTile(Palette.Panel);
    TextBlock name = Palette.TextBlock((string)item, 20, Palette.Text);
    tile.Children.Add(Marquee.On(tile, name));
    return Finish(tile);
}

protected override void OnSelected(Control tile, bool selected) => Marquee.Select(tile, selected);
```

A long text on a page goes in Avalonia's `ScrollViewer`, which the right stick scrolls ([Input](input.md#scrolling-a-page)).

## Focus

The controller's buttons go to the control with the focus, and up from it. Something has to have it, or nothing hears them:

```csharp
FocusHelper.Focus(list);        // now, or as soon as the control is on the screen
```

Call it when a page is shown and after a dialog. A page with nothing to select takes it itself, with `Focusable = true`.

## Avalonia's own controls

In versions after 1.3.1, `XboxTheme` draws these Avalonia controls in the kit's colours, and a controller works them:
`Button`, `RepeatButton`, `ToggleButton`, `CheckBox`, `RadioButton`, `ToggleSwitch`, `Slider`, `ProgressBar`, `ListBox`, `ComboBox`, `TabControl`, `Expander`, `TextBox`, `Label`, `HeaderedContentControl` and `Separator`, with the rows and tabs of the lists (`ListBoxItem`, `ComboBoxItem`, `TabItem`).

```csharp
var volume = new Slider { Minimum = 0, Maximum = 100, Value = 40, SmallChange = 5 };
var subtitles = new CheckBox { Content = "Subtitles" };
var quality = new ComboBox { ItemsSource = new[] { "Low", "Medium", "High" }, PlaceholderText = "Quality" };
var save = new Button { Content = "Save" };
save.Click += (_, _) => Save(volume.Value, subtitles.IsChecked == true, quality.SelectedIndex);
Content = new StackPanel { Spacing = 10, Width = 400, Children = { volume, subtitles, quality, save } };
FocusHelper.Focus(volume);                      // something has to have the focus first
```

| Button | What it does |
|---|---|
| D-pad | moves the focus to the nearest control that way. Along a `Slider` it changes the value by `SmallChange`; in a list, a `TreeView` or an open `ComboBox` it moves along the rows; on a tab it shows the next page; on a `NumericUpDown` up and down change the number |
| A | presses a `Button`, turns a `ToggleButton`, `CheckBox`, `RadioButton`, `ToggleSwitch` or `Expander`, opens a `ComboBox` and picks its row, and on a `TextBox` opens the console's keyboard with its text |
| B | closes an open `ComboBox`; otherwise it's left to the page, for going back |

- **The focused control** has an accent frame (a `Slider`, an accent ring on its knob). A disabled one is dim and is
  skipped.
- **The look is the control's own properties.** `Background`, `BorderBrush`, `BorderThickness`, `CornerRadius`,
  `Padding` and `Foreground` set on a control, or by a style, show as they do under any theme.
- **The controller part is `PadKeys`**, which `XboxTheme` turns on. It acts only on a button no handler took, and only
  while one of Avalonia's controls has the focus, so the kit's controls and a page's own handlers come first. With one
  of the kit's controls focused (a `TileGrid`), the page moves the focus out of it itself, as before. An app with
  `SimpleTheme` calls `PadKeys.Enable()` for the same.
- **A `TextBox`** takes a USB keyboard's keys as it is. A opens `Guide.ShowKeyboardAsync`, titled with the box's
  `PlaceholderText`, for at most its `MaxLength` characters (256 without one).
- **Nothing is made until it's used.** Each template is built the first time a control of its type is shown, so the
  theme takes no longer to add than before, and an app without these controls pays nothing for them.
- **Every other control of Avalonia's** (`Menu`, `ContextMenu`, `TreeView`, `NumericUpDown`, `DatePicker`,
  `TimePicker`, `Calendar`, `AutoCompleteBox`, `SplitView`, tool tips, flyouts and the rest) takes the template
  Avalonia's `SimpleTheme` has for it, in its dark colours with the kit's accent. The app adds nothing for that:
  `XboxTheme` makes `SimpleTheme` the first time one of them joins a page, and the log says so
  (`XboxTheme: SimpleTheme made for a Menu, 160 ms`, in xenia-edge). An app with none of them never makes it.
    - They keep a desktop's proportions, with smaller rows and buttons than the kit's, and no accent frame on the
      focused one.
    - The page with the first of them is slow to show once: FormApp's third page took 1.6 s in xenia-edge on a
      Release build, which has `SimpleTheme`'s ahead-of-time image, and 2.6 to 3.2 s without the image. Make such a
      page when it's first shown, not at the start.
    - The controller reaches them through `PadKeys` as keys. Checked: a `Menu` (A opens, the D-pad moves, B closes), a
      `TreeView` (up and down along its rows, left and right close and open one), a `NumericUpDown` (up and down change
      it, A opens the keyboard) and a `DatePicker` (A opens it, the D-pad turns its wheels, A takes the date). The
      others aren't checked.
    - `DataGrid` and `ColorPicker` are packages of their own with theme files of their own, and aren't part of this.
- A class of your own that derives from one of these takes its template with
  `protected override Type StyleKeyOverride => typeof(Button);`, as under any Avalonia theme.

[FormApp](samples.md#formapp) has all of them on a page, and some of the others on its third. Its check passes in
xenia-edge on an AOT build (31 of 31, 2026-12-28); none of it has run on a console yet.

## Where they come from

The Xbox Silverlight platform gave apps the console's UI in `Microsoft.Xbox.dll`: `XboxApplicationFrame` and its
pages, `Pivot`, `Legend`, `MediaTransport`, `ContinuousList` and the rest. Apps on this kit don't have it, so it has
its own controls, written for Avalonia. Most start as ports of [Silverdash360](https://github.com/Digiex/Silverdash360)'s
controls, which were written to look and move like the console's dashboard.

Status:
- **Run on a console**: run on a devkit or an RGH console;
- **Ported**: written and building, but not yet run on a console;
- **Planned**: not written yet.

## In the kit

| Control | What it is | In place of (Silverlight) | Status |
|---|---|---|---|
| `XboxApp` (`Adk360.Platform`) | an app's main loop: one full-screen window, Skia on the GPU, the controller, BACK and START to leave | `XboxApplication`, the host | Run on a console (HelloApp) |
| `ConsoleClock` (`Adk360.Platform`) | sets a console's clock that's older than the app from a time server, so HTTPS works (`EnsureAsync`) ([Networking](networking.md#the-consoles-clock)) | | Run on a console with a clock that was right (2026-12-27); a wrong one not set there yet |
| `ConsoleLanguage` (`Adk360.Platform`) | the console's language and region, and the language they suggest, also of those an app has (`Choose`) | `RuntimeHelpers.GetLanguage`, `GetLocale` | Run on a console (2026-12-27) |
| `GamePad`, `GamePadInput`, `GamePadInputs` (`Adk360.Input`) | the controllers as routed events: buttons (D-pad repeating), sticks and triggers, on the focused control; all four drive the app, each event's `UserIndex` saying which (`XboxApp.GamePadUserIndex` picks one); the media remote's buttons as `MediaCommandEvent`; USB keyboards and chatpads as Avalonia's keys and text ([Input](input.md)) | `UIElement.GamePadButtonDown` and the others, `PlayerIndex` | Run on a console (four slots: devkit, 2026-12-13) |
| `TileGrid` | a scrolling grid or list of tiles, moved through with the D-pad or stick, paging with the triggers, one line or many, horizontal or vertical; across the scroll as big as its lines unless given a size, along it as big as its place | `ContinuousList`, `VirtualizingGrid` | Run on a console |
| `Hub`, `HubSection` | the dashboard's hub: sections side by side, LB and RB or the D-pad at an edge to move, each section sliding in, wallpapers crossfading; a `ButtonLegend` following the focus in its footer, with "LB RB sections", until the app clears it | `Pivot`, `PivotItem` | Run on a console |
| `AppFrame`, `AppPage` | pages by address with a query string, a back stack, B for back, the page sliding in; `Has` says whether an address has a page; `Restart` starts over at an address, with an empty back stack and no page kept, for when the pages' factories were replaced; `KeepWhenLeft` keeps a page hidden in the frame when left, for a costly one gone back to often (the factory returns it again), a `Hub` on it told when it's left and shown again | `XboxApplicationFrame`, `XboxApplicationPage`, `TransitionService` | Run on a console |
| `BackSelection` | a list's row selected again when B comes back to its page | — | Run on a console |
| `FocusHelper` | gives a control focus once it can take it | `GridFocusHelper` | Run on a console |
| `Motion`, `UiIdle` | the kit's timings and easing; work that waits until the user stops moving | — | Run on a console |
| `ButtonLegend`, `ButtonGlyph` | the row of controller buttons and what they do; each control says its own with attached `AButtonText`, `BButtonText`, `XButtonText`, `YButtonText` and `MoreText`, inherited, and a legend with `FollowsFocus` shows the focused control's; `GlyphSize`, `FontSize` and `Foreground` can be set before or after the text; after a key of a USB keyboard or a button of a remote it shows theirs ([input.md](input.md#which-device-was-used-last)), and `Keys` names a page's own keys | `Legend`, `LegendButton`, `GamePadButtonToImageSourceConverter` | Run on a console (ControlsCheck) |
| `OverlayDialog` | a message with buttons drawn by the app over every page (`XboxApp.Overlay`), the D-pad and A to pick, B to cancel when it can be; any number of buttons, the app's look; the legend's words from `SelectText` and `CancelText` ("select", "cancel") | — (the console's own is `Guide.ShowMessageBoxAsync`) | Run on a console (ControlsCheck) |
| `OnScreenKeyboard` | a grid of keys typed with A, X deleting, space, delete and clear keys, `TextChanged` on every key; Y opens the console's keyboard with the text so far, and says "keyboard" in the legend unless `SystemKeyboard` is off; a USB keyboard or a chatpad types straight into it, Enter raising `Submitted`; with `IsFull`, small letters, a shift key (twice for all capitals) and a page of symbols, for names and passwords, the left stick pressed being shift and the right one the symbols; X held deletes on | `Rune` | Run on a console (ControlsCheck), Y not shown yet; `IsFull` run in xenia only |
| `Marquee` | text too long for its room, cut with "…", scrolling while its tile is selected | — | Run on a console (ControlsCheck) |
| `PadKeys` | the controller on Avalonia's own controls: A presses or opens the focused one, B closes, the D-pad changes its value or moves the focus ([above](#avalonias-own-controls)); on with `XboxTheme`, or by `PadKeys.Enable()` | — | Run in xenia (FormApp), not on a console yet |
| `XboxTheme` | a theme with templates for the window, `ContentControl`, `UserControl`, `ItemsControl` and `ScrollViewer`, and after 1.3.1, made when first used, for Avalonia's buttons, `Slider`, `ProgressBar`, `ListBox`, `ComboBox`, `TabControl`, `Expander` and `TextBox` ([above](#avalonias-own-controls)); for apps drawn from panels, text and the kit's controls, with white text (`Palette.Text`) unless set otherwise: 0.11 s to add on the console where `SimpleTheme` takes 0.49 | `XboxApplication`'s default styles | Run on a console (Silverdash360, ControlsCheck, HelloApp) |
| `StickScroll` | the right stick scrolling Avalonia's `ScrollViewer`, faster the further it's pushed ([input.md](input.md#scrolling-a-page)); on with `XboxTheme`, or by `StickScroll.Enable()` | — | Run in xenia, not on a console yet |
| `StickDirections` | the left stick as a D-pad, for a page or control that asks for it: `StickDirections.SetIsEnabled(page, true)` ([input.md](input.md#the-left-stick-as-a-d-pad)) | — | Run in xenia, not on a console yet |
| `Palette` | the kit's colours (accent, text, panels, success, the dialog's dim), its text style, placeholder colours and initials, as Silverdash360's theme has them | — | Run on a console |
| `TileTemplateBase`, `RowTemplate` and `RowData`, `LetterTileTemplate`, `MixedTileTemplate` | tile templates for `TileGrid`: the selection (an accent frame, the tile a little larger, dimmer without focus), a list row (icon or initials on a colour of its own, two lines, a detail, a progress bar, a padlock, a "new" mark), a letter heading a sorted list, and grids of more than one kind of tile | Silverdash360's `Tiles` | Run in xenia (Silverdash360 on Avalonia) |
| `MediaPlayer` (`Adk360.Platform`), `VideoView` | video and sound from a file or an `http://` URL through FFmpeg: play, pause, seek, volume, the end; audio tracks, subtitles, what's heard as a spectrum; the video shown in the shape it's meant to have, on black, the view sized from the video unless given a size ([Media playback](media.md)) | `MediaElement` | Run on a console (VideoApp); tracks on a PC only, subtitles there and in xenia |
| `Guide` (`Adk360.Platform`) | the console's own UI: XAM's message box (`ShowMessageBoxAsync`, up to three buttons, `int?` answer) and keyboard (`ShowKeyboardAsync`, `null` when cancelled), its notification popups (`ShowNotification`), `IsVisible` for the Guide or a dialog of XAM's, `IsSystemUiOpenChanged` as either opens and closes, `SigninChanged` when a profile signs in or out, `Notified` for each of XAM's notifications, `GuideAlreadyVisibleException` | XNA's `Guide.BeginShowMessageBox`, `Guide.BeginShowKeyboardInput` (`MessageBox`, `SoftwareKeyboardInput`), `SignedInGamer.SignedIn`/`SignedOut` | Partly: see below |

"Run on a console" for `TileGrid`, `Hub` and `AppFrame` means their behaviour on a devkit, with stand-in content, in
dotnet-runtime-xenon's AvaloniaBench (`grid`, `grid-pad`, `hub` and `pages` scenes). These parts haven't been run
yet:
- a grid's `Items` replaced while keeping its tiles (`TileKey`);
- `ShowItems`;
- a grid losing focus mid-scroll.

**ControlsCheck** (`tests\ControlsCheck`, an app on `XboxApp.Run`) checks these on the console and logs PASS or FAIL
for each: `DllImport` by ordinal into xboxkrnl and XAM and into a DLL beside the app (the kit's
`adkmedia.dll`), the legend
following the focus, the overlay dialog answered by scripted controller events, the keyboard's keys and X, the
marquee scrolling, then XAM's message box and keyboard, which a person answers. On the devkit (2026-12-06) all but
XAM's dialogs passed.

**The Guide's dialogs on a console.** The message box shows on the devkit (2026-12-27, the kit's own for a missing certificate
file, also while the app starts), and an app that ends or starts again with one open does so. On 2026-12-06 nothing of XAM's had shown
there until the app ended. Not seen on a console yet: a dialog answered by a person from an app of the kit's (`int?`, the keyboard's text,
`null` for cancel), and whether a notification's popup shows, though the call works. While XAM's UI is up, `XboxApp` presents every
frame, its animations standing still, and keeps each controller's input from the app until everything on it is let go
after it closes ([Input](input.md#the-guide)).

## Planned

From Silverdash360 (written for Silverlight; to port):

| Control | What it is | In place of |
|---|---|---|
| `Covers` | box-art templates for titles | `RuneTile` |
| `Theme` | wallpapers and the console's themes, beyond `Palette`'s colours | — |

New, for what Silverlight apps used:

| Control | What it is | In place of |
|---|---|---|
| `MediaTransport` | play, pause and seek for media (over `MediaPlayer`) | `MediaTransport`, `TransportBar` |

Kinect and voice (`Nui*`, `Vui*`, `Kinect`) aren't planned.
