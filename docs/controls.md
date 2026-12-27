# Controls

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
| `ConsoleClock` (`Adk360.Platform`) | sets a console's clock that's older than the app from a time server, so HTTPS works (`EnsureAsync`) | | From Silverdash360, which sets it so; the kit's own not run on a console yet |
| `ConsoleLanguage` (`Adk360.Platform`) | the console's language and region, and the language they suggest, also of those an app has (`Choose`) | `RuntimeHelpers.GetLanguage`, `GetLocale` | Read in xenia (2026-12-27) |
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
| `XboxTheme` | a theme with templates for the window, `ContentControl`, `UserControl`, `ItemsControl` and `ScrollViewer` only, for apps drawn from panels, text and the kit's controls, with white text (`Palette.Text`) unless set otherwise: 0.11 s to add on the console where `SimpleTheme` takes 0.49 | `XboxApplication`'s default styles | Run on a console (Silverdash360, ControlsCheck, HelloApp) |
| `StickScroll` | the right stick scrolling Avalonia's `ScrollViewer`, faster the further it's pushed ([input.md](input.md#scrolling-a-page)); on with `XboxTheme`, or by `StickScroll.Enable()` | — | Run in xenia, not on a console yet |
| `StickDirections` | the left stick as a D-pad, for a page or control that asks for it: `StickDirections.SetIsEnabled(page, true)` ([input.md](input.md#the-left-stick-as-a-d-pad)) | — | Run in xenia, not on a console yet |
| `Palette` | the kit's colours (accent, text, panels, success, the dialog's dim), its text style, placeholder colours and initials, as Silverdash360's theme has them | — | Run on a console |
| `TileTemplateBase`, `RowTemplate` and `RowData`, `LetterTileTemplate`, `MixedTileTemplate` | tile templates for `TileGrid`: the selection (an accent frame, the tile a little larger, dimmer without focus), a list row (icon or initials on a colour of its own, two lines, a detail, a progress bar, a padlock, a "new" mark), a letter heading a sorted list, and grids of more than one kind of tile | Silverdash360's `Tiles` | Run in xenia (Silverdash360 on Avalonia) |
| `MediaPlayer` (`Adk360.Platform`), `VideoView` | video and sound from a file or an `http://` URL through FFmpeg: play, pause, seek, volume, the end; the video shown at its pixel shape (square pixels: a sample aspect ratio isn't applied yet) on black, the view sized from the video unless given a size ([Media playback](media.md)) | `MediaElement` | Run in xenia (VideoApp) |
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

**The Guide's dialogs don't show yet.** XAM takes both calls (the overlapped pending, XN_SYS_UI open), draws in its
surface every frame and `xsdk_present_end` shows that surface, but on the devkit nothing appeared until the app
ended, and the Guide button's own Guide stuck at its first frames, the app's frames moving under it. xsdk's own
guide_check does the same there (2026-12-06), so it's in xsdk's present path or the devkit, not the kit: the Guide
showed and closed in guide_check on a retail console on 2026-10-15. While XAM's UI is up, `XboxApp` presents every
frame, its animations standing still, and keeps each controller's input from the app until everything on it is let go
after it closes ([Input](input.md#the-guide)). No dialog of
XAM's has been answered from an app yet, so the answers (`int?`, the keyboard's text, `null` for cancel) haven't run.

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
