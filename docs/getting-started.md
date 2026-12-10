# Getting started

From nothing to HelloApp on a console.

## What's needed

- **A PC with Windows, Linux or macOS** and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0):
  its installer, `winget install Microsoft.DotNet.SDK.10` on Windows, or the packages or install script for Linux
  that page lists. Every step below is a `dotnet` command; nothing needs PowerShell.
- **An internet connection** for the first build, which fetches Avalonia from NuGet.
- **An Xbox 360 that runs unsigned code** (RGH or JTAG), or a devkit.
- **Optional:** [xenia-edge](https://github.com/has207/xenia-edge), to try apps on the PC.

That's all: a release has the runtime built already. WSL and the runtime's sources are needed only to compile apps
ahead of time or to change the runtime ([Building from source](building-from-source.md)).

## 1. Get the kit

Download `Xbox360ADK-<version>.zip` from the [releases](https://github.com/Digiex/Xbox360ADK/releases) and extract it,
in a terminal:

=== "Windows"

    ```powershell
    curl.exe -LO https://github.com/Digiex/Xbox360ADK/releases/download/v0.2.0/Xbox360ADK-0.2.0.zip
    tar -xf Xbox360ADK-0.2.0.zip
    cd Xbox360ADK-0.2.0
    ```

    `curl.exe` and `tar` come with Windows 10 and 11, in PowerShell and in the command prompt.

=== "Linux and macOS"

    ```sh
    curl -LO https://github.com/Digiex/Xbox360ADK/releases/download/v0.2.0/Xbox360ADK-0.2.0.zip
    unzip -q Xbox360ADK-0.2.0.zip
    cd Xbox360ADK-0.2.0
    ```

    Without `unzip` (as on a fresh Ubuntu): `sudo apt install unzip`, or `python3 -m zipfile -e Xbox360ADK-0.2.0.zip .`.

The commands below run in that folder, the same on every system: `dotnet` takes `/` in paths on Windows too.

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

**As NuGet packages instead:** a project that starts `<Project Sdk="Adk360.Sdk/<version>">` gets the kit, the
runtime and Avalonia from NuGet when it's built, with no download: [The kit as NuGet packages](nuget.md).

**From a git clone instead:** extract `Xbox360ADK-runtime-<version>.zip`, from the release of the commit you cloned,
into the clone's folder. It holds `runtime/` alone. Without a runtime profile, a build stops and says where to get
one.

## 2. Build HelloApp

```sh
dotnet build samples/ui/HelloApp/HelloApp.csproj -c Release
```

The package is `samples/ui/HelloApp/bin/Release/xbox`. It contains:
- the host `default.xex`;
- `app.txt`, which names the app's assembly for the host, followed by `Main`'s arguments;
- `splash.raw`, the app's splash screen (see "The splash screen" below);
- the app's assemblies, Avalonia and the libraries the app uses.

The console's drive holds file names of up to 42 characters. An assembly with a longer name, such as
`System.Runtime.Serialization.Formatters.dll` or an app's own, is renamed to fit (`System.Runtime.Serialization.Formatt~1.dll`),
and `names.txt` tells the host its real name. Other files with longer names can't be renamed for you, so the build
names them in a warning. A warning also names any library the profile doesn't have.

`dotnet publish` makes it too, in the publish folder (`bin\Release\net10.0\publish`, or the folder `-o` names), from
the files publish lays out; copy that folder to the console as it is:

```sh
dotnet publish samples/ui/HelloApp/HelloApp.csproj -c Release -o out/HelloApp
```

The runtime comes from the runtime profile, not from a .NET runtime pack, so publish takes no runtime identifier (`-r`)
and isn't self-contained. `-p:Adk360Aot=true` compiles the published package ahead of time ([aot.md](aot.md)).

## 3. Run it

- **RGH console:** copy the package folder to the console, such as to `Hdd1:\Apps\HelloApp`, and start its
  `default.xex` from your dashboard. The `default.xex` runs as it is. An FTP client works where the console's
  dashboard runs an FTP server.

Running in xenia-edge or on a devkit needs to know where things are first. The kit's tool saves each setting in
`config.json` at the kit's root, and lists what's set and what's still missing:

```sh
dotnet run --project msbuild/Adk360.Build -- configure --xenia C:/xenia/xenia_edge.exe --devkit 192.168.1.50
```

`--xenia` is xenia-edge's executable (on Linux, its build's binary), and `--devkit` a devkit's address. Either can be
left out, and set later the same way. On Windows, `.\tools\Configure.ps1 -Xenia ... -Devkit ...` does the same.

- **xenia-edge:** `dotnet run` builds the package and runs it in xenia-edge, printing the app's log as it's written:

    ```sh
    dotnet run --project samples/ui/HelloApp/HelloApp.csproj -c Release
    ```

    Xenia is an emulator: an app can behave differently there, and its timings aren't the console's.
    `-p:Adk360RunHeadless=true` runs it without xenia's window.
- **Devkit:** the same with `-p:Adk360RunOn=Devkit`:

    ```sh
    dotnet run --project samples/ui/HelloApp/HelloApp.csproj -c Release -p:Adk360RunOn=Devkit
    ```

    It does the following, over XBDM:

    1. sends the package to `HDD:\Apps\HelloApp`, as it is: the `default.xex`, the `.ni.dll` images and title DLLs such
       as `adkmedia.dll` the build writes are unencrypted and unsigned, and a devkit's kernel (RGLoader's) loads them
       with no conversion, as an RGH console does;
    2. starts it;
    3. copies the app's log (`default.log`) and the console's debug output back when the app ends, into
       `devkit-HelloApp` beside the project.

