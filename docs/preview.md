# Previewing layouts

`adk360-preview` draws an app's views on the PC, with no console and no xenia. Each view goes to a PNG file, and on
request to a text outline that gives every element's place, size and text. It's quick enough to run after every change.

Developers use it to see a view at the console's 1280 by 720 without starting the app. Agents (Claude Code, Copilot
and the like) use it to check a layout they've written: they read the picture, or the outline when they can't see
pictures.

```powershell
dotnet tool install -g Adk360.Preview
dotnet build -c Release
adk360-preview .
```

```text
App: C:\src\MyApp\bin\Release\net10.0\MyApp.dll
Avalonia: MyApp.App
OK   MyApp.MainView -> MyApp.MainView.png
OK   MyApp.SettingsPage -> MyApp.SettingsPage.png  (1 cut short, 0 overflowing, 0 outside the window: see MyApp.SettingsPage.txt)
2 of 2 drawn, into C:\src\MyApp\preview
```

In a clone of the kit, run it from its project instead of installing it:

```powershell
dotnet run --project pack/Adk360.Preview -c Release -- samples/xaml/WeatherApp --tree
```

## What it draws

The argument can be any of these:

- the app's project file;
- its folder, whose newest `bin/<configuration>/net10.0` build is used (`--build` builds it first);
- the app's assembly, as a `.dll`.

The tool loads the assembly on the PC. An app's own code is ordinary .NET, so it runs there. Avalonia and Skia are
the tool's own, at the kit's Avalonia version, so they match the version the app was built with.

The app's `Application` is set up as the XAML previewer sets it up:

- from a static `BuildAvaloniaApp()` on the class with the app's `Main`, if it has one;
- otherwise from its `Application` class, with Inter as `XboxApp.Run` adds it.

Then the tool's headless window and Skia replace the console's. `App.axaml`, the theme and the app's resources are in
place as they are on the console, and `AppContext.BaseDirectory` is the app's build folder. So pictures and fonts
read from beside `default.xex` are found, and `AppFonts` works.

Without `--view`, it draws every view in the assembly that it can make: each `UserControl` or `Window`, or class with
`InitializeComponent`, that isn't abstract. A view is made with its constructor without parameters. Without that,
it uses one whose parameters are all numbers, text or bools, or have defaults, each given its default value: so
`MainView(double seconds)`, the samples' constructor, gets `0`.

A page of the kit (an `AppPage`) is shown in an `AppFrame` and navigated to, as the app shows it, so its
`OnNavigatedTo` runs. Its address is `/` unless `--navigate` gives one, with a query if the page reads one.
A page made with a constructor for the previewer only (one marked `[Obsolete(..., true)]`, below) has nothing of the
app behind it to navigate with. It's drawn on its own, as the previewer draws it, unless `--navigate` is given. A page
that throws when navigated to is a failure:

```powershell
adk360-preview samples/ui/HubApp --view HubApp.TilePage --navigate "/tile?n=5"
```

