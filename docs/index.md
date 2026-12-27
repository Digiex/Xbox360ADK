---
template: home.html
title: C# apps for the Xbox 360
hide:
  - navigation
  - toc
---

<div class="adk-status" markdown>
<strong>Early</strong>
The runtime runs .NET 10 apps on the console (JIT and AOT, devkit and RGH console). The UI libraries are ports of
Silverdash360's controls, run on a devkit with stand-in content. [Controls](controls.md) says what's ported, what's run
on a console, and what's planned.
</div>

## Get started in three steps

On Windows, Linux or macOS, with the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). The kit comes
from NuGet with the runtime built already: no download, no WSL, no toolchain.

<div class="adk-steps" markdown>
<div class="adk-step" markdown>
<span class="adk-step__n">1</span>

### Make an app

```sh
dotnet new install Adk360.Templates
dotnet new xbox360app -o HelloApp
cd HelloApp
```
</div>
<div class="adk-step" markdown>
<span class="adk-step__n">2</span>

### Build it

```sh
dotnet build -c Release
```

The package is `bin/Release/xbox`: a `default.xex`, the app and the libraries it uses.
</div>
<div class="adk-step" markdown>
<span class="adk-step__n">3</span>

### Run it

Copy the folder to an RGH console and start its `default.xex`, or run it in xenia-edge:

```sh
dotnet run -c Release
```

Add `-p:Adk360RunOn=Devkit` to send it to a devkit instead.
</div>
</div>

