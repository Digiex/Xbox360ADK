# The kit as NuGet packages

The kit comes as NuGet packages, which [Getting started](getting-started.md) uses: an app's project names the kit's
SDK, and `dotnet build` brings in everything else, with no download of the kit and no clone. They're the same kit as a
release's zip, built from the same commit by `tools\New-Release.ps1`.

## An app from the packages

```powershell
dotnet new install Adk360.Templates
dotnet new xbox360app -o MyApp
```

makes `MyApp`, HelloApp's code on the SDK at the templates' version. Or by hand, the whole project file is:

```xml
<Project Sdk="Adk360.Sdk/VERSION">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
  </PropertyGroup>
</Project>
```

No `Import` of `Adk360.targets`, which the SDK brings. Everything in
[Your own app](getting-started.md#your-own-app) is the same; so are the properties
(`Adk360SplashScreen`, `Adk360CertificateFile`, `Adk360Media`, `Adk360Aot` and the rest: [Project settings](project-settings.md)).

```powershell
dotnet build -c Release
```

makes `bin\Release\xbox`, the package `default.xex` starts from, as in a clone. `dotnet publish` makes it in the
publish folder. A Release build or publish is compiled ahead of time ([Ahead of
time](aot.md); with `-p:Adk360Aot=true` on `dotnet publish` in 1.3.1 and before), the app's own code on xenia by default, which it downloads if you have none set, with no WSL. `-p:Adk360Store=true` also writes a release for the Silverdash360
store, and the template's `.github/workflows/release.yml` publishes one from a tag ([The Silverdash360
store](store.md), [Building on GitHub](github-actions.md)).

`dotnet run` runs the app in xenia. The rest is the `adk360` command, the `Adk360.Tool` .NET tool:

```powershell
dotnet tool install -g Adk360.Tool
adk360 configure --xenia C:\xenia\xenia_edge.exe --devkit 192.168.1.50
adk360 run bin/Release/xbox
adk360 devkit bin/Release/xbox
```

