# Getting started

From nothing to an app on a console. The kit comes from NuGet: a project names the kit's SDK, and the first build
brings in the kit, the runtime and Avalonia. A [release's zip](#the-kit-as-a-download) has the same kit, with the
samples.

## What's needed

- **A PC with Windows, Linux or macOS** and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0):
  its installer, `winget install Microsoft.DotNet.SDK.10` on Windows, or the packages or install script for Linux
  that page lists. Every step below is a `dotnet` command; nothing needs PowerShell.
- **An internet connection** for the first build, which fetches the kit's packages and Avalonia from NuGet.
- **An Xbox 360 that runs unsigned code** (RGH or JTAG), or a devkit.
- **Optional:** [xenia-edge](https://github.com/has207/xenia-edge), to try apps on the PC. (Compiling an app ahead of
  time downloads one of its own.)

That's all: the packages have the runtime built already. WSL and the runtime's sources are needed only to change the
runtime ([Building from source](building-from-source.md)).

## 1. Make an app

```sh
dotnet new install Adk360.Templates
dotnet new xbox360app -o HelloApp
cd HelloApp
```

`HelloApp` is the kit's HelloApp sample as a project of its own: a view with text, a list and the controller's
buttons. Its project file starts `<Project Sdk="Adk360.Sdk/VERSION">`, which brings the kit's build, its libraries and
the runtime ([NuGet packages](nuget.md) lists them).

## 2. Build it

```sh
dotnet build -c Release
```

The package is `bin/Release/xbox`. It contains:
- the host `default.xex`;
- `app.txt`, which names the app's assembly for the host, followed by `Main`'s arguments;
- `splash.raw`, the app's splash screen (see "The splash screen" below);
- the app's assemblies, Avalonia and the libraries the app uses.

The console's drive holds file names of up to 42 characters. An assembly with a name over 38, such as
`System.ComponentModel.EventBasedAsync.dll` or an app's own, is renamed (`System.ComponentModel.EventBased~1.dll`), and
`names.txt` tells the host its real name. 38 leaves room for the `.new` or `.old` an updater adds while it swaps a file
in. Other files with names over 42 can't be renamed for you, so the build names them in a warning. A warning also
names any library the runtime doesn't have.

`files.txt` lists every file of the package, a path a line, sorted; `aot` rewrites it with the images it adds. An app
that updates itself can compare it with its folder: the host loads every DLL beside `default.xex`, so a DLL an older
release had and this one doesn't would still load.

`dotnet publish` makes it too, in the publish folder (`bin/Release/net10.0/publish`, or the folder `-o` names), from
the files publish lays out; copy that folder to the console as it is:

```sh
dotnet publish -c Release -o out
```

The runtime comes from the kit's runtime package, not from a .NET runtime pack, so publish takes no runtime
identifier (`-r`) and isn't self-contained. `-p:Adk360Aot=true` compiles the published package ahead of time
([Ahead of time](aot.md)).

## 3. Run it

- **RGH console:** copy the package folder to the console, such as to `Hdd1:\Apps\HelloApp`, and start its
  `default.xex` from your dashboard. The `default.xex` runs as it is. An FTP client works where the console's
  dashboard runs an FTP server.

Running in xenia-edge or on a devkit needs to know where things are first. The kit's command-line tool, `adk360`,
saves the settings and lists what's set:

```sh
dotnet tool install -g Adk360.Tool
adk360 configure --xenia C:/xenia/xenia_edge.exe --devkit 192.168.1.50
```

`--xenia` is xenia-edge's executable (on Linux, its build's binary), and `--devkit` a devkit's address. Either can be
left out, and set later the same way. They're saved in the user's folder for the kit: `%LOCALAPPDATA%\Adk360\config.json`
on Windows, `~/.local/share/Adk360/config.json` on Linux, `~/Library/Application Support/Adk360/config.json` on macOS.

- **xenia-edge:** `dotnet run` builds the package and runs it in xenia-edge, printing the app's log as it's written:

    ```sh
    dotnet run -c Release
    ```

    Xenia is an emulator: an app can behave differently there, and its timings aren't the console's.
    `-p:Adk360RunHeadless=true` runs it without xenia's window.
