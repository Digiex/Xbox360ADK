# Project settings

What an app's project file (`.csproj`) can set. Each goes in a `PropertyGroup`, and paths are from the project's folder:

```xml
<Project Sdk="Adk360.Sdk/VERSION">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <Adk360Media>true</Adk360Media>
    <Adk360TitleName>My App</Adk360TitleName>
    <Adk360TitleIcon>icon.png</Adk360TitleIcon>
  </PropertyGroup>
</Project>
```

Any of them can be given on the command line instead, for one build: `dotnet build -c Release -p:Adk360Media=true`.

## The app

| Property | What it does | Default |
|---|---|---|
| `Adk360SplashScreen` | the picture shown while the app starts, a PNG up to 1280x720; `none` for no picture ([The splash screen](splash-screen.md)) | `SplashScreenImage.png` beside the project, or else the kit's |
| `Adk360TitleId` | the title ID, eight hex digits ([below](#the-title-id)) | `FFFE07D1`, the Xbox Dashboard's |
| `Adk360TitleName` | the name file managers and launchers show | none |
| `Adk360TitleIcon` | the icon they show, a 64x64 PNG of at most 32 KB | none |
| `Adk360Arguments` | `Main`'s arguments, separated by `;` | none |
| `Adk360Media` | `true`: video, music and sounds ([Media playback](media.md)) | `false` |
| `Adk360Updater` | `true`: `updater\updater.xex` in the package, the program that finishes an update of the app's own files once the app has ended, and `updater\planner.dll`, the version's own job reader and runner ([Updating an app's files](updater.md)). |
| `Adk360UpdatePlannerSource` | The app's own part of its update planner, compiled into `updater\planner.dll` with the kit's (default: `UpdatePlanner.cs` beside the project, when there is one). |
| `Adk360UpdatePlanner` | An assembly of the app's own making, packaged as `updater\planner.dll` in place of the one the build makes. |
| `Adk360InterFont` | `false`: leaves out Inter, for an app with a font of its own ([Fonts](fonts.md)) | `true` |
| `Adk360CertificateFile` | the certificate authorities HTTPS trusts, a PEM file; `none` for no file ([HTTPS](networking.md#https)) | `ssl\cert.pem` beside the project, or else Mozilla's |

Files the app reads, such as pictures, are the project's own items, copied beside `default.xex`:

```xml
<ItemGroup>
  <None Include="Assets\**" CopyToOutputDirectory="PreserveNewest" />
</ItemGroup>
```

## Running: `dotnet run`

| Property | What it does | Default |
|---|---|---|
| `Adk360RunOn` | `Xenia` or `Devkit` | `Xenia` |
| `Adk360RunHeadless` | `true`: xenia without its window | `false` |
| `Adk360RunSeconds` | how long to wait for the app to end; xenia is stopped then, a devkit's app left running | no limit in xenia, 300 on a devkit |
| `Adk360RunFolder` | the folder on the devkit the app's folder goes in | `HDD:\DEVKIT` |

## Compiling ahead of time

A Release build compiles the package ahead of time, so the app starts faster ([Ahead of time](aot.md)); in 1.3.1 and
before, only `dotnet publish -p:Adk360Aot=true` does.

| Property | What it does | Default |
|---|---|---|
| `Adk360Aot` | `true`: the package is compiled ahead of time. `runtime`: it takes the images that come with the kit, the framework's and Avalonia's, and compiles none; the app's own code runs through the JIT (from 1.4.0). `false`: no ahead-of-time images; the console compiles the code as it runs | `true` in Release, `runtime` in Debug |
| `Adk360AotReferences` | `false`: the app's project references and NuGet packages aren't compiled ahead of time with it (from 1.4.0) | `true` |
| `Adk360AotCompileOn` | where the app's images are compiled: `Xenia`, `Devkit`, or `Console` (the app's first start there) | `Xenia`, and the console if that fails |
| `Adk360XeniaDownload` | `false`: doesn't download a xenia-edge to compile on when none is set | `true` |
| `Adk360AotJitPool` | the size of the memory for code that's still compiled on the console, such as `0x1000000` | 8 MB |
| `Adk360AotCompress` | How the AOT images that stay in files are made smaller. `lz4`: packed to a third, for the host to unpack as it reads them; sooner started from any drive. `lzx`: they and the package's native DLLs (`adkmedia.dll`) compressed as XEXs, the images to a quarter; sooner from a slow drive, later from the hard drive. A number from 1 to 100: that share of the images' bytes with `lzx`, the largest first. `false`: as they are ([Read ahead, and compressed images](aot.md#read-ahead-and-compressed-images); from 1.4.0) | `lz4` |
| `Adk360SingleFile` | What goes into `default.xex`, after the XEX, packed with LZ4. `runtime`: the runtime's and the kit's assemblies and images and the host, behind a stub the console starts; the app's own assemblies and images stay in files. `true`: the app's too, one file where there were a hundred. `store`: every assembly and image, not packed. `false`: nothing ([Ahead of time](aot.md#one-file); from 1.4.0) | `runtime` in an AOT build |
| `Adk360AotRecordProfile` | `true`: the app records an AOT profile as it runs, `app.aotprofile` beside `default.xex` ([Compiled from a profile](aot.md#compiled-from-a-profile)) | `false` |
| `Adk360AotRecordSeconds` | how long it records | 150 |
| `Adk360AotProfileHint` | `false`: no warning (`ADK1001`) that the build has no AOT profile | `true` |

Two files beside the project also count: `app.aotprofile`, an AOT profile to compile from, and `aot-assemblies.txt`,
the assemblies to compile in place of the default list.

## Publishing: `dotnet publish`

| Property | What it does | Default |
|---|---|---|
| `Adk360Store` | `true`: also writes a release for the Silverdash360 store ([The Silverdash360 store](store.md)) | `false` |

## For the kit's own work

| Property | What it does | Default |
|---|---|---|
| `Adk360Package` | `false`: no package after a build | `true` for an app |
| `Adk360RuntimeProfile` | a folder with another runtime profile | the kit's |
| `Adk360RuntimeVersion` | another version of the runtime's package | the SDK's own |
| `Adk360MediaDir` | a folder with another `adkmedia.dll` | the kit's |
| `Adk360AotDll`, `Adk360AotRelink` | link compiled code, or the host, for this app; both need the runtime's sources ([Ahead of time](aot.md)) | `true`, `false` |

## The title ID

The console knows a title by its title ID, eight hex digits in its XEX: it keeps the title's saves under it, and shows
its name to friends. An app has none of its own by default: it runs as the Xbox Dashboard, `FFFE07D1` (checked on the
devkit, 2026-12-16). To give the app an ID, and a name with it:

```xml
<Adk360TitleId>41444B01</Adk360TitleId>
<Adk360TitleName>My App</Adk360TitleName>
<Adk360TitleIcon>icon.png</Adk360TitleIcon>
```

- **The icon:** a 64x64 PNG of at most 32 KB, by its path from the project; the build stops on any other. It's kept in
  the XEX with the name, where file managers and dashboards look for a title's icon.
- **A name or an icon without an ID:** both can be set without `Adk360TitleId`. The app still runs as the Xbox
  Dashboard, and the console's own screens and friends show that; only what reads the XEX itself, such as
  Silverdash360's file browser, shows the app's own. An icon with no name set goes with the app's name.
- **Where it goes:** the build writes them into the package's `default.xex`, and an ahead-of-time build keeps them in
  the host it puts there, with no relinking (`adk360 title <default.xex>` shows what a package has).
- **No ID at all:** an XEX without one runs as `00000000` on the console; the build never makes one.
- **Apps from before this:** every app was `5853444B`. What such an app saved through the console's own storage
  under that ID isn't found under another; `Adk360TitleId` set to `5853444B` keeps it. Files the app writes beside itself
  (`game:\`) don't depend on the ID.
