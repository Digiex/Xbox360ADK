# Xbox 360 Homebrew App Development Kit

**Website and docs: <https://digiex.github.io/Xbox360ADK/>**

Builds C# apps for the Xbox 360 on .NET 10: Avalonia UI drawn by Skia on the console's GPU, driven by the controller,
with UI libraries for the console's look and feel (tile grids, a hub of sections, pages with B for back). The output is
a folder with a `default.xex` that an RGH console or a devkit starts.

Where [Silverlight360](https://github.com/Digiex/Silverlight360) builds apps for the console's own Silverlight
platform, this kit brings its own runtime: .NET 10's Mono, built for the console through
[xsdk](https://github.com/xenosworks/xsdk), with a JIT and AOT. Apps use today's C# and .NET libraries. On a devkit
the runtime is ahead of the Silverlight platform's (with XboxNGen's native images) in all six of XboxNGen's benchmark
loops, five of them 2 to 7 times (dotnet-runtime-xenon's `src/mono/xsdk/CONSOLE.md`).

The runtime runs .NET 10 apps on the console (JIT and AOT, devkit and RGH console). The UI libraries
are ports of [Silverdash360](https://github.com/Digiex/Silverdash360)'s controls, run on a devkit with stand-in
content. [docs/controls.md](docs/controls.md) says what's ported, what's run on a console, and what's planned.

## What's in it

| Folder | |
|---|---|
| `library/Adk360.Platform` | Avalonia on the console: the platform (one full-screen window), Skia on the GPU, the controller's input as routed events, and `XboxApp.Run`, an app's main loop |
| `library/Adk360.Controls` | UI controls: `TileGrid`, `Hub`, `AppFrame` and `AppPage`, focus and motion helpers |
| `native` | the native platform linked into the host XEX: the GPU's device and swapchain over vulkan4xenon for whatever renders (Skia here), frames drawn on the CPU, the controller, and moving threads between hardware threads |
| `msbuild/Adk360.targets` | the build every app runs (the `Adk360.Sdk` package brings it): Avalonia, the libraries, and the app's package |
| `samples` | sample apps, each about one thing ([docs/samples.md](docs/samples.md)): `ui/HelloApp`, the smallest (a row of tiles); `ui/HubApp`, a dashboard-shaped app (a hub of sections, pages with B for back, a dialog, the on-screen keyboard, the legend following the focus); `input/InputApp`, the controller; `ui/ListApp`, a long list; `ui/TextApp`, text and marquees; `ui/FormApp`, Avalonia's own controls worked with a controller; `ui/ImagesApp`, pictures; `ui/AnimationApp`, transitions, animations and per-frame motion; `system/GuideApp`, XAM's dialogs, the console's language and clock; `storage/StorageApp`, files; `network/NetworkApp`, HTTPS and HTTP; in XAML, `xaml/HelloXaml`, `xaml/BindingXaml` and `xaml/WeatherApp`, a weather forecast from the web ([docs/xaml.md](docs/xaml.md)); and `game/StarfallApp`, a small game |
| `tests` | `AvaloniaBench`, how fast Avalonia animates on the console ([docs/bench.md](docs/bench.md)), and `LongNames` |
| `tools` | making the runtime profile, building, and running in xenia-edge or on a devkit |
| `docs` | guides |

## Getting started

[docs/getting-started.md](docs/getting-started.md) has each step. In short, on Windows, Linux or macOS with the
.NET 10 SDK, the kit comes from NuGet with the runtime built already:

```sh
dotnet new install Adk360.Templates
dotnet new xbox360app -o HelloApp
cd HelloApp
dotnet build -c Release
```

Then copy `bin/Release/xbox` to the console and start its `default.xex`, or run it with `dotnet run -c Release` (in
xenia-edge, once `adk360 configure` from `dotnet tool install -g Adk360.Tool` knows where it is;
`-p:Adk360RunOn=Devkit` for a devkit). The packages are listed in [docs/nuget.md](docs/nuget.md).
`adk360-preview`, from `dotnet tool install -g Adk360.Preview`, draws the app's views on the PC to PNG files and a text
outline of the layout, for developers and agents to check a layout without the console
([docs/preview.md](docs/preview.md)).

The kit also comes as a [release](https://github.com/Digiex/Xbox360ADK/releases)'s zip, with the samples, the tools
and the runtime built; a clone of the repository takes its runtime from a release's `Xbox360ADK-runtime-<version>.zip`
([docs/getting-started.md](docs/getting-started.md#the-kit-as-a-download)). Changing the runtime needs it built from
source ([docs/building-from-source.md](docs/building-from-source.md)).

An app is an ordinary .NET 10 project on the kit's SDK (`<Project Sdk="Adk360.Sdk/<version>">`, which `dotnet new xbox360app` writes), with a `Main` like:

```csharp
public static int Main(string[] args) => XboxApp.Run<App>(() => new MainView());
```

## Requirements

- **Windows, Linux or macOS with the .NET 10 SDK**: a release, or the NuGet packages ([docs/nuget.md](docs/nuget.md)),
  has the runtime built: no WSL, no toolchain. The kit's PowerShell tools (`tools\*.ps1`) are for Windows; getting
  started needs none of them.
- **An Xbox 360 that runs unsigned code** (RGH or JTAG), or a devkit, to run apps on. xenia-edge runs them on the PC
  too.
- **Compiling ahead of time:** a Release build does. The app's code is compiled in xenia-edge, which the build downloads if none is set, on a devkit, or on the console at the app's first start
  ([docs/aot.md](docs/aot.md)). No WSL, unless the images are linked into `default.xex` (`Adk360AotDll=false`).
- **Changing the runtime:** WSL, with xsdk, vulkan4xenon, Skia and the runtime built from source
  ([docs/building-from-source.md](docs/building-from-source.md)).

## License

The kit is licensed under the PolyForm Noncommercial License 1.0.0. **Apps made with it can have any license**, and be
commercial: its App Permission covers the kit's parts in them. An app includes a visible reference to
https://github.com/Digiex/Xbox360ADK or https://digiex.github.io/Xbox360ADK/. See [LICENSE.md](LICENSE.md). The runtime, Avalonia, Skia, xsdk and vulkan4xenon have their own licenses
([THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)).

Not affiliated with or endorsed by Microsoft. Xbox and Xbox 360 are trademarks of Microsoft Corporation.
