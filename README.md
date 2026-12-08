# Xbox 360 Homebrew App Development Kit

Builds C# apps for the Xbox 360 on .NET 10: Avalonia UI drawn by Skia on the console's GPU, driven by the controller,
with UI libraries for the console's look and feel (tile grids, a hub of sections, pages with B for back). The output is
a folder with a `default.xex` that an RGH console or a devkit starts.

Where [Silverlight360](https://github.com/Digiex/Silverlight360) builds apps for the console's own Silverlight
platform, this kit brings its own runtime: .NET 10's Mono, built for the console through
[xsdk](https://github.com/xenosworks/xsdk), with a JIT and AOT. Apps use today's C# and .NET libraries. On a devkit
the runtime is ahead of the Silverlight platform's (with XboxNGen's native images) in all six of XboxNGen's benchmark
loops, five of them 2 to 7 times (dotnet-runtime-xenon's `src/mono/xsdk/CONSOLE.md`).

Status: early. The runtime runs .NET 10 apps on the console (JIT and AOT, devkit and RGH console). The UI libraries
are ports of [Silverdash360](https://github.com/Digiex/Silverdash360)'s controls, run on a devkit with stand-in
content. [docs/controls.md](docs/controls.md) says what's ported, what's run on a console, and what's planned.

## What's in it

| Folder | |
|---|---|
| `library/Adk360.Platform` | Avalonia on the console: the platform (one full-screen window), Skia on the GPU, the controller's input as routed events, and `XboxApp.Run`, an app's main loop |
| `library/Adk360.Controls` | UI controls: `TileGrid`, `Hub`, `AppFrame` and `AppPage`, focus and motion helpers |
| `native` | the native platform linked into the host XEX: the GPU's device and swapchain over vulkan4xenon for whatever renders (Skia here), frames drawn on the CPU, the controller, and moving threads between hardware threads |
| `msbuild/Adk360.targets` | the build every app project imports: Avalonia, the libraries, and the app's package |
| `samples` | sample apps, each about one thing ([docs/samples.md](docs/samples.md)): `ui/HelloApp`, the smallest (a row of tiles); `ui/HubApp`, a dashboard-shaped app (a hub of sections, pages with B for back, a dialog, the on-screen keyboard, the legend following the focus); `input/InputApp`, the controller; `ui/ListApp`, a long list; `ui/TextApp`, text and marquees; `ui/ImagesApp`, pictures; `ui/AnimationApp`, transitions, animations and per-frame motion; `system/GuideApp`, XAM's dialogs; `storage/StorageApp`, files; `network/NetworkApp`, HTTP; and in XAML, `xaml/HelloXaml` and `xaml/BindingXaml` ([docs/xaml.md](docs/xaml.md)) |
| `tests` | `AvaloniaBench`, how fast Avalonia animates on the console ([docs/bench.md](docs/bench.md)), and `LongNames` |
| `tools` | making the runtime profile, building, and running in xenia-edge or on a devkit |
| `docs` | guides |

## Getting started

[docs/getting-started.md](docs/getting-started.md) has each step. In short, on Windows with the .NET 10 SDK:

```powershell
.\tools\Configure.ps1 -Runtime <dotnet-runtime-xenon checkout> -WslDistro Ubuntu-24.04
.\tools\New-RuntimeProfile.ps1
.\tools\Build-XboxApp.ps1 -Project samples\ui\HelloApp\HelloApp.csproj
```

Then copy `samples\ui\HelloApp\bin\Release\xbox` to the console and start its `default.xex`, or run
`.\tools\Run-OnDevkit.ps1` for a devkit. Add `-Aot` to compile the app ahead of time ([docs/aot.md](docs/aot.md)).

An app is an ordinary .NET 10 project that imports `msbuild\Adk360.targets`, with a `Main` like:

```csharp
public static int Main(string[] args) => XboxApp.Run<App>(() => new MainView());
```

## Requirements

- An Xbox 360 that runs unsigned code (RGH or JTAG), or a devkit.
- Windows, the .NET 10 SDK, and WSL with xsdk to make the runtime profile (until prebuilt profiles are released):
  the `adk` branch of [jessenic/xsdk](https://github.com/jessenic/xsdk/tree/adk), xenosworks/xsdk with its open pull
  requests merged, and the `adk` branch of [jessenic/vulkan4xenon](https://github.com/jessenic/vulkan4xenon/tree/adk),
  the same for vulkan4xenon.
- [dotnet-runtime-xenon](https://github.com/Digiex/dotnet-runtime-xenon), built as its `src/mono/xsdk/BUILDING.md` says,
  and [skia-xenon](https://github.com/Digiex/skia-xenon), built for the GPU as its `xsdk/README.md` says.

## License

See [LICENSE.md](LICENSE.md). The runtime, Avalonia, Skia, xsdk and vulkan4xenon have their own licenses
([THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)).

Not affiliated with or endorsed by Microsoft. Xbox and Xbox 360 are trademarks of Microsoft Corporation.