- **Devkit:** the same with `-p:Adk360RunOn=Devkit`:

    ```sh
    dotnet run -c Release -p:Adk360RunOn=Devkit
    ```

    It does the following, over XBDM:

    1. sends the package to `HDD:\DEVKIT\HelloApp`, where a devkit keeps its titles (`-p:Adk360RunFolder=HDD:\Apps`
       sends it to `HDD:\Apps\HelloApp` instead, on an RGH console with XBDM, say), as it is: the `default.xex`, the
       `.ni.dll` images and title DLLs such as `adkmedia.dll` the build writes are unencrypted and unsigned, and a
       devkit's kernel (RGLoader's) loads them with no conversion, as an RGH console does;
    2. starts it;
    3. copies the app's log (`default.log`) and the console's debug output back when the app ends, into
       `devkit-HelloApp` beside the project.

    It waits up to 300 s for the app to end. After that the app is left running on the console, the debug output
    stops being recorded, and the log so far is copied back. `-p:Adk360RunSeconds=<s>` changes the wait. In xenia
    there's no limit by default: the run lasts until the app ends or xenia is closed, and with `Adk360RunSeconds` set
    xenia is stopped after that many seconds.

`adk360 run` and `adk360 devkit` do the same for a package folder that's already built ([NuGet packages](nuget.md)).
These steps were run on 2026-12-10 on Windows, from nuget.org's 1.0.0 packages with an empty package cache: the app
built, ran in xenia-edge, and was sent to a devkit and started there.

