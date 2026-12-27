# Xbox 360 Homebrew App Development Kit

**Website and docs: <https://digiex.github.io/Xbox360ADK/>**

Apps for the Xbox 360 in C# and [Avalonia](https://avaloniaui.net), run by .NET 10 on the console itself
([dotnet-runtime-xenon](https://github.com/Digiex/dotnet-runtime-xenon)). `dotnet new install Adk360.Templates` and `dotnet new xbox360app` make an app; its project starts with the kit's SDK:

```xml
<Project Sdk="Adk360.Sdk/VERSION">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
  </PropertyGroup>
</Project>
```

and `dotnet build` makes `bin\Release\xbox`, whose `default.xex` the console starts.

The packages:

| Package | What it is |
|---|---|
| `Adk360.Sdk` | The build (an MSBuild project SDK) and the kit's tools |
| `Adk360.Platform` | Avalonia's platform on the console: the GPU, the gamepad, the app's start |
| `Adk360.Controls` | Controls for a console app: tile grids, hubs, pages |
| `Adk360.NativeImages` | Compiling plugins' native images on the console |
| `Adk360.Runtime.Xenon` | The runtime profile: the host (`default.xex`), CoreLib and the framework libraries, with the AOT compiler |
| `Adk360.Media` | Media playback's `adkmedia.dll`, with FFmpeg (LGPL 2.1 or later) |
| `Adk360.Templates` | `dotnet new xbox360app`: a new app on the SDK |

The SDK brings the others in at its own version. Getting started, and what each package's license asks of an app
that's handed out: https://github.com/Digiex/Xbox360ADK (docs/nuget.md). The kit is licensed under the PolyForm
Noncommercial License 1.0.0 with an Additional Condition, and its App Permission lets apps made with it have any
license and be commercial (LICENSE.md in each package); the runtime, Avalonia and the
rest are each under their own licenses (THIRD-PARTY-NOTICES.md).
