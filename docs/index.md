<div class="adk-intro"><div class="adk-intro-body">
<h1>C# apps for the <strong>Xbox 360</strong>, on .NET 10.</h1>
<p>The Xbox 360 Homebrew App Development Kit builds apps on .NET 10's Mono, with Avalonia UI drawn by Skia on the
console's GPU and driven by the controller. Its UI libraries give an app the console's look and feel: tile grids, a hub
of sections, pages with B for back. What comes out is a folder with a <code>default.xex</code> that an RGH console or a
devkit starts.</p>
<div class="adk-actions">
<a class="adk-button primary" href="getting-started/">Get started</a>
<a class="adk-button" href="controls/">The controls</a>
<a class="adk-button" href="https://github.com/Digiex/Xbox360ADK">Source on GitHub</a>
</div>
</div></div>

<div class="adk-status">
<strong>Early</strong>
<p>The runtime runs .NET 10 apps on the console (JIT and AOT, devkit and RGH console). The UI libraries are ports of
Silverdash360's controls, run on a devkit with stand-in content. <a href="controls/">Controls</a> says what's ported,
what's run on a console, and what's planned.</p>
</div>

<div class="adk-tiles">
<a class="adk-tile" href="getting-started/">
<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.6" aria-hidden="true"><path d="M5 12h13m-5-5 5 5-5 5"/><path d="M4 4v16"/></svg>
<span class="label">Getting started<span class="sub">From nothing to HelloApp on a console</span></span>
</a>
<a class="adk-tile" href="controls/">
<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.6" aria-hidden="true"><rect x="3" y="3" width="7.5" height="7.5"/><rect x="13.5" y="3" width="7.5" height="7.5"/><rect x="3" y="13.5" width="7.5" height="7.5"/><rect x="13.5" y="13.5" width="7.5" height="7.5"/></svg>
<span class="label">Controls<span class="sub">TileGrid, Hub, AppFrame and the rest</span></span>
</a>
<a class="adk-tile grey" href="samples/">
<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.6" aria-hidden="true"><rect x="2.5" y="5" width="19" height="14"/><path d="M2.5 9h19M6 7h.01M8.5 7h.01"/></svg>
<span class="label">Samples<span class="sub">Twelve small apps, two in XAML</span></span>
</a>
<a class="adk-tile grey" href="aot/">
<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.6" aria-hidden="true"><path d="M13 2 4 14h7l-1 8 9-12h-7l1-8Z"/></svg>
<span class="label">Ahead of time<span class="sub">Faster starts with AOT</span></span>
</a>
<a class="adk-tile grey" href="console-runs/">
<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.6" aria-hidden="true"><path d="M3 20h18M6 16v-5m4 5V7m4 9v-7m4 7V4"/></svg>
<span class="label">Performance<span class="sub">What the console showed</span></span>
</a>
<a class="adk-tile grey" href="license/">
<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.6" aria-hidden="true"><path d="M6 2.5h9l4 4v15H6z"/><path d="M15 2.5v4h4M9 11h7m-7 3.5h7m-7 3.5h4"/></svg>
<span class="label">Licences<span class="sub">The kit's, and what an app ships</span></span>
</a>
</div>

## What it is

Where [Silverlight360](https://github.com/Digiex/Silverlight360) builds apps for the console's own Silverlight
platform, this kit brings its own runtime: .NET 10's Mono, built for the console through
[xsdk](https://github.com/xenosworks/xsdk), with a JIT and AOT. Apps use today's C# and .NET libraries.

- **Faster than Silverlight.** On a devkit the runtime is ahead of the Silverlight platform's (with XboxNGen's native
  images) in all six of XboxNGen's benchmark loops, five of them 2 to 7 times (dotnet-runtime-xenon's
  `src/mono/xsdk/CONSOLE.md`).
- **Avalonia on the console.** One full-screen window, drawn by Skia on the GPU, with the controller's buttons, sticks
  and triggers coming as routed events on the focused control.
- **The console's look.** [Controls](controls.md) ported from [Silverdash360](https://github.com/Digiex/Silverdash360),
  written to look and move like the dashboard.
- **Ahead of time, if you like.** Add `-Aot` to the build and the app starts faster ([Ahead of time](aot.md)).

## An app

An app is an ordinary .NET 10 project that imports `msbuild\Adk360.targets`, with a `Main` like:

```csharp
public static int Main(string[] args) => XboxApp.Run<App>(() => new MainView());
```

On Windows with the .NET 10 SDK, the steps to HelloApp are:

```powershell
.\tools\Configure.ps1 -Runtime <dotnet-runtime-xenon checkout> -WslDistro Ubuntu-24.04
.\tools\New-RuntimeProfile.ps1
.\tools\Build-XboxApp.ps1 -Project samples\ui\HelloApp\HelloApp.csproj
```

Then copy `samples\ui\HelloApp\bin\Release\xbox` to the console and start its `default.xex`, or run
`.\tools\Run-OnDevkit.ps1` for a devkit. [Getting started](getting-started.md) has each step.

## What's in it

| Folder | |
|---|---|
| [`library/Adk360.Platform`](../library/Adk360.Platform) | Avalonia on the console: the platform (one full-screen window), Skia on the GPU, the controller's input as routed events, and `XboxApp.Run`, an app's main loop |
| [`library/Adk360.Controls`](../library/Adk360.Controls) | UI controls: `TileGrid`, `Hub`, `AppFrame` and `AppPage`, focus and motion helpers |
| [`native`](../native) | the native platform linked into the host XEX: the GPU's device and swapchain over vulkan4xenon, frames drawn on the CPU, the controller, and moving threads between hardware threads |
| [`msbuild/Adk360.targets`](../msbuild/Adk360.targets) | the build every app project imports: Avalonia, the libraries, and the app's package |
| [`samples`](../samples) | sample apps, each about one thing, two of them in XAML ([Samples](samples.md), [XAML or code](xaml.md)) |
| [`tests`](../tests) | AvaloniaBench ([AvaloniaBench](bench.md)), ControlsCheck and LongNames |
| [`tools`](../tools) | making the runtime profile, building, and running in xenia-edge or on a devkit |

## Requirements

- An Xbox 360 that runs unsigned code (RGH or JTAG), or a devkit.
- Windows, the .NET 10 SDK, and WSL with xsdk to make the runtime profile (until prebuilt profiles are released):
  the `adk` branch of [jessenic/xsdk](https://github.com/jessenic/xsdk/tree/adk), xenosworks/xsdk with its open pull
  requests merged, and the `adk` branch of [jessenic/vulkan4xenon](https://github.com/jessenic/vulkan4xenon/tree/adk),
  the same for vulkan4xenon.
- [dotnet-runtime-xenon](https://github.com/Digiex/dotnet-runtime-xenon), built as its `src/mono/xsdk/BUILDING.md` says,
  and [skia-xenon](https://github.com/Digiex/skia-xenon), built for the GPU as its `xsdk/README.md` says.

## Licence

The kit is licensed under the PolyForm Noncommercial License 1.0.0 with an additional condition: a project made with
it includes a visible reference to <https://github.com/Digiex/Xbox360ADK> ([Licence](license.md)). The runtime,
Avalonia, Skia, xsdk and vulkan4xenon have their own licences ([Third-party software](third-party.md)).

Not affiliated with or endorsed by Microsoft. Xbox and Xbox 360 are trademarks of Microsoft Corporation.