- `adk360 configure` saves the settings and lists them: `--xenia` (xenia-edge's executable) and `--devkit` (a devkit's
  or an XBDM console's address). From the tool they go in the user's folder for the kit:
  `%LOCALAPPDATA%\Adk360\config.json` on Windows, `~/.local/share/Adk360/config.json` on Linux,
  `~/Library/Application Support/Adk360/config.json` on macOS. A clone's tools read the kit's own `config.json`
  first, then that one.
- `adk360 run <package> [--seconds <s>] [--headless]` runs a package in xenia, printing its log as it's written,
  until the app ends or xenia is closed. With `--seconds`, xenia is stopped after that many seconds.
- `adk360 devkit <package> [--name <name>] [--folder <console folder>] [--seconds <s>] [--out <folder>]` sends it to
  `HDD:\DEVKIT\<name>` on the console (or to `--folder`'s `<name>` folder), starts it and brings back its log
  (`default.log`), the console's debug output and its `out` folder when it ends. It waits `--seconds` (300 by
  default); after that the app is left running on the console, the debug output stops being recorded, and what the
  log and the `out` folder hold so far is brought back.
- `adk360 aot <package> --runtime-profile <profile>` compiles a package ahead of time, as `-p:Adk360Aot=true` does,
  downloading a xenia-edge to compile on if none is set ([The xenia it compiles on](aot.md#the-xenia-it-compiles-on)).

The tool is .NET with no native code, and the SDK's build runs the same tool with `dotnet`: nothing in building,
publishing, AOT or running needs PowerShell or Windows ([On Linux and macOS](#on-linux-and-macos)).

## On Linux and macOS

The packages work as they are with the .NET 10 SDK on Linux and macOS: `dotnet build`, `dotnet publish`
(`-p:Adk360Aot=true` too) and `adk360`. Apps run on a devkit from any of them; xenia-edge has builds for Linux and
for Macs with Apple silicon, which an app and an AOT build have been run on. What still needs Windows is a clone's PowerShell tools (`tools\*.ps1`), and making the
runtime, which needs WSL or Linux ([Building from source](building-from-source.md)).

## The packages

| Package | What's in it | License |
|---|---|---|
| `Adk360.Sdk` | `Sdk/Sdk.props` and `Sdk.targets` over `msbuild/Adk360.targets`, and the kit's tool, `Adk360.Build`, built in `tools/build` (.NET 10, any OS), which the build runs | The kit's (`LICENSE.md`) |
| `Adk360.Platform` | `library\Adk360.Platform`: Avalonia's platform on the console | The kit's |
| `Adk360.Controls` | `library\Adk360.Controls`: the controls | The kit's |
| `Adk360.NativeImages` | `library\Adk360.NativeImages`: images compiled on the console. `Adk360.Platform` brings it after 1.3.1; before, an app that loads plugins references it itself ([Ahead of time](aot.md)) | The kit's |
| `Adk360.Runtime.Xenon` | A runtime profile in `profile\`: `package\default.xex` and CoreLib, `libraries\`, the AOT hosts `aot\compiler.xex` and `aot\host.xex`, and after 1.3.1 the images every app has alike, in `aot\images` | Each part's own, named in its `LICENSE.md`; the texts in `licenses\` |
| `Adk360.Media` | `media\adkmedia.dll`, with FFmpeg's license and notice | LGPL 2.1 or later for FFmpeg, the kit's for its player: its `LICENSE.md` |
| `Adk360.Templates` | `dotnet new xbox360app`: HelloApp's code (`samples\ui\HelloApp`) with a project on the SDK | The kit's |
| `Adk360.Tool` | The `adk360` command (`dotnet tool install -g Adk360.Tool`): the same tool as the SDK's, from `msbuild\Adk360.Build` | The kit's |
| `Adk360.Preview` | The `adk360-preview` command (`dotnet tool install -g Adk360.Preview`): draws an app's views on the PC to PNG files and a text outline ([Previewing layouts](preview.md)), with Avalonia, Inter, SkiaSharp, Skia and HarfBuzz for the PC | The kit's for its own code; the others' own, named in its `THIRD-PARTY-NOTICES.md` |

The SDK references the others at its own version exactly (`[VERSION]`), and Avalonia at the version the runtime is
tested with, 12.2.1, exactly too: `Adk360.Platform` is built against Avalonia's internals, and the libraries call
into the host and `adkmedia.dll` as that version of the kit built them. `Adk360.Runtime.Xenon` and `Adk360.Media`
aren't references: their files are copied into the app's package and nothing of them reaches the app's own
dependencies. `Adk360.Media` is restored only for an app with `Adk360Media` set to true.

`Adk360RuntimeVersion` takes another version of `Adk360.Runtime.Xenon`, and `Adk360RuntimeProfile` a profile folder
of one's own (one made by `tools\New-RuntimeProfile.ps1` in a clone, say) instead of the package.

The packages need a license accepted (`requireLicenseAcceptance`): the kit's license is the PolyForm Noncommercial
License 1.0.0 with an Additional Condition and an App Permission, which an SPDX expression can't say, so each package carries the file.

### What isn't in the packages

The packages make and run apps; they don't make the runtime. What needs the runtime's sources and WSL needs a clone
([Building from source](building-from-source.md)):

- The PowerShell tools (`tools\*.ps1`) aren't in the packages: `adk360` does what an app's maker runs (configure, run
  on xenia or a devkit, AOT), and the rest (`New-RuntimeProfile.ps1`, `Build-MediaDll.ps1`, `New-Release.ps1`)
  makes the kit itself.
- An AOT build that links its images or the host (`Adk360AotDll=false`; `-NoDll` or `-Relink`) stops with a message:
  it links against the runtime built from source. `Adk360AotJitPool` needs no link from 0.2.1 on ([aot.md](aot.md),
  "The JIT pool"). The default, images in `.ni.dll`
  files beside the profile's host, needs nothing of it.
- The host isn't trimmed to an app's native calls: it keeps every Skia and HarfBuzz entry point (about 2.2 MB more
  than Silverdash's trimmed host, [Ahead of time](aot.md)).

### Where files are written

Nothing is written in the NuGet cache. Compiled AOT images are kept in the user's folder for the kit
(`%LOCALAPPDATA%\Adk360` on Windows, `~/.local/share/Adk360` on Linux), in `aot-images/<the runtime's AotCompiler id>`, the
same place a clone keeps them, so a new version of the runtime starts with no images and an old one keeps its own.
The xenia-edge an AOT build downloads is in `xenia` there, and the settings are in `config.json`.

## Handing out an app

An app's package (`bin\<Configuration>\xbox`) has software under several licenses, the same as one built from a
clone ([Third-party software](third-party.md)). The license texts that go with it are in the packages:
`Adk360.Runtime.Xenon`'s `licenses\` and `LICENSE.md`, `Adk360.Media`'s `LICENSE.md` with `COPYING.LGPLv2.1` and
`FFMPEG-NOTICE.txt` (copied beside `default.xex`), and Avalonia's and SkiaSharp's in their own NuGet packages.

### Your app's licence

An app made with the kit can have any licence, open source or not, and be free or sold. The kit's own licence is
noncommercial, but its App Permission ([Licence](license.md#app-permission)) covers the kit's parts in an app:

- **The kit's parts** (`Adk360.*.dll`, the native platform in `default.xex`, the kit's player in `adkmedia.dll`) go
  out in the app under the app's licence. So does code from the templates and samples.
- **GPL and similar licences** ask for the whole app's source: the source of the kit's parts in the app may be offered
  under that licence with it.
- **The reference stays:** the app has a visible reference to <https://github.com/Digiex/Xbox360ADK> or
  <https://digiex.github.io/Xbox360ADK/> in its
  documentation, credits or "about" information.
- **Other software in the package** keeps its own licences, whatever the app's is
  ([Third-party software](third-party.md)). With media playback, that's FFmpeg's LGPL ([Media](media.md)).

The kit itself stays noncommercial: the permission is for apps, not for another development kit or library made from it.

## Making the packages

`tools\New-Release.ps1` makes them with a release's zips, into `dist\nuget`, at the release's version:

```powershell
.\tools\New-RuntimeProfile.ps1 -Name release -Aot
.\tools\New-Release.ps1 -Version VERSION
```

The runtime package needs an AOT profile (`-Aot`), whose `aot\compiler.xex` and `aot\host.xex` it ships;
`-NoNuGet` makes only the zips. The projects that pack them are in `pack\` (the SDK, the runtime, media, the templates and the tool), with the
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

## Publishing

The packages go to nuget.org from GitHub Actions, with [Trusted
Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing): `.github/workflows/nuget.yml` takes a
release's eight `.nupkg` files, as `New-Release.ps1` made them, and pushes them with an API key nuget.org gives the
workflow for an hour. No key is kept anywhere. A version published to nuget.org can be unlisted but never replaced.

Set up once:
1. **On nuget.org:** your username > Trusted Publishing > add a policy, owned by the account (or organization) that
   is to own the packages: repository owner `Digiex`, repository `Xbox360ADK`, workflow file `nuget.yml`,
   environment `nuget`. Its scopes have to allow new packages, for the first publish of each ID.
2. **In the repository's settings:**
   - Environments > New environment `nuget`, with required reviewers, so a publish waits for approval;
   - Secrets and variables > Actions > the secret `NUGET_USER`: the nuget.org username (the profile name, not the
     email address).

Then, for each release, once its packages are attached:

```sh
gh workflow run nuget.yml -R Digiex/Xbox360ADK -f tag=v0.2.1
```

(or Actions > Publish to nuget.org > Run workflow). The run stops unless it finds all nine packages at the tag's
version, and `--skip-duplicate` makes a second run push only what the first didn't.

By hand instead, with an API key from nuget.org: `dotnet nuget push dist\nuget\*.<version>.nupkg -s
https://api.nuget.org/v3/index.json -k <key>`.

## Tested (2026-12-09)

0.2.0, from its packages in a local feed and an empty package cache (2026-12-10): a template app that uses libraries
the earlier profiles didn't have (System.Text.Json, System.Data, LINQ to XML, `XmlSerializer`, Dataflow, PLINQ, code
pages, `dynamic`) ran each of them in xenia and on the devkit with the JIT, its package holding 69 of the profile's 171
libraries; Deflate (`ZipArchive`) had no native zlib in 0.2.0's host and threw `ZLibException` (the host has zlib-ng
and Brotli since runtime 4406d7a5a4e). Published with
`Adk360Aot`, it compiled its ten images in xenia in under 3 minutes and ran them on the devkit; `dynamic` needed
`Microsoft.CSharp` and `System.Linq.Expressions` in `aot-assemblies.txt` ([Ahead of time](aot.md)).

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

Again with the `adk360` tool (0.3.0-trial.6), from a local feed and an empty package cache: `dotnet tool install
Adk360.Tool` (46 KB) and `adk360 configure`; the template app built; `dotnet publish -p:Adk360Aot=true` compiled
only its own and the ADK libraries' images (the rest came from the per-user cache) with no PowerShell; `adk360 run`
and `dotnet run` printed its log from xenia; `adk360 devkit` sent it to the devkit unconverted, where its ten
`.ni.dll` images loaded, its splash was dismissed at 2.0 s and it exited with status 0.
