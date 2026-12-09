# The kit as NuGet packages

The kit also comes as NuGet packages: an app's project names the kit's SDK, and `dotnet build` brings in everything
else, with no download of the kit and no clone. They're the same kit as a release's zip, built from the same commit
by `tools\New-Release.ps1`.

## An app from the packages

```powershell
dotnet new install Adk360.Templates
dotnet new xbox360app -o MyApp
```

makes `MyApp`, HelloApp's code on the SDK at the templates' version. Or by hand, the whole project file is:

```xml
<Project Sdk="Adk360.Sdk/0.2.0">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
  </PropertyGroup>
</Project>
```

No `Import` of `Adk360.targets`, which the SDK brings. Everything in
[Your own app](getting-started.md#your-own-app) is the same; so are the properties `Adk360.targets` lists
(`Adk360SplashScreen`, `Adk360Media`, `Adk360Aot` and the rest).

```powershell
dotnet build -c Release
```

makes `bin\Release\xbox`, the package `default.xex` starts from, as in a clone. `dotnet publish` makes it in the
publish folder, and `dotnet publish -c Release -p:Adk360Aot=true` compiles it ahead of time ([Ahead of
time](aot.md)), on xenia by default, with no WSL.

`dotnet run` runs the app in xenia. The kit's tools are in the SDK's folder in the NuGet cache
(`%USERPROFILE%\.nuget\packages\adk360.sdk\<version>\tools`); the settings they need (xenia, a devkit's address)
are saved per user:

```powershell
Set-ExecutionPolicy -Scope CurrentUser RemoteSigned   # once: Windows runs no scripts by default
$tools = "$env:USERPROFILE\.nuget\packages\adk360.sdk\0.2.0\tools"
& $tools\Configure.ps1 -Xenia C:\xenia\xenia_edge.exe
& $tools\Configure.ps1 -Devkit 192.168.1.50 -Xextool C:\tools\xextool.exe
& $tools\Run-OnDevkit.ps1 -Package bin\Release\xbox -Name MyApp
```

`Configure.ps1` saves to `%LOCALAPPDATA%\Adk360\config.json` when it runs from a package (or with `-User`).
`tools\Config.ps1` reads the kit's own `config.json` first, then that one, so a clone uses the user's settings too
when it has none of its own.

## The packages

| Package | What's in it | License |
|---|---|---|
| `Adk360.Sdk` | `Sdk\Sdk.props` and `Sdk.targets` over `msbuild\Adk360.targets`; the tools that build and run apps (`tools\`), with `Adk360.Build` built (`tools\build`, for win-x64 on the .NET 10 runtime) | The kit's (`LICENSE.md`); SkiaSharp's in `licenses\` for the SkiaSharp in `Adk360.Build` |
| `Adk360.Platform` | `library\Adk360.Platform`: Avalonia's platform on the console | The kit's |
| `Adk360.Controls` | `library\Adk360.Controls`: the controls | The kit's |
| `Adk360.NativeImages` | `library\Adk360.NativeImages`, which an app that loads plugins references itself ([Ahead of time](aot.md)) | The kit's |
| `Adk360.Runtime.Xenon` | A runtime profile in `profile\`: `package\default.xex` and CoreLib, `libraries\`, and the AOT hosts `aot\compiler.xex` and `aot\host.xex` | Each part's own, named in its `LICENSE.md`; the texts in `licenses\` |
| `Adk360.Media` | `media\adkmedia.dll`, with FFmpeg's license and notice | LGPL 2.1 or later for FFmpeg, the kit's for its player: its `LICENSE.md` |
| `Adk360.Templates` | `dotnet new xbox360app`: HelloApp's code (`samples\ui\HelloApp`) with a project on the SDK | The kit's |

The SDK references the others at its own version exactly (`[0.2.0]`), and Avalonia at the version the runtime is
tested with, 12.2.1, exactly too: `Adk360.Platform` is built against Avalonia's internals, and the libraries call
into the host and `adkmedia.dll` as that version of the kit built them. `Adk360.Runtime.Xenon` and `Adk360.Media`
aren't references: their files are copied into the app's package and nothing of them reaches the app's own
dependencies. `Adk360.Media` is restored only for an app with `Adk360Media` set to true.

`Adk360RuntimeVersion` takes another version of `Adk360.Runtime.Xenon`, and `Adk360RuntimeProfile` a profile folder
of one's own (one made by `tools\New-RuntimeProfile.ps1` in a clone, say) instead of the package.

The packages need a license accepted (`requireLicenseAcceptance`): the kit's license is the PolyForm Noncommercial
License 1.0.0 with an Additional Condition, which an SPDX expression can't say, so each package carries the file.

### What isn't in the packages

The packages make and run apps; they don't make the runtime. What needs the runtime's sources and WSL needs a clone
([Building from source](building-from-source.md)):

- `tools\New-RuntimeProfile.ps1`, `tools\Build-MediaDll.ps1`, `tools\New-Release.ps1` and `tools\Test-NiDll.ps1` aren't in
  `Adk360.Sdk`.
- An AOT build that links its images or the host (`Adk360AotDll=false`, `Adk360AotJitPool`; `-NoDll`, `-Relink` or
  `-JitPool`) stops with a message: it links against the runtime built from source. The default, images in `.ni.dll`
  files beside the profile's host, needs nothing of it.
- The host isn't trimmed to an app's native calls: it keeps every Skia and HarfBuzz entry point (about 2.2 MB more
  than Silverdash's trimmed host, [Ahead of time](aot.md)).

### Where files are written

Nothing is written in the NuGet cache. Compiled AOT images are kept in
`%LOCALAPPDATA%\Adk360\aot-images\<the compiler's hash>`, the same place a clone keeps them, so a new version of the
runtime starts with no images and an old one keeps its own. The settings are in `%LOCALAPPDATA%\Adk360\config.json`.

## Handing out an app

An app's package (`bin\<Configuration>\xbox`) has software under several licenses, the same as one built from a
clone ([Third-party software](third-party.md)). The license texts that go with it are in the packages:
`Adk360.Runtime.Xenon`'s `licenses\` and `LICENSE.md`, `Adk360.Media`'s `LICENSE.md` with `COPYING.LGPLv2.1` and
`FFMPEG-NOTICE.txt` (copied beside `default.xex`), and Avalonia's and SkiaSharp's in their own NuGet packages.

## Making the packages

`tools\New-Release.ps1` makes them with a release's zips, into `dist\nuget`, at the release's version:

```powershell
.\tools\New-RuntimeProfile.ps1 -Name release -Aot
.\tools\New-Release.ps1 -Version 0.2.0
```

The runtime package needs an AOT profile (`-Aot`), whose `aot\compiler.xex` and `aot\host.xex` it ships;
`-NoNuGet` makes only the zips. The projects that pack them are in `pack\` (the SDK, the runtime and media), with the
metadata every package shares in `pack\Adk360.Pack.props`; the libraries pack from their own projects. To try the
packages before publishing them, point a `nuget.config` at `dist\nuget`, with a `globalPackagesFolder` of its own so
that a package packed again at the same version isn't taken from the cache:

```xml
<configuration>
  <config><add key="globalPackagesFolder" value="packages" /></config>
  <packageSources>
    <clear />
    <add key="local" value="C:\src\Xbox360ADK\dist\nuget" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
</configuration>
```

Publishing is `dotnet nuget push dist\nuget\*.<version>.nupkg -s https://api.nuget.org/v3/index.json -k <key>`. A
version published to nuget.org can be unlisted but never replaced.

Building, publishing and AOT run no script that needs the policy (the build starts its own with `-ExecutionPolicy
Bypass`); the tools you run yourself do ([Getting started](getting-started.md) says why `RemoteSigned`).

## Tested (2026-12-09)

HelloApp's code, as a new project outside the kit with `<Project Sdk="Adk360.Sdk/0.2.0-trial.1">`, an empty NuGet
cache and packages from `dist\nuget`:

- `dotnet build` made its package from `Adk360.Runtime.Xenon`'s profile; in xenia it dismissed its splash at 4.6 s.
- `dotnet publish -p:Adk360Aot=true` compiled ten images on xenia in 162 s, into `%LOCALAPPDATA%\Adk360\aot-images`,
  and wrote no file in the NuGet cache. On the devkit it loaded the ten `.ni.dll` files from 0x89000000 and drew its
  UI; in xenia it dismissed its splash at 2.6 s.
- In a clean Windows Sandbox with only the .NET 10.0.405 SDK: `dotnet new install Adk360.Templates` and `dotnet new
  xbox360app` from a local feed, then `dotnet build`, `-p:Adk360Media=true` and `dotnet publish` (no AOT: no
  xenia there) all worked; `Configure.ps1` from the package stopped under the default policy (Restricted) and ran
  after `Set-ExecutionPolicy -Scope CurrentUser RemoteSigned`, saving to `%LOCALAPPDATA%`.
- `-p:Adk360Media=true` put `adkmedia.dll`, `COPYING.LGPLv2.1` and `FFMPEG-NOTICE.txt` in the package, and
  `-p:Adk360AotDll=false` stopped with its message.
