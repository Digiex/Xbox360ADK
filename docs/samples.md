# Samples

Sample apps in [`samples`](../samples), each an ordinary .NET 10 project that imports `msbuild\Adk360.targets`: first
two whole apps, WeatherApp and Starfall, then small ones, each about one thing. Build one, then run it on a console, a
devkit or xenia-edge as [Getting started](getting-started.md) says:

```sh
dotnet build samples/input/InputApp/InputApp.csproj -c Release
dotnet run --project samples/input/InputApp/InputApp.csproj -c Release
```

`dotnet build` makes the package (`bin/Release/xbox`), and `dotnet run` makes it and runs it in xenia-edge
(`-p:Adk360RunOn=Devkit`: on a devkit).

| Sample | Shows |
|---|---|
| [`xaml/WeatherApp`](#weatherapp) | a whole app in XAML: a weather forecast from the web, bound lists, vector icons |
| [`game/StarfallApp`](#starfallapp) | a game: shapes moved once a frame, the stick, sounds made in code, a HUD in XAML |
| [`ui/HelloApp`](#helloapp) | the smallest app: a row of tiles |
| [`ui/HubApp`](#hubapp) | a dashboard: a hub of sections, pages, a dialog, the keyboard, the legend |
| [`input/InputApp`](#inputapp) | the controller's buttons, sticks and triggers as routed events |
| [`ui/ListApp`](#listapp) | a thousand rows in a `TileGrid`, scrolled |
| [`ui/TextApp`](#textapp) | sizes and weights, wrapping, text cut short, `Marquee` |
| [`ui/FormApp`](#formapp) | Avalonia's own `Button`, `CheckBox`, `Slider`, `ComboBox`, `ListBox`, `TabControl` and the like, worked with a controller |
| [`ui/ImagesApp`](#imagesapp) | a PNG from the app's folder, decoded on a thread, `Gradients`, placeholders |
| [`ui/AnimationApp`](#animationapp) | a transition, a keyframe animation, motion from `XboxApp.Frame` |
| [`system/GuideApp`](#guideapp) | XAM's message box, keyboard and notification popup (`Guide`), `OverlayDialog`, the console's language and clock, profiles, starting again or another title |
| [`storage/StorageApp`](#storageapp) | files in the app's folder with `System.IO`, and the other drives |
| [`network/NetworkApp`](#networkapp) | HTTPS and HTTP requests with `HttpClient` |
| [`media/VideoApp`](#videoapp) | a video with its sound, subtitles and spectrum: `MediaPlayer` and `VideoView` (needs a profile with media) |
| [`xaml/HelloXaml`](#helloxaml) | HelloApp with its view in XAML |
| [`xaml/BindingXaml`](#bindingxaml) | a XAML view bound to a view model, with styles and resources |

**Layout and code.** The code-only samples keep a view's layout apart from what it does, as a XAML view and its
code-behind are: `MainView.Layout.cs` holds the elements (the ones the code needs as fields) and `InitializeLayout()`,
which builds the tree; `MainView.cs`, the other half of the `partial class`, makes the view's items and takes its
events. The XAML samples have `MainView.axaml` and `MainView.axaml.cs` in their place. [XAML or code](xaml.md)
compares the two.

**Previews.** `adk360-preview` draws every sample's views on the PC ([Previewing layouts](preview.md)):

```sh
dotnet run --project pack/Adk360.Preview -c Release -- samples/xaml/WeatherApp --tree
```

WeatherApp, NetworkApp, StorageApp, VideoApp and GuideApp show sample content in design mode (`Design.IsDesignMode`) in place of what they
fetch or read, so the preview and the XAML previewer show a full layout.

**Checks.** Given a number of seconds (`-p:Adk360Arguments=20`), every sample but HelloApp and HelloXaml
runs a short check of what it shows, raising the controller's events itself, logs PASS or FAIL for each step, and
ends after that long; those two just end.

## WeatherApp

[`samples/xaml/WeatherApp`](../samples/xaml/WeatherApp): a whole app, the weather in a few cities, with its view in
XAML. The forecast comes from [Open-Meteo](https://open-meteo.com/) (free for non-commercial use, no key; the app
credits it), over plain HTTP so no certificate authorities are needed.

![WeatherApp: Tokyo's weather now, the next 24 hours and the week](images/weather.png){ .adk-sample-shot width="960" height="540" loading="lazy" }

- **What it shows:** the weather now (an icon, the temperature, the words, feels-like, the day's high and low),
  humidity, wind, sunrise and sunset, the next 24 hours every three, and seven days, each with a bar for its low and
  high on the week's range.
- **Buttons:** LB and RB (or the D-pad) go through the cities, A fetches again, Y finds a city by name with the
  console's keyboard (`Guide.ShowKeyboardAsync`) and Open-Meteo's place search. A city's forecast is kept ten minutes,
  so going back to one shows it at once.
- **The parts:** `OpenMeteo.cs` fetches with `HttpClient` and reads the answer with `JsonDocument`, which needs no
  reflection; `Forecast.cs` makes it into view models of ready-made text; `MainView.axaml` shows them through compiled
  bindings, the hours and days as `ItemsControl`s with `DataTemplate`s.
- **XAML's tools:** the icons are vector drawings in `Icons.axaml` (`DrawingImage`), found by name through a value
  converter; the sky behind is a style picked by `Classes.night` and `Classes.grey`; the forecast fades in with a
  transition. The hours and the days are `ItemsControl`s, whose template `XboxTheme` has.

```sh
dotnet run --project samples/xaml/WeatherApp/WeatherApp.csproj -c Release
```

Its check (`-p:Adk360Arguments=45`) reads a known answer, then fetches live: 12 steps, all passing in xenia-edge and on
the devkit (2026-12-10). The first run on the devkit straight after it booted timed out on its first fetch; A tries
again, and the runs after passed.

## StarfallApp

[`samples/game/StarfallApp`](../samples/game/StarfallApp): Starfall, a small game. Stars fall to be caught for points,
rocks to be dodged; five stars in a row raise the multiplier, up to ×5, and a star missed resets it. A blue orb is a
shield that takes one rock. Three rocks end the game, and the best score is kept beside `default.xex`. It gets faster
over the first two minutes.

![StarfallApp: a star just caught, its sparks and +10, more stars falling, the score at ×2](images/starfall.png){ .adk-sample-shot width="960" height="540" loading="lazy" }

- **Buttons:** the left stick (by how far it's pushed) or the D-pad steers, A starts, Start pauses, Back and Start
  together quit.
- **The game apart from its drawing:** `Game.cs` holds the catcher, what falls, the score and the lives, moved on by
  `Step` with the time since the last frame, in steps of at most 50 ms, so a slow frame moves it as far as quick ones
  would. Its events (a star caught, a rock hit, game over) make the sparks, the points that float up, the shake and the
  sounds.
- **Drawing:** `MainView` makes a shape for each falling thing (a `Path`, a `Polygon`, `Ellipse`s) when it first falls,
  and once a frame (`XboxApp.Frame`) sets its transform's matrix, its place and turn; the compositor moves it without
  laying anything out again. The catcher, the HUD and the title, pause and game-over screens are in `MainView.axaml`,
  bound to the game, with a style animation for the prompt.
- **Sounds made in code:** `Sounds.cs` writes a few tones and a thud as WAV files in memory as the app starts and
  reads them with `Sound.FromWav`; no sound files ship. `Adk360Media` in the project puts `adkmedia.dll`, which plays
  them, beside `default.xex`.

```sh
dotnet run --project samples/game/StarfallApp/StarfallApp.csproj -c Release
dotnet run --project samples/game/StarfallApp/StarfallApp.csproj -c Release -p:Adk360Arguments=demo
```

The second plays itself, starting again three seconds after each game over: an autopilot heads for the lowest star it
can reach and steers around rocks. Its check (`-p:Adk360Arguments=40`) drops stars, an orb and rocks onto the catcher
and goes through a game: 14 steps, all passing in xenia-edge and on the devkit (2026-12-10), where it played at about
56 frames a second.

## HelloApp

[`samples/ui/HelloApp`](../samples/ui/HelloApp): the smallest app on the kit.

![HelloApp: a heading and a row of coloured tiles, the first selected](images/hello.png){ .adk-sample-shot width="960" height="540" loading="lazy" }

- **What it shows:** a heading, a row of tiles the controller moves through, and a line saying what the controller
  last did. A picks a tile.
- **The splash:** it has a `SplashScreenImage.png` beside the project, and holds it until its view has been laid out
  ([The splash screen](splash-screen.md)).
- **The theme:** `XboxTheme`, the kit's own, as it draws everything from the kit's controls, panels and text.

```sh
dotnet build samples/ui/HelloApp/HelloApp.csproj -c Release
```

Given a number of seconds (`-p:Adk360Arguments=30`), it ends by itself after that long, for a test run.

The app is [`App.cs`](../samples/ui/HelloApp/App.cs) (the application and `Main`), with its view in
[`MainView.cs`](../samples/ui/HelloApp/MainView.cs) and [`MainView.Layout.cs`](../samples/ui/HelloApp/MainView.Layout.cs).

## HubApp

[`samples/ui/HubApp`](../samples/ui/HubApp): a dashboard-shaped app, putting the kit's [controls](controls.md)
together.

![HubApp: the colours section of a hub, a grid of numbered tiles](images/hub.png){ .adk-sample-shot width="960" height="540" loading="lazy" }

- **A hub of three sections:** LB and RB, or the D-pad past a section's edge, move between them.
    - *colours*: a `TileGrid` of tiles, two lines. A opens a page about the tile (`/tile?n=7`).
    - *list*: `RowTemplate` rows with an icon, two lines of text and a detail. A asks, in an `OverlayDialog`, whether
      to mark the row done.
    - *type*: the `OnScreenKeyboard`, with what's typed above it.
- **Pages by address:** an `AppFrame` with B for back.
- **The legend:** a `ButtonLegend` in the footer that follows the focus.

```sh
dotnet run --project samples/ui/HubApp/HubApp.csproj -c Release -p:Adk360Arguments=40
```

Given a number of seconds (`-p:Adk360Arguments=40`, as here), it runs a short script through all of that instead, raising the
controller's events itself, and logs PASS or FAIL for each step.

The app is [`App.cs`](../samples/ui/HubApp/App.cs) (`Main` and the script), with the pages in
[`HomePage.cs`](../samples/ui/HubApp/HomePage.cs) and [`TilePage.cs`](../samples/ui/HubApp/TilePage.cs), each with its
layout in a `.Layout.cs` beside it.

## InputApp

[`samples/input/InputApp`](../samples/input/InputApp): the controller as the kit gives it. A key for every button
lights while the button is held (`GamePad.ButtonDownEvent`, `ButtonUpEvent`), each stick moves a dot in its pad
(`ThumbStickMovedEvent`, -1 to 1, up positive), and each trigger fills a bar (`TriggerMovedEvent`, 0 to 1). The events
go to the focused element and bubble up, so the view, focused, takes them all with `AddHandler`. Any of the four
controllers drives it, and the line under the keys says which one an event came from (`UserIndex`). The line also names
the media remote's buttons (`GamePad.MediaCommandEvent`) and shows what a USB keyboard or a chatpad types. Its check also
logs which slots have a controller in them (`GamePadInput.ReadController`).

![InputApp: a key for each of the controller's buttons, two stick pads and two trigger bars](images/input.png){ .adk-sample-shot width="960" height="540" loading="lazy" }

## ListApp

[`samples/ui/ListApp`](../samples/ui/ListApp): a thousand rows in a vertical `TileGrid` with `RowTemplate`. The D-pad
moves a row, LB and RB a page (`TileGrid.Page`), A marks a row, and the rows' longer subtitles scroll while the row is
selected. The grid makes only the rows near the screen and reuses them as it scrolls; the check counts them.

![ListApp: rows of a thousand-row list, the first selected](images/list.png){ .adk-sample-shot width="960" height="540" loading="lazy" }

## TextApp

[`samples/ui/TextApp`](../samples/ui/TextApp): text. Five sizes and weights, a paragraph that wraps at its width, a line
cut short with "…", and rows whose long lines scroll in a `Marquee` while the row is selected (a tile template's
`OnSelected` calls `Marquee.Select`). `TextLabel`, the kit's `TextBlock`, keeps its measure while its text and width
stay the same, and cuts text that doesn't fit short with "…" unless its `TextTrimming` says otherwise.

![TextApp: text in five sizes and weights, a wrapped paragraph and scrolling rows](images/text.png){ .adk-sample-shot width="960" height="540" loading="lazy" }

## FormApp

[`samples/ui/FormApp`](../samples/ui/FormApp): Avalonia's own controls, in the kit from 1.4.0. Buttons, a check box,
radio buttons, a switch, a slider with two progress bars, a drop-down list, a text box, an expander and a list, on the
first page of a `TabControl`. Nothing in the view is set up for the controller: `XboxTheme` draws each control, with an
accent frame on the focused one, and `PadKeys` gives it the controller ([Controls](controls.md#avalonias-own-controls)).
The D-pad moves between them and changes the slider, A presses, opens the list or the console's keyboard, B closes.
The third page has a `Menu`, a `TreeView`, a `NumericUpDown`, a `DatePicker` and a `Calendar`, which `XboxTheme` has no
template of its own for: they take `SimpleTheme`'s, made when the page is first shown.

![FormApp: a page of buttons, switches, a slider, a drop-down list, a text box and a list](images/form.png){ .adk-sample-shot width="960" height="540" loading="lazy" }

## ImagesApp

[`samples/ui/ImagesApp`](../samples/ui/ImagesApp): pictures. `Assets\picture.png` goes beside `default.xex` (the
project's `None` item) and is read with `new Bitmap(path)` from `AppContext.BaseDirectory`, once on the UI thread and
once on a thread of its own (`Task.Run`), so a large picture doesn't hold up the frames while it decodes. Beside them,
a gradient made in code (`Gradients.VerticalFill`) and `Palette.PlaceholderBrush`'s colours.

![ImagesApp: a PNG, generated gradients and placeholders](images/images.png){ .adk-sample-shot width="960" height="540" loading="lazy" }

## AnimationApp

[`samples/ui/AnimationApp`](../samples/ui/AnimationApp): three ways to move things, all on the UI thread. A
`DoubleTransition` on a `TranslateTransform`'s `X` slides the square across when A sets a new `X`; an `Animation` of
keyframes pulses a bar's opacity for ever; and a handler of `XboxApp.Frame`, raised once a frame, turns a spinner by
the clock and counts the frames drawn a second.

![AnimationApp: a sliding square, a pulsing bar and a spinner](images/animation.png){ .adk-sample-shot width="960" height="540" loading="lazy" }

## GuideApp

[`samples/system/GuideApp`](../samples/system/GuideApp): the console's own dialogs. `Guide.ShowMessageBoxAsync` and
`Guide.ShowKeyboardAsync` open XAM's message box and keyboard over the app, which goes on drawing underneath; each is a
task answered when the dialog closes (null when it's cancelled). The message box has up to three buttons to pick from.
`Guide.ShowNotification` shows a popup that goes by itself. `OverlayDialog`, beside them, is drawn by the app
itself. Three more tiles show the console's language and region (`ConsoleLanguage`), have its clock set if it's wrong
(`ConsoleClock`), and start the app again (`XboxApp.Restart`). From 1.4.0 the grid scrolls sideways to more: who is
signed in (`ConsoleProfile`), the sign-in dialog, the keyboard's modes, the popup icons, starting a title with launch
data (`XboxApp.Launch`, here the app itself) and the pass-code box. [The console's own features](console.md) has each.
The check answers only the overlays: XAM's dialogs wait for a person.

![GuideApp: seven tiles, from the message box and the keyboard to the language, the clock and starting again](images/guide.png){ .adk-sample-shot width="960" height="540" loading="lazy" }

## StorageApp

[`samples/storage/StorageApp`](../samples/storage/StorageApp): files with .NET's `System.IO`. The app's folder, the
one `default.xex` is in, is `game:`, which .NET names `/game:/` (`AppContext.BaseDirectory`). The app keeps a count of
its launches in `data\launches.txt`, A adds a line to `data\notes.txt`, and X deletes it. It also lists the other drives there
are, with their free space ([Files and drives](files.md)); xenia-edge has none. The folder can be written
when the app runs from the hard drive or a USB stick; xenia-edge needs `--allow_game_relative_writes`, which
`dotnet run` passes.

![StorageApp: the app's folder, its launch count and its notes](images/storage.png){ .adk-sample-shot width="960" height="540" loading="lazy" }

## NetworkApp

[`samples/network/NetworkApp`](../samples/network/NetworkApp): requests with .NET's `HttpClient`, awaited so the
frames go on while it waits. It fetches `https://example.com/` at the start and again on A, after making sure the
console's clock is right (`ConsoleClock.EnsureAsync`), and `http://example.com/` on X, and shows the status, the
size, the time and the first headers ([Networking](networking.md)).

![NetworkApp: an HTTPS request's status, size, time and headers](images/network.png){ .adk-sample-shot width="960" height="540" loading="lazy" }

## VideoApp

[`samples/media/VideoApp`](../samples/media/VideoApp): a clip (H.264 and AAC, 854x480, 5 seconds) played with
`MediaPlayer` and shown in a `VideoView`; A plays and pauses, LB and RB seek a second, X starts over, Y turns the subtitles off
and on (`clip.srt`, beside the clip). Under the video the sound's spectrum moves as it's heard (`GetSpectrum`), and
`ScreenSaver.Suppressed` keeps the screen from dimming while it plays. Its project
sets `Adk360Media`, which puts `adkmedia.dll` beside `default.xex`, as `tools\Build-MediaDll.ps1` built it
([Media playback](media.md)). Its check opens a missing file and a second player (both refused), reads the first
frame's colours, plays, pauses, seeks, plays to the end and again, closes and opens it five times with the native heap
checked, and plays a clip without sound. In Xenia all 21 steps pass (2026-12-28).

![VideoApp: a video playing with a subtitle, the sound's spectrum and its format below](images/video.png){ .adk-sample-shot width="960" height="540" loading="lazy" }

## HelloXaml

[`samples/xaml/HelloXaml`](../samples/xaml/HelloXaml): HelloApp with its view in XAML. `App.axaml` adds the kit's
theme, `MainView.axaml` lays out the heading, the `TileGrid` (its tile template an object made in the XAML) and the
status line, and `MainView.axaml.cs` does what HelloApp's `MainView.cs` does. Avalonia's XAML compiler compiles both
files when the app builds ([XAML or code](xaml.md)).

![HelloXaml: HelloApp's view, laid out in XAML](images/helloxaml.png){ .adk-sample-shot width="960" height="540" loading="lazy" }

## BindingXaml

[`samples/xaml/BindingXaml`](../samples/xaml/BindingXaml): a XAML view bound to a view model. A adds one, B takes one
away and X starts again; the code-behind only changes the model (`Counter.cs`, with `INotifyPropertyChanged`), and
compiled bindings (`x:DataType`, `AvaloniaUseCompiledBindingsByDefault`) show its count, a bar's width and the last
button. Brushes are resources, the text's looks are styles picked by class, and a `Classes.full` binding switches the
bar's style when the count is full. The button legend's texts are attached properties set in the XAML.

![BindingXaml: a count of 0 of 20, a bar and the last button pressed](images/binding.png){ .adk-sample-shot width="960" height="540" loading="lazy" }

## Tests that are apps too

[`tests`](../tests) holds apps that measure and check the kit on a console:

- **AvaloniaBench**: how fast Avalonia animates on the console ([AvaloniaBench](bench.md)).
- **ControlsCheck**: checks the controls on the console and logs PASS or FAIL for each ([Controls](controls.md)).
- **NotifyCheck**: shows one of the console's popups at each corner and in the middle and logs where the console
  put each ([Console runs](console-runs.md#popups)).
- **LongNames**: checks that an app and an assembly whose file names were cut to the console's 42 characters still
  start and load by their names.
- **PluginCheck**: compiles a plugin's native image on the console, beside a broken one that mustn't stop it, and runs
  the plugin from it ([AOT](aot.md), "Compiling on the console").

**NativeImagesCheck** runs on the PC: the files, the address ranges and the broken images of the same.
