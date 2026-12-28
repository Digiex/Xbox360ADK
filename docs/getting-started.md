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
- **Optional:** [xenia-edge](https://github.com/has207/xenia-edge), to try apps on the PC. (A Release build downloads one of its own to compile the app on, 18 to 33 MB, once.)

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
- `splash.raw`, the app's splash screen ([The splash screen](splash-screen.md));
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
identifier (`-r`) and isn't self-contained.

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
it makes only the templates an app uses, and the start is shorter: adding it takes 0.11 s on the console where SimpleTheme takes 0.49 s, and Silverdash360 reached its first frame 0.2–0.3 s sooner.
It has the kit's look for the Avalonia controls an app on a console uses most, and lets a controller work them
([Avalonia's own controls](controls.md#avalonias-own-controls)); the rest take `SimpleTheme`'s template, which it makes
only when one of them is first shown. In 1.3.1 and before, `Button`, `TextBox`, `ListBox` and the rest draw nothing
under it. Its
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

Apps run on .NET 10's Mono. A Release build is compiled ahead of time, so the app starts faster; a Debug build
has the console compile the app's own code as it runs, and one with `-p:Adk360Aot=false` all of it. An AOT profile recorded from your app makes
its package smaller and its start faster still: [Ahead of time](aot.md). (In 1.3.1 and before, AOT is
`dotnet publish -c Release -p:Adk360Aot=true`.)

## What else an app can do

What the kit adds to a plain Avalonia app, each on a page of its own:

| To | See |
|---|---|
| <a id="the-splash-screen"></a>change the picture shown while the app starts | [The splash screen](splash-screen.md) |
| <a id="the-title-id"></a>give the app a title ID, a name and an icon, or change any other setting of the project | [Project settings](project-settings.md) |
| build screens from tiles, lists, pages, hubs and dialogs | [Controls](controls.md) |
| take the controller, a remote, a keyboard or a mouse | [Input](input.md) |
| <a id="the-consoles-language"></a><a id="starting-the-app-again"></a>read the console's language, show its message box, keyboard and popups, keep the screen from dimming, start again | [The console's own features](console.md) |
| <a id="https"></a><a id="the-consoles-clock"></a>fetch from the web, with HTTPS and a clock that's right | [Networking](networking.md) |
| read and write files, on the hard drive or a USB stick | [Files and drives](files.md) |
| play video, music and sounds | [Media playback](media.md) |
| <a id="fonts"></a>use another font, or add one for characters Inter lacks | [Fonts](fonts.md) |
| <a id="unhandled-exceptions"></a><a id="when-the-app-ends-by-itself"></a>handle errors, find the log, and see why an app doesn't start | [Errors and logs](errors.md) |
| start faster and take less room, with an AOT profile | [Ahead of time](aot.md) |
| lay views out in XAML | [XAML or code](xaml.md) |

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