`dotnet run` and the scripts run the kit's tool, `msbuild/Adk360.Build`, which is .NET with no native code:
`dotnet run --project msbuild/Adk360.Build -- configure | run | devkit | aot` (or `adk360 ...` from the
`Adk360.Tool` package, [NuGet packages](nuget.md)). These steps were run on Linux (Ubuntu 24.04 in WSL) on
2026-12-10, from a release's layout: the package came out byte for byte as on Windows, and HelloApp ran on a devkit
from there.

To leave an app, hold BACK and START together for a second, or have the app call `XboxApp.Exit()`. The host then
goes back to the dashboard.

## The splash screen

As in a Silverlight app, put a `SplashScreenImage.png` beside the project. It has to be a PNG (a JPEG is refused: save it as a PNG first). It's shown from the moment
the app starts until its first frame. On a devkit, HelloApp's was up for about 15 seconds while the runtime and
Avalonia started.

- **Size:** up to 1280x720. A larger image is scaled down to fit, and a smaller one is centred on black.
- **Another file:** to use a different image, set `Adk360SplashScreen` in the project to its path.
- **How it's packaged:** the build converts the image to `splash.raw` in the package, so it can be replaced per app
  without rebuilding the host.
- **Without one:** the app gets the kit's own, "Powered by" Digiex and the Xbox 360 Homebrew ADK
  (`msbuild\DefaultSplashScreen.png`). `Adk360SplashScreen` set to `none` leaves the splash out, and the app shows
  the vulkan4xenon logo once its GPU opens.

**Keeping it up until the app is ready.** By default the splash goes as soon as the app draws its first frame. An app
with more to load can hold it, as Silverdash does:

```csharp
SplashScreen.Hold();                 // in Main, before XboxApp.Run
...
SplashScreen.Dismiss();              // once the first screen has what it shows
```

- **Holding until a task ends:** `SplashScreen.Hold(LoadAsync())` dismisses the splash when the task ends.
- **A time limit:** `Hold(maxSeconds: 60)` dismisses it after that long, in case the app never does.
- **While it's held:** `XboxApp.Run` keeps running the app's jobs, its timers and input once a vblank, but draws and
  presents nothing. The console keeps showing the splash itself, so the GPU isn't drawing it.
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

An app is a .NET 10 console project that imports the kit's build:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
  </PropertyGroup>
  <Import Project="<the kit>\msbuild\Adk360.targets" />
</Project>
```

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
it templates only the window, `ContentControl` and `UserControl`, and the start is shorter: adding it takes 0.11 s on the console where SimpleTheme takes 0.49 s, and Silverdash360 reached its first frame 0.2–0.3 s sooner.
Templated controls of Avalonia's (`Button`, `TextBox`, `ScrollViewer` and the rest) draw nothing under it.

The screen is 1280x720 in Avalonia's units. On a 1080p widescreen TV the app draws at 1920x1080, the layout scaled 1.5, so text is as sharp as the console's own; elsewhere it draws at 1280x720 and the console scales it to the TV's mode. `XboxApp.Native1080p = false` before `XboxApp.Run`, or an `env:ADK360_DISPLAY=720p` line in `app.txt`, keeps it at 1280x720. The controller's buttons, sticks and triggers
come as routed events on the focused control (`GamePad.ButtonDownEvent` and the others in `Adk360.Input`). They
bubble up, so take them with `AddHandler`. [controls.md](controls.md) lists the controls.

`samples\ui\HubApp` puts the kit's controls together the way a dashboard does: a `Hub` of three sections (a
`TileGrid` of tiles, a list of `RowTemplate` rows, the `OnScreenKeyboard`), an `AppFrame` with a page for a tile (A
opens it, B comes back), an `OverlayDialog` asking about a row, and a `ButtonLegend` that follows the focus. Given a
number of seconds (`-p:Adk360Arguments=40` on `dotnet build` or `dotnet run`), it runs a short script through all of that, raising the
controller's events itself, and logs PASS or FAIL for each step; on the devkit (2026-12-07) all twelve passed, the footer's legend following the focus through the three sections among them.

The other samples ([Samples](samples.md)) each show one thing: the controller, a long list, text, pictures,
animation, XAM's dialogs, files and the network. Views can be laid out in XAML too: [XAML or code](xaml.md).

### Fonts

By default an app gets Inter (Avalonia.Fonts.Inter, 1.9 MB), which covers Latin, Greek and Cyrillic. An app with
fonts of its own sets `<Adk360InterFont>false</Adk360InterFont>`, so Inter isn't packaged and isn't used, even when
an older build left `Avalonia.Fonts.Inter.dll` in the app's folder on the console. It copies its .ttf or .otf
files into its output, in a `Fonts\` folder say, and hands them to Avalonia with `Adk360.Platform.AppFonts` from
`Run`'s configure:

```csharp
XboxApp.Run<App>(() => new MainView(), builder => AppFonts.Use(builder, "MyApp", "Fonts", "Noto Sans",
    new[] { "Noto Sans JP" }, new Dictionary<string, string> { ["Noto Sans JP"] = "NotoSansJP.ttf" }));
```

The first family is every text's default. The fallbacks, in order, are where a character the default lacks is
looked for. Put the console language's own CJK font first, as Chinese, Japanese and Korean fonts draw the
characters they share differently. A family in the last argument is read the first time a text needs it, not at the
start. Every other font in the folder is read at the start, and a megabyte of font costs about 0.15 s on the console.
Cut big fonts down to the characters the app shows (Silverdash360's `tools/avalonia_fonts.py` is one way). Keep each
font's license beside it in the package.

Apps run on .NET 10's Mono with its JIT. Compiled ahead of time instead (`dotnet publish -c Release -p:Adk360Aot=true`), they start
faster: [aot.md](aot.md).