Each view is drawn after 20 frames, 1/60 s apart. In that time the app's timers and the kit's idle work (`UiIdle`,
which the hub's sections and the lists are built on) run as they would on the console. `--frames` gives more for a
view that takes longer to settle.

| Option | |
|---|---|
| `--view <view>` | A view to draw; give it once for each view. It can be a class (`Namespace.Class`, or `Class` when the name is unique), `Class.Method` (a static method without parameters that returns the view), or a `.axaml` file, compiled when the tool runs as the previewer compiles it, so a change shows without a build |
| `--out <folder>` | Where the files go. The default is `preview`, beside the project, or beside the assembly when given a `.dll` |
| `--size <w>x<h>` | The window. The default is `1280x720`, the console's. A view's `d:DesignWidth` and `d:DesignHeight` take its place |
| `--frames <n>` | Frames run before the picture is taken (20) |
| `--navigate <address>` | The address a page of the kit is navigated to (`/`) |
| `--tree` | Also writes `<view>.txt`: the outline |
| `--no-design` | Makes the views out of design mode |
| `--build` | Runs `dotnet build -c Release` on the project first |
| `--list` | Lists the views it would draw, and draws nothing |

The exit code is 0 when every view was drawn. Otherwise it's the number of views that failed, up to 100, and each
failure is reported with the exception and where it was thrown. A wrong argument exits with 101.

## The outline

`--tree` writes the visual tree as text. Each line is one element, with its type, `#name`, place and size in the
window, and text:

```text
# HelloXaml.MainView in a 1280x720 window
# type #name [x,y widthxheight] "text"  (marks: cut-short, overflows, outside-window, clipped, hidden)
MainView [0,0 1280x720]
  ContentPresenter #PART_ContentPresenter [0,0 1280x720]
    StackPanel [80,60 1120x600]
      TextBlock [80,60 1120x49] "Hello from the Xbox 360 Homebrew App Development Kit, in XAML"  overflows
      TileGrid #Tiles [80,139 1120x220]
      ...
      TextBlock #Status [80,389 1120x27] "Move with the D-pad or the left stick; A picks a tile."
```

The marks at the end of a line are what to look for:

- **cut-short**: a text that shows an ellipsis (`TextTrimming`).
- **overflows**: a text wider than its place that neither wraps nor is cut short, so the end isn't seen.
- **outside-window**: a text that is visible, isn't inside something that clips it (a scrolled list), and lies past
  the window's edge.
- **clipped**: an element grown by a transform of its own, such as a grid's selected tile, that something around it cuts
  off. The line gives where it's drawn and the clip. A `TileGrid` draws a grown tile only as far as its `PadOutside`
  past its edge. That was 0 unless set, and GuideApp's, HubApp's and TextApp's selected tiles were cut off at the
  grid's edge, on the console too; it now fits the tile template's growth by default: from the start with the kit's
  templates (`TileTemplateBase`), and with any other, a `MixedTileTemplate` too, from the most a selected tile has
  grown so far.
- **hidden**: `IsVisible` is false. Its children aren't listed.

The tool's summary line counts the first four. The `overflows` above is a real finding: HelloXaml's title was wider
than the screen's safe area, and now wraps.

## For agents

To check a layout after changing a view, build the app, then run:

```powershell
adk360-preview <project folder> --tree --view <the view's class>
```

1. Check that the exit code is 0. If it isn't, read the `FAIL` line: the view threw while it was being made or drawn.
2. Read `preview/<view>.txt` and look for `cut-short`, `overflows`, `outside-window` and `clipped`. Then compare the bounds with
   what the layout means: elements that overlap, a panel of zero size, a list with no rows.
3. Look at `preview/<view>.png` when the agent can read images. It's drawn as the console draws it, at the console's
   size.

Name a `.axaml` file instead of the class to see a change before building. The code-behind is still the last build's.

## Showing content in design mode

The tool makes views in design mode, as the previewer does: `Design.IsDesignMode` is true. A view that fetches its
content from the web, a file or the console at runtime shows sample content in design mode instead, so its layout can
be checked with real-looking content. The samples do this:

- **WeatherApp** shows the forecast from its known answer (the JSON its check reads), and fetches nothing.
- **NetworkApp** shows a made-up answer.
- **StorageApp** shows sample notes and writes nothing.
- **VideoApp** shows the clip's line and the player's status as they read while it plays, and plays nothing.
- **GuideApp** shows XAM's dialogs as there, as on the console.

```csharp
if (Design.IsDesignMode)
    model.Forecast = new Forecast(OpenMeteo.Parse(model.City, JsonDocument.Parse(KnownAnswer).RootElement));
else
    _ = Fetch();
```

A view that needs objects only the app has (a service, a data context) can keep a constructor without parameters for
the previewer alone. Mark it obsolete as an error, so that code using it doesn't build:

```csharp
[Obsolete("For the XAML previewer only.", true)]
[EditorBrowsable(EditorBrowsableState.Never)]
public SettingsPage()
{
    InitializeComponent();
    // sample content
}
```

XAML's own design properties work too: `d:DesignWidth` and `d:DesignHeight` size the window, and `d:DataContext` gives
a view model. A resource dictionary or a styles file is drawn on its `Design.PreviewWith` control, as the previewer
draws it. WeatherApp's `Icons.axaml` shows every icon that way:

```powershell
adk360-preview samples/xaml/WeatherApp --view samples/xaml/WeatherApp/Icons.axaml --size 680x360
```

## What it doesn't show

The picture is drawn by the PC's Skia, with the same Avalonia, the same theme and the same fonts as the console, so
the layout is the console's: HelloXaml's title, cut short on the console before it wrapped, was cut at the same letter
in the preview. The tool has been run on Windows and on Linux (Ubuntu 24.04, with
Ubuntu's `dotnet-sdk-10.0`): the outlines were the same on both, and the pictures differed only in how text is
smoothed. The package carries Skia for macOS too, which hasn't been tried. On Linux, Skia needs fontconfig. Some things depend on the console itself:

- The GPU is the PC's. xenia's emulation of the console's GPU draws a few things differently, such as rounded clips,
  image brushes and gradients with many stops, so check those on a console.
- Nothing that calls the console is there: the Guide, XAM's dialogs, `MediaPlayer` (VideoApp's video area is empty), the
  controller, storage devices.
- Time-based motion is drawn at the frame it reached, not as motion.

The tool runs the app's code: each view's constructor, its timers and its idle work, on the PC, with the app's folder
as `AppContext.BaseDirectory`. A view that fetches from the web or writes files does so unless it checks
`Design.IsDesignMode`, and with `--no-design` it does so anyway.

Check timing, input and the console's own services on xenia or a devkit ([Getting started](getting-started.md)).