To leave an app, hold BACK and START together for a second (not counted while the Guide or one of XAM's dialogs is up; an app turns it off with `XboxApp.ExitOnBackAndStart = false`), or have the app call `XboxApp.Exit()`. The host then
goes back to the dashboard.

## Unhandled exceptions

An exception the app's code throws on the UI thread, and doesn't catch, ends the app by default: `XboxApp.Run` writes
it to the log as `XboxApp: unhandled: ...`, finishes the frame in flight, closes a media player that's still open,
tells the user in the console's message box ([below](#when-the-app-ends-by-itself)), and returns 1, and the host goes
back to the dashboard.

An app that should keep running handles such exceptions with Avalonia's `Dispatcher.UIThread.UnhandledException`
and sets `e.Handled`:

```csharp
static Control Start()
{
    // Here, in the content function: Avalonia is set up by now, not yet in Main before XboxApp.Run.
    Dispatcher.UIThread.UnhandledException += (_, e) =>
    {
        Console.WriteLine($"unhandled: {e.Exception}");
        e.Handled = true;
    };
    return new MainView();
}

public static int Main(string[] args) => XboxApp.Run<App>(Start);
```

The event sees every exception thrown on the UI thread:

- **In a dispatcher job:** a callback given to `Dispatcher.UIThread.Post`, a continuation after an `await` on the UI
  thread, and layout. Avalonia offers these to the event itself.
- **In a handler the frame loop calls:** `XboxApp.Frame`, `XboxApp.FirstPresented`, and the controllers' routed events
  (`GamePad.ButtonDown` and the others) that `XboxApp.Run` raises from the controllers' states. The kit catches these and
  rethrows each, with its stack trace, in a dispatcher job of the highest priority, which runs before the frame's other
  jobs (for `FirstPresented`, which is raised after them, in the next frame).
  The handler that threw doesn't stop the others: the rest of the frame's `Frame` handlers and the rest of the
  controller's events are still raised, and a press is raised once, not again every frame.

The event doesn't see an exception thrown by a `DispatcherTimer`'s `Tick` handler. Avalonia (12.2.1) keeps it in the
tick's task, which nothing awaits, and the timer stops for good. A `Tick` handler that may throw should catch its own
exceptions. To send one to the event, rethrow it in a posted job:
`Dispatcher.UIThread.Post(ExceptionDispatchInfo.Capture(e).Throw, DispatcherPriority.Send)`.

The event doesn't see exceptions on other threads. .NET's `AppDomain.CurrentDomain.UnhandledException` reports those,
but the process ends after them. `TaskScheduler.UnobservedTaskException` reports a failed task that nothing awaited.

A failed render (an exception on the render thread) still ends the app, with `XboxApp: render failed: ...` in the log.

### When the app ends by itself

The user sees why in the console's own message box, with an error icon: the app's name, the exception's type and
message, the first lines of where it was thrown, the exit code and where the log is.

- **An exception on the UI thread** that nothing handled, also one thrown as the app makes its content: the box comes at
  once, over the app's last frame, and the app ends when it's answered, or after two minutes. Nothing of the app's runs
  meanwhile but the drawing.
- **An end the host makes** (an exception on another thread, the JIT's pool full, a failed assertion or an abort in the
  runtime, an exit with another status than 0) can't show a box as it happens. Its reason is written to
  `game:\last-exit.txt`, by the host or the kit, and the box comes over the first frame of the app's next start. The file
  is deleted as it's read.
- **No box comes** after a fault in native code that stops the title in the console's own crash screen, a hang or the
  power switch, as nothing is written then. Nor does one when the app ends before its first frame at every start: the
  app itself shows the box, so the reason is in the file and the log only.
- **An app that ends again and again** soon after it starts shows the box three times in a row, and then ends without
  one until it has run for a minute (`game:\crash-boxes.txt` holds the count).

```csharp
XboxApp.ShowsCrashBox = false;                             // no box at all
XboxApp.CrashText.Title = "{0} on pysähtynyt";             // the texts, in the app's language (CrashText)
XboxApp.Crashed += (_, e) =>                               // before the box: e.Exception, or e.WasLastRun
    Log.Write($"{e.Reason}\n{e.Details}");                 // e.ShowsBox = false leaves this one out
```

All three are set in `Main`, before `XboxApp.Run`. `last-exit.txt` is `status=<decimal>`, `reason=<one line>`, then any
lines of details.

## HTTPS

.NET's `HttpClient` checks a server's certificate against the authorities in the app's `ssl\cert.pem`. The build puts
Mozilla's in every package (190 KB, from [curl.se](https://curl.se/docs/caextract.html)), so HTTPS works with nothing to set up.

- **Another file:** set `Adk360CertificateFile` in the project to its path, such as `<Adk360CertificateFile>Assets\cacert.pem</Adk360CertificateFile>`,
  or put it at `ssl\cert.pem` beside the project. It's a PEM file, and goes in the package as `ssl\cert.pem` whatever it's called.
- **A path with no file** is a warning in the build. The package then gets no certificate file, rather than the kit's, which
  may trust more than the app means to.
- **None:** `Adk360CertificateFile` set to `none` leaves the kit's out. An `ssl\cert.pem` the project copies to its own output is kept.
- **When it's missing on the console** (not copied, or deleted), no server is trusted. The first request that fails for it
  writes a line to the log and shows the console's message box, once a run.
- **The console's clock** has to be right too: certificates aren't valid before their first day. The kit
  [sets a wrong one](#the-consoles-clock).

```csharp
XboxApp.ShowsCertificateBox = false;                       // no box; the log still says it
XboxApp.CertificateText.Title = "Ei suojattua yhteyttä";   // the box's texts, in the app's language (CertificateText)
```

## The console's clock

A console with no working clock battery starts in the past after every power cut, and then every HTTPS request fails. So
`XboxApp.Run` checks the clock, and when it's older than the app's build it asks `time.windows.com` for the time and sets
the console's clock, in the background. It asks too, once a run, when a server's certificate is out of its dates, or an app's
own `RemoteCertificateValidationCallback` refuses one, for a clock that's behind some other way. One that's ahead isn't set back, as the time server's answer isn't signed and an expired certificate
would pass: the log says so, and the user sets it in the console's settings. Nothing is sent when the clock looks right, and a clock Xbox Live sets is left alone. The log
says what was done (`ConsoleClock: set to …`).

An app that loads over HTTPS as it starts waits for it, as a request made before it's done fails:

```csharp
await ConsoleClock.EnsureAsync();      // at once when the clock is fine; false when it couldn't be set
```

With no network that takes over two minutes to give up, so an app may stop waiting sooner:
`await ConsoleClock.EnsureAsync().WaitAsync(TimeSpan.FromSeconds(10))` throws a `TimeoutException`, and the kit goes on trying.

`ConsoleClock.SetsItself = false` before `XboxApp.Run` leaves the clock alone, for an app with a setting for it, say;
`EnsureAsync` still sets it when called.

## The console's language

`ConsoleLanguage` gives the console's language and region, and the language they suggest:

```csharp
ConsoleLanguage.Language                                   // the menus' language: en
ConsoleLanguage.Region                                     // the region: FI
ConsoleLanguage.Suggested                                  // from both: fi
ConsoleLanguage.Choose(new[] { "en", "fi", "pt-BR" })      // the best of the languages the app has; else the first
```

The console has no menus in Finnish, Danish, Greek, Hungarian, Slovak or Czech, so in those countries the region's language comes
first, and so it does in Sweden and Norway. Elsewhere it's the menus' language: as spoken in the region (`pt-BR`), then
alone (`pt`). `Candidates` is the whole list, best first. .NET's own `CultureInfo.CurrentUICulture` is always the
invariant culture on the console. On a PC, these are Windows' language and region.

## Starting the app again

`XboxApp.Restart()` ends the app and starts it again, after an update of its own files, say. The app starts again before
`XboxApp.Run` returns, so what `Main` does after `Run` isn't run: save what's needed first.

## The title ID

The console knows a title by its title ID, eight hex digits in its XEX: it keeps the title's saves under it, and shows
its name to friends. An app has none of its own by default: it runs as the Xbox Dashboard, `FFFE07D1` (checked on the
devkit, 2026-12-16). To give the app an ID, and a name with it:

```xml
<Adk360TitleId>41444B01</Adk360TitleId>
<Adk360TitleName>My App</Adk360TitleName>
<Adk360TitleIcon>icon.png</Adk360TitleIcon>
```

- **The icon:** a 64x64 PNG of at most 32 KB, by its path from the project; the build stops on any other. It's kept in
  the XEX with the name, where file managers and dashboards look for a title's icon.
- **A name or an icon without an ID:** both can be set without `Adk360TitleId`. The app still runs as the Xbox
  Dashboard, and the console's own screens and friends show that; only what reads the XEX itself, such as
  Silverdash360's file browser, shows the app's own. An icon with no name set goes with the app's name.
- **Where it goes:** the build writes them into the package's `default.xex`, and an ahead-of-time build keeps them in
  the host it puts there, with no relinking (`adk360 title <default.xex>` shows what a package has).
- **No ID at all:** an XEX without one runs as `00000000` on the console; the build never makes one.
- **Apps from before this:** every app was `5853444B`. What such an app saved through the console's own storage
  under that ID isn't found under another; `Adk360TitleId` set to `5853444B` keeps it. Files the app writes beside itself
  (`game:\`) don't depend on the ID.

## The splash screen

As in a Silverlight app, put a `SplashScreenImage.png` beside the project. It has to be a PNG (a JPEG is refused: save it as a PNG first). It's shown from the moment
the app starts until its first frame. On a devkit, HelloApp's was up for about 15 seconds while the runtime and
Avalonia started.

- **Size:** up to 1280x720. A larger image is scaled down to fit, and a smaller one is centred on black.
- **Another file:** to use a different image, set `Adk360SplashScreen` in the project to its path.
- **How it's packaged:** the build converts the image to `splash.raw` in the package, so it can be replaced per app
  without rebuilding the host.
- **Without one:** the app gets the kit's own, "Powered by" Digiex and the Xbox 360 Homebrew ADK
  (`msbuild\DefaultSplashScreen.png`). An app made with `dotnet new xbox360app` starts with no image of its own, so
  it shows the kit's until you add one. `Adk360SplashScreen` set to `none` leaves the splash out, and the app shows
  the vulkan4xenon logo once its GPU opens.

**Keeping it up until the app is ready.** By default the splash goes as soon as the app draws its first frame. An app
with more to load can hold it, as HelloApp and HelloXaml do:

```csharp
SplashScreen.Hold();                 // in Main, before XboxApp.Run
...
SplashScreen.Dismiss();              // once the first screen has what it shows
```

- **Holding until a task ends:** `SplashScreen.Hold(LoadAsync())` dismisses the splash when the task ends.
- **A time limit:** `Hold()` dismisses it after 60 seconds, with a line in the log, in case the app never does.
  `Hold(maxSeconds: 20)` sets another limit, and `Hold(0)` holds it until `Dismiss`, however long that takes.
  `Hold(LoadAsync())` has no limit unless it's given one.
- **While it's held:** `XboxApp.Run` keeps running the app's jobs, its timers and the controllers once a vblank. It
  draws one frame of the splash's image alone at the start, while the first page is being built, and then nothing
  more (but for frames of that same image while a console notification shows). `XboxApp.FirstPresented` is raised
  for that frame, so it doesn't mean the app's own content is on screen: `SplashScreen.Dismissed` does. The mouse is
  not read until then.
- **When it goes:** the first frame after `Dismiss` replaces it. `SplashScreen.Dismissed` is raised just before.

**Fading.** The splash fades in over half a second as the app starts, as the vulkan4xenon logo does. When the app's
frames begin, it fades out over `SplashScreen.FadeOutMs`, 400 ms by default; set 0 to have it go at once.
- **How the fade-out works:** the app's first frame draws the same image over its content, centred on black as the
  console showed it, so the hand-over can't be seen. That layer then fades out on the GPU, and the app shows through.
- **When it starts:** the fade starts once that first frame is on screen, because a first frame takes a few hundred
  milliseconds to draw.
- **Notifications:** XAM's notifications ("Player1 signed in") show over the splash. Until the app's first frame,
  xsdk hands the splash to the console's swap every frame while vulkan4xenon is between submits, and XAM draws its
  notifications in those frames. A held splash is covered by the kit's own frames (`Guide.KeepsPresenting`).

HelloApp holds its splash until its view has been laid out.

## Your own app

An app is a .NET 10 console project on the kit's SDK. `dotnet new xbox360app` makes one; by hand, the whole project
file is:

```xml
<Project Sdk="Adk360.Sdk/VERSION">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
  </PropertyGroup>
</Project>
```

With the kit as a download instead, the project is on `Microsoft.NET.Sdk` and imports the kit's build:
`<Import Project="<the kit>\msbuild\Adk360.targets" />`.

Its `Main` hands an Avalonia application and its view to `XboxApp.Run`:

```csharp
public class App : Application
{
    public override void Initialize() => Styles.Add(new SimpleTheme());
}

public static class Program
{
    public static int Main(string[] args) => XboxApp.Run<App>(() => new MainView());
}
```

`SimpleTheme` gives every Avalonia control its template. An app that builds its screens from panels, borders,
text, images and the kit's controls ([controls.md](controls.md)) can add `Adk360.Controls.XboxTheme` in its place:
it templates only the window, `ContentControl`, `UserControl`, `ItemsControl` and `ScrollViewer`, and the start is shorter: adding it takes 0.11 s on the console where SimpleTheme takes 0.49 s, and Silverdash360 reached its first frame 0.2–0.3 s sooner.
Templated controls of Avalonia's (`Button`, `TextBox`, `ListBox` and the rest) draw nothing under it. Its
window's text is white (`Palette.Text`), so a `TextBlock` with no colour of its own shows on the black window.

The screen is 1280x720 in Avalonia's units. On a 1080p widescreen TV the app draws at 1920x1080, the layout scaled 1.5, so text is as sharp as the console's own; elsewhere it draws at 1280x720 and the console scales it to the TV's mode, except on a standard-definition TV (480i, 576i), where the frame is drawn onto the console's own front buffer, across it on a widescreen setting and between black bars on 4:3. `XboxApp.Native1080p = false` before `XboxApp.Run`, or an `env:ADK360_DISPLAY=720p` line in `app.txt`, keeps it at 1280x720. The controller's buttons, sticks and triggers
come as routed events on the focused control (`GamePad.ButtonDownEvent` and the others in `Adk360.Input`). They
bubble up, so take them with `AddHandler`. [controls.md](controls.md) lists the controls.

All four controllers drive the app, as on the Silverlight runtime: whichever slot a controller took (the quadrant of
its ring of light), its presses reach the focused control. Each event's `UserIndex` (0 to 3) says which controller it
came from; `-1` marks an event raised by code. `XboxApp.GamePads.LastUserIndex` is the controller that last pressed a
button. An app for one player at a time sets `XboxApp.GamePadUserIndex` to 0-3, and only that controller is read (one
left out while it holds something is let go: its ups are raised, as they are for a controller unplugged or switched off); -1, the default, reads all four. Each controller keeps its own state: a D-pad direction held on one repeats while another
presses, BACK and START end the app only when held together on the same controller, and after the Guide closes each
controller's input comes back once everything on it is let go. [Input](input.md) has the rest: the media remote, USB
keyboards and chatpads, the dead zones and the Guide's pause.

[HubApp](samples.md#hubapp), in the kit's samples, puts the kit's controls together the way a dashboard does: a `Hub` of three sections (a
`TileGrid` of tiles, a list of `RowTemplate` rows, the `OnScreenKeyboard`), an `AppFrame` with a page for a tile (A
opens it, B comes back), an `OverlayDialog` asking about a row, and a `ButtonLegend` that follows the focus. Given a
number of seconds (`-p:Adk360Arguments=40` on `dotnet build` or `dotnet run`), it runs a short script through all of that, raising the
controller's events itself, and logs PASS or FAIL for each step; on the devkit (2026-12-07) all twelve passed, the footer's legend following the focus through the three sections among them.

The other samples ([Samples](samples.md)) each show one thing: the controller, a long list, text, pictures,
animation, XAM's dialogs, files and the network. Views can be laid out in XAML too: [XAML or code](xaml.md).

### Fonts

By default an app gets Inter (Avalonia.Fonts.Inter, 1.9 MB), which covers Latin, Greek and Cyrillic, and few symbols: no
emoji, and only some of the arrows, stars and signs. A character no font has shows as an empty box, or nothing.

To keep Inter and add fonts for what it lacks, copy their .ttf or .otf files into the app's output, in a `Fonts\` folder say,
and name their families:

```csharp
XboxApp.Run<App>(() => new MainView(), builder => AppFonts.AddFallbacks(builder, "MyApp", "Fonts",
    new[] { "Noto Sans Symbols", "Noto Emoji" }));
```

Each character Inter hasn't is then looked for in them, in order. Google's Noto fonts have a family for nearly every script,
under the SIL Open Font License.

To replace Inter, an app sets `<Adk360InterFont>false</Adk360InterFont>`, so Inter isn't packaged and isn't used, even when
an older build left `Avalonia.Fonts.Inter.dll` in the app's folder on the console. It copies its .ttf or .otf
files into its output, in a `Fonts\` folder say, and hands them to Avalonia with `Adk360.Platform.AppFonts` from
`Run`'s configure:

```csharp
XboxApp.Run<App>(() => new MainView(), builder => AppFonts.Use(builder, "MyApp", "Fonts", "Noto Sans",
    new[] { "Noto Sans JP" }, new Dictionary<string, string> { ["Noto Sans JP"] = "NotoSansJP.ttf" }));
```

The first family is every text's default. The fallbacks, in order, are where a character the default lacks is
looked for. An app with one font leaves them out: `AppFonts.Use(builder, "MyApp", "Fonts", "Noto Sans")`. Put the
console language's own CJK font first, as Chinese, Japanese and Korean fonts draw the characters they share
differently. A family in the last argument is read the first time a text needs a character it has, not at the
start; the kit reads only each such file's table of characters, on a thread of its own, so a character that isn't in a
font doesn't have it read. `AppFonts.Preload("Noto Sans JP")`, in the configure function or later, reads one ahead on
that thread, for an app that knows its texts will need it: the first text doesn't wait then. Every other font in the folder is read at the start, and a megabyte of font costs about 0.15 s on the console.
Cut big fonts down to the characters the app shows (Silverdash360's `tools/avalonia_fonts.py` is one way). Keep each
font's license beside it in the package.

Apps run on .NET 10's Mono with its JIT. Compiled ahead of time instead (`dotnet publish -c Release -p:Adk360Aot=true`), they start
faster: [aot.md](aot.md).

## The kit as a download

The kit also comes as a zip, with its samples, tools and sources: download `Xbox360ADK-<version>.zip` from the
[releases](https://github.com/Digiex/Xbox360ADK/releases) and extract it, in a terminal:

=== "Windows"

    ```powershell
    curl.exe -LO https://github.com/Digiex/Xbox360ADK/releases/download/vVERSION/Xbox360ADK-VERSION.zip
    tar -xf Xbox360ADK-VERSION.zip
    cd Xbox360ADK-VERSION
    ```

    `curl.exe` and `tar` come with Windows 10 and 11, in PowerShell and in the command prompt.

=== "Linux and macOS"

    ```sh
    curl -LO https://github.com/Digiex/Xbox360ADK/releases/download/vVERSION/Xbox360ADK-VERSION.zip
    unzip -q Xbox360ADK-VERSION.zip
    cd Xbox360ADK-VERSION
    ```

    Without `unzip` (as on a fresh Ubuntu): `sudo apt install unzip`, or `python3 -m zipfile -e Xbox360ADK-VERSION.zip .`.

The commands below run in that folder, the same on every system: `dotnet` takes `/` in paths on Windows too. A sample
builds and runs as in the steps above, with its project named:

```sh
dotnet build samples/ui/HelloApp/HelloApp.csproj -c Release
dotnet run --project samples/ui/HelloApp/HelloApp.csproj -c Release
```

The package is then `samples/ui/HelloApp/bin/Release/xbox`. The settings go in `config.json` at the kit's root, set
with the kit's tool run from its source (`adk360 configure` works too):

```sh
dotnet run --project msbuild/Adk360.Build -- configure --xenia C:/xenia/xenia_edge.exe --devkit 192.168.1.50
```

On Windows, `.\tools\Configure.ps1 -Xenia ... -Devkit ...` does the same. These steps were run on Linux (Ubuntu
24.04 in WSL) on 2026-12-10, from a release's layout: the package came out byte for byte as on Windows, and HelloApp
ran on a devkit from there.

The kit's PowerShell tools (`tools\*.ps1`) are for Windows, and none of these steps needs them. To run them, allow
local scripts once (`Set-ExecutionPolicy -Scope CurrentUser RemoteSigned`), and extract the zip with `tar` as above
or `Unblock-File` it first: Explorer's "Extract All" passes the download's internet mark on to every file, and
PowerShell won't run marked scripts.

Next to the kit's tools, libraries and samples, a release has:
- `runtime\xenon`, the runtime profile every app is packaged from:
  - `package\`: the host `default.xex` (.NET 10's Mono runtime, Skia, vulkan4xenon and the kit's display, controller
    and GPU code) and CoreLib;
  - `libraries\`: the .NET libraries built for the console;
  - `profile.json`, which names the commit of each source it was built from;
- `runtime\media`: `adkmedia.dll`, for apps that play media ([Media playback](media.md));
- `runtime\licenses`: the license texts of what the runtime is built from, which go with an app you hand out
  ([Third-party software](third-party.md)).

**From a git clone instead:** extract `Xbox360ADK-runtime-<version>.zip`, from the release of the commit you cloned,
into the clone's folder. It holds `runtime/` alone. Without a runtime profile, a build stops and says where to get
one.
