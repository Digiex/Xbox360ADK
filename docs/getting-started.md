# Getting started

From nothing to HelloApp on a console.

## What's needed

- Windows with the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and PowerShell 7.
- An Xbox 360 that runs unsigned code (RGH or JTAG), or a devkit.
- Until prebuilt runtime profiles are released, the runtime built from source:
  - WSL (Ubuntu 24.04) with xsdk and its GCC built (its README), from the `adk` branch of
    [jessenic/xsdk](https://github.com/jessenic/xsdk/tree/adk):
    `git clone -b adk https://github.com/jessenic/xsdk.git ~/xsdk`. That branch is
    [xenosworks/xsdk](https://github.com/xenosworks/xsdk)'s `main` with its open pull requests merged, which the ADK
    needs until they land there: xost's fixes for Skia's shaders (#8), title DLLs (#4), the app's own splash image
    and XAM's notifications over it (#9, #14), the system slice line (#11), sockets on a devkit (#12), socket and
    descriptor lifetimes (#5, #15), thread-specific data destructors (#10), libm in registers (#7) and 1080p (#16).
  - vulkan4xenon, from the `adk` branch of [jessenic/vulkan4xenon](https://github.com/jessenic/vulkan4xenon/tree/adk):
    `git clone -b adk https://github.com/jessenic/vulkan4xenon.git ~/build/vulkan4xenon`. That branch is
    [xenosworks/vulkan4xenon](https://github.com/xenosworks/vulkan4xenon)'s `main` with its open pull requests
    merged: the GPU released between submits, so XAM's notifications show over the splash (#3, with xsdk's #14), and
    1920x1080 on a 1080p output (#4, with xsdk's #16).
  - [dotnet-runtime-xenon](https://github.com/Digiex/dotnet-runtime-xenon) built as its
    `src/mono/xsdk/BUILDING.md` says: the runtime (`build.sh`), the managed libraries, and vulkan4xenon.
  - [skia-xenon](https://github.com/Digiex/skia-xenon), Skia for the GPU, built as its `xsdk/README.md` says
    (`SKIA_GPU=vulkan xsdk/build_skia.sh ~/build/skia-xsdk-vk`).
- To try apps on the PC: [xenia-edge](https://github.com/has207/xenia-edge).
- For a devkit: Python 3.8 or later, and xextool (not included).

## 1. Configure

Tell the tools where things are. Each setting is kept in `config.json` at the kit's root:

```powershell
.\tools\Configure.ps1 -Runtime C:\src\dotnet-runtime-xenon -Xsdk ~/xsdk -WslDistro Ubuntu-24.04
.\tools\Configure.ps1 -Xenia C:\xenia\xenia_edge.exe
.\tools\Configure.ps1 -Devkit 192.168.1.50 -Xextool C:\tools\xextool.exe
```

It lists every setting and what's still missing.

## 2. Make the runtime profile

```powershell
.\tools\New-RuntimeProfile.ps1
```

This makes `runtime\xenon`:
- `package\`: the host `default.xex` (the runtime, Skia, vulkan4xenon and the console's display, controller and GPU
  code, linked in WSL) and CoreLib;
- `libraries\`: the .NET libraries built for the console.

Every app is packaged from it. `profile.json` records which runtime and xsdk commits it came from. The network
libraries the runtime's own build leaves out (`System.Net.Requests` for `HttpWebRequest`, `WebClient`, `WebSockets`,
`Ping`, `Mail`, `HttpListener`, and what they need) are always in it: the script builds them the first time, a few
minutes. To add more of the
.NET libraries, build them for the console first, for example
`.\tools\New-RuntimeProfile.ps1 -Libraries System.Text.Json`.

## 3. Build HelloApp

```powershell
.\tools\Build-XboxApp.ps1 -Project samples\ui\HelloApp\HelloApp.csproj
```

The package is `samples\ui\HelloApp\bin\Release\xbox`. It contains:
- the host `default.xex`;
- `app.txt`, which names the app's assembly for the host, followed by `Main`'s arguments;
- `splash.raw`, the app's splash screen (see "The splash screen" below);
- the app's assemblies, Avalonia and the libraries the app uses.

The console's drive holds file names of up to 42 characters. An assembly with a longer name, such as
`System.Runtime.Serialization.Formatters.dll` or an app's own, is renamed to fit (`System.Runtime.Serialization.Formatt~1.dll`),
and `names.txt` tells the host its real name. Other files with longer names can't be renamed for you, so the build
names them in a warning. A warning also names any library the profile doesn't have.

## 4. Run it

- **RGH console:** copy the package folder to the console, such as to `Hdd1:\Apps\HelloApp`, and start its
  `default.xex` from your dashboard. The `default.xex` runs as it is.
- **Devkit:** `.\tools\Run-OnDevkit.ps1 -Package samples\ui\HelloApp\bin\Release\xbox -Name HelloApp`. It does the
  following:
  1. converts the XEX, and any title DLL such as `adkmedia.dll`, for the devkit's kernel;
  2. sends the package to `HDD:\Apps\HelloApp`;
  3. starts it;
  4. copies the app's log (`default.log`) and the console's debug output back when the app ends.
- **xenia-edge:** `.\tools\Test-XboxApp.ps1 -Package samples\ui\HelloApp\bin\Release\xbox`. Xenia is an emulator: an
  app can behave differently there, and its timings aren't the console's.

To leave an app, hold BACK and START together for a second, or have the app call `XboxApp.Exit()`. The host then
goes back to the dashboard.

## The splash screen

As in a Silverlight app, put a `SplashScreenImage.png` (or `.jpg`) beside the project. It's shown from the moment
the app starts until its first frame. On a devkit, HelloApp's was up for about 15 seconds while the runtime and
Avalonia started.

- **Size:** up to 1280x720. A larger image is scaled down to fit, and a smaller one is centred on black.
- **Another file:** to use a different image, set `Adk360SplashScreen` in the project to its path.
- **How it's packaged:** the build converts the image to `splash.raw` in the package, so it can be replaced per app
  without rebuilding the host.
- **Without one:** the app shows the vulkan4xenon logo once its GPU opens.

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
number of seconds (`Build-XboxApp.ps1 -Arguments 40`), it runs a short script through all of that, raising the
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

Apps run on .NET 10's Mono with its JIT. Compiled ahead of time instead (`Build-XboxApp.ps1 -Aot`), they start
faster: [aot.md](aot.md).