[Getting started](getting-started.md) has each step, with the settings for xenia-edge and a devkit (`adk360
configure`). The kit also comes as a [download](getting-started.md#the-kit-as-a-download), with its samples and
tools.

## A first app

An app is an ordinary .NET 10 project: Avalonia's controls and the kit's, laid out in XAML or in code, with
`XboxApp.Run` as its main loop. The controller moves the focus and raises routed events. This is HelloApp, from the
samples, as it is in the kit:

<div class="adk-first" markdown>
<div class="adk-first__code" markdown>

=== "XAML"

    ```xml title="samples/xaml/HelloXaml/MainView.axaml"
    --8<-- "samples/xaml/HelloXaml/MainView.axaml"
    ```

=== "C#"

    ```csharp title="samples/ui/HelloApp/MainView.Layout.cs"
    --8<-- "samples/ui/HelloApp/MainView.Layout.cs"
    ```

=== "Main"

    ```csharp title="samples/ui/HelloApp/App.cs"
    --8<-- "samples/ui/HelloApp/App.cs"
    ```

=== "Project"

    ```xml title="samples/ui/HelloApp/HelloApp.csproj"
    --8<-- "samples/ui/HelloApp/HelloApp.csproj"
    ```

</div>
<figure class="adk-first__shot" markdown>
![HelloApp: a heading, a row of coloured tiles and a status line](images/hello.png){ width="960" height="540" loading="lazy" }
<figcaption>What it draws (in xenia-edge)</figcaption>
</figure>
</div>

## Samples

Fifteen sample apps: a whole weather app and a game, and small ones each about one thing. Build one as HelloApp above. The screenshots are the samples in
xenia-edge, and some as [adk360-preview](preview.md) draws them (`tools\Take-Screenshots.ps1` takes
them again). [Samples](samples.md) says what each shows and checks.

<div class="adk-gallery adk-gallery--featured">
<a class="adk-shot" href="samples/#weatherapp"><img src="images/weather.png" alt="WeatherApp: Tokyo's weather now, the next 24 hours and the week" width="960" height="540" loading="lazy"><span class="adk-shot__name">WeatherApp</span><span class="adk-shot__desc">A whole app in XAML: a forecast from the web, bound lists, vector icons</span></a>
<a class="adk-shot" href="samples/#starfallapp"><img src="images/starfall.png" alt="StarfallApp: stars falling to be caught, the score at x2" width="960" height="540" loading="lazy"><span class="adk-shot__name">StarfallApp</span><span class="adk-shot__desc">A game: shapes moved once a frame, the stick, sounds made in code, a HUD in XAML</span></a>
</div>

<div class="adk-gallery">
<a class="adk-shot" href="samples/#hubapp"><img src="images/hub.png" alt="HubApp: a hub of sections with tiles" width="960" height="540" loading="lazy"><span class="adk-shot__name">HubApp</span><span class="adk-shot__desc">A dashboard: a hub of sections, pages, a dialog, the keyboard</span></a>
<a class="adk-shot" href="samples/#listapp"><img src="images/list.png" alt="ListApp: a thousand rows in a TileGrid" width="960" height="540" loading="lazy"><span class="adk-shot__name">ListApp</span><span class="adk-shot__desc">A thousand rows in a TileGrid, scrolled</span></a>
<a class="adk-shot" href="samples/#videoapp"><img src="images/video.png" alt="VideoApp: a clip playing in a VideoView" width="960" height="540" loading="lazy"><span class="adk-shot__name">VideoApp</span><span class="adk-shot__desc">A video with its sound: MediaPlayer and VideoView</span></a>
<a class="adk-shot" href="samples/#textapp"><img src="images/text.png" alt="TextApp: text in sizes and weights" width="960" height="540" loading="lazy"><span class="adk-shot__name">TextApp</span><span class="adk-shot__desc">Sizes and weights, wrapping, text cut short, Marquee</span></a>
<a class="adk-shot" href="samples/#imagesapp"><img src="images/images.png" alt="ImagesApp: a picture, gradients and placeholders" width="960" height="540" loading="lazy"><span class="adk-shot__name">ImagesApp</span><span class="adk-shot__desc">A PNG decoded on a thread, gradients, placeholders</span></a>
<a class="adk-shot" href="samples/#inputapp"><img src="images/input.png" alt="InputApp: the controller's buttons, sticks and triggers" width="960" height="540" loading="lazy"><span class="adk-shot__name">InputApp</span><span class="adk-shot__desc">The controller's buttons, sticks and triggers as routed events</span></a>
</div>

## What's in the kit

<div class="adk-features">
<a class="adk-feature" href="aot/">
<span class="adk-feature__title">.NET 10, JIT or ahead of time</span>
<span class="adk-feature__text">.NET 10's Mono built for the console, with today's C# and .NET libraries. Compile ahead of time for faster starts.</span>
</a>
<a class="adk-feature" href="controls/">
<span class="adk-feature__title">The console's look</span>
<span class="adk-feature__text">TileGrid, Hub, AppFrame and the rest, ported from Silverdash360 to look and move like the dashboard.</span>
</a>
<a class="adk-feature" href="xaml/">
<span class="adk-feature__title">Avalonia, XAML or code</span>
<span class="adk-feature__text">One full-screen window drawn by Skia on the GPU. Views in XAML with compiled bindings, or in C#.</span>
</a>
<a class="adk-feature" href="media/">
<span class="adk-feature__title">Video and sound</span>
<span class="adk-feature__text">MediaPlayer and VideoView over FFmpeg, in a DLL of its own that only apps that play media carry.</span>
</a>
<a class="adk-feature" href="native-libraries/">
<span class="adk-feature__title">Native libraries</span>
<span class="adk-feature__text">Call C code in a DLL beside the app. The build moves a DLL when its address range is taken.</span>
</a>
<a class="adk-feature" href="nuget/">
<span class="adk-feature__title">NuGet packages and a tool</span>
<span class="adk-feature__text">The SDK, runtime, templates and the adk360 tool, to run in xenia-edge or send to a devkit.</span>
</a>
<a class="adk-feature" href="input/">
<span class="adk-feature__title">Every way to press a button</span>
<span class="adk-feature__text">Four controllers, media remotes, USB keyboards, chatpads and a USB mouse, as events on the focused control.</span>
</a>
<a class="adk-feature" href="networking/">
<span class="adk-feature__title">The web, with HTTPS</span>
<span class="adk-feature__text">HttpClient with certificate authorities in the package, and a console clock that's set when it's wrong.</span>
</a>
<a class="adk-feature" href="console/">
<span class="adk-feature__title">The console's own features</span>
<span class="adk-feature__text">Its language and region, message boxes, keyboard and popups, and no dimming during a film.</span>
</a>
<a class="adk-feature" href="files/">
<span class="adk-feature__title">Files and drives</span>
<span class="adk-feature__text">System.IO on the hard drive, USB sticks and memory units.</span>
</a>
<a class="adk-feature" href="splash-screen/">
<span class="adk-feature__title">Your own splash screen</span>
<span class="adk-feature__text">A PNG beside the project, held until the app is ready. A name, an icon and a title ID too.</span>
</a>
<a class="adk-feature" href="errors/">
<span class="adk-feature__title">Errors that explain themselves</span>
<span class="adk-feature__text">A crash tells the user why in a message box, and the log has the rest.</span>
</a>
</div>

## How it differs from Silverlight360

Where [Silverlight360](https://github.com/Digiex/Silverlight360) builds apps for the console's own Silverlight
platform, this kit brings its own runtime: .NET 10's Mono, built for the console through
[xsdk](https://github.com/xenosworks/xsdk), with a JIT and AOT. On a devkit the runtime is ahead of the Silverlight
platform's (with XboxNGen's native images) in all six of XboxNGen's benchmark loops, five of them 2 to 7 times
(dotnet-runtime-xenon's [`src/mono/xsdk/CONSOLE.md`](https://github.com/Digiex/dotnet-runtime-xenon/blob/xenon/src/mono/xsdk/CONSOLE.md)).

## What's in it

| Folder | |
|---|---|
| [`library/Adk360.Platform`](../library/Adk360.Platform) | Avalonia on the console: the platform (one full-screen window), Skia on the GPU, the controller's input as routed events, and `XboxApp.Run`, an app's main loop |
| [`library/Adk360.Controls`](../library/Adk360.Controls) | UI controls: `TileGrid`, `Hub`, `AppFrame` and `AppPage`, focus and motion helpers |
| [`library/Adk360.NativeImages`](../library/Adk360.NativeImages) | native images of assemblies an app gets after it was built (plugins), compiled on the console ([AOT](aot.md)) |
| [`native`](../native) | the native platform linked into the host XEX: the GPU's device and swapchain over vulkan4xenon, frames drawn on the CPU, the controller, and moving threads between hardware threads |
| [`msbuild/Adk360.targets`](../msbuild/Adk360.targets) | the build every app runs (the `Adk360.Sdk` package brings it): Avalonia, the libraries, and the app's package |
| [`samples`](../samples) | sample apps, each about one thing, four of them in XAML ([Samples](samples.md), [XAML or code](xaml.md)) |
| [`tests`](../tests) | AvaloniaBench ([AvaloniaBench](bench.md)), ControlsCheck, LongNames, PluginCheck and NativeImagesCheck |
| [`tools`](../tools) | making the runtime profile, building, and running in xenia-edge or on a devkit |

## Requirements

- **Windows, Linux or macOS with the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)**: the
  [NuGet packages](nuget.md), or a release, have the runtime built: no WSL, no toolchain. The kit's PowerShell tools
  (`tools\*.ps1`) are for Windows; [Getting started](getting-started.md) needs none of them.
- **An Xbox 360 that runs unsigned code** (RGH or JTAG), or a devkit, to run apps on.
  [xenia-edge](https://github.com/has207/xenia-edge) runs them on the PC too.
- **Compiling ahead of time:** the packages, or a release, from 0.2.0 on. The images are compiled in xenia-edge, which the build downloads if none is set, or on a devkit
  ([Ahead of time](aot.md)). No WSL, unless the images are linked into `default.xex` (`Adk360AotDll=false`).
- **Changing the runtime:** WSL, with xsdk, vulkan4xenon, Skia and the runtime built from source
  ([Building from source](building-from-source.md)).

## Licence

The kit is licensed under the PolyForm Noncommercial License 1.0.0. **Apps made with it can have any licence**, and be
commercial: its App Permission covers the kit's parts in them ([Your app's licence](nuget.md#your-apps-licence)). A
project made with it includes a visible reference to <https://github.com/Digiex/Xbox360ADK> or <https://digiex.github.io/Xbox360ADK/>
([Licence](license.md)). The runtime,
Avalonia, Skia, xsdk and vulkan4xenon have their own licences ([Third-party software](third-party.md)).

Not affiliated with or endorsed by Microsoft. Xbox and Xbox 360 are trademarks of Microsoft Corporation.
