# Ahead of time

An app's code can run two ways. Through the runtime's JIT, each method is compiled on the console the first time it's
called. Compiled ahead of time (AOT), the methods come compiled already, as images beside the app's `default.xex`
(`<assembly>.ni.dll`).

**A Release build is compiled ahead of time.** `dotnet build -c Release`, `dotnet run -c Release` and
`dotnet publish -c Release` all make an AOT package, with nothing to set up.

**A Debug build takes the images that come with the kit and compiles none** (`Adk360Aot=runtime`): the framework's
and Avalonia's code is the compiled code a Release build has, and the app's own assemblies run through the JIT. An
AOT profile and `aot-assemblies.txt` are a Release build's and are passed over. When the kit's images don't all fit
the app's assemblies (an app that pins another Avalonia) or the runtime profile has none, the build says so and
leaves the package to the JIT, as with `Adk360Aot=false`; so does a build that records a profile
(`Adk360AotRecordProfile`). FormApp's Debug build with nothing changed takes 5.2 s where the JIT's took 4.4 s; the
first one takes 6 s longer, packing the runtime's files, which are then kept packed in the user's folder for the
kit (`lz4-cache`, 35 MB, what isn't asked for in 30 days goes). On the devkit, 2026-12-29, one start of each, from the restart to the first
frame: 25.0 s from the SSD and 28.6 s from a USB drive, where the same build with `Adk360Aot=false` took 32.6 s
and 39.2 s; its 31 checks used 1.8 MB of the host's JIT pool where that one used 7.1 MB.

`-p:Adk360Aot=false`, or `<Adk360Aot>false</Adk360Aot>` in the project file, makes either build run through the
JIT alone.

!!! note "After 1.3.1"
    This is how the kit builds in versions after 1.3.1. In 1.3.1 and before, only `dotnet publish -p:Adk360Aot=true`
    compiles ahead of time, it compiles the framework's images itself (two to three minutes the first time), and a
    compile that fails stops the build.

**When AOT helps:**
- **Start-up is faster.** It also takes fewer hitches the first time each screen or animation runs. On a devkit,
  dotnet-runtime-xenon's Avalonia bench drew its first scene's first frame in 1.5 s instead of 4 s.
- **The JIT's pool stays small**, since less code is compiled while the app runs.

**What it costs:**
- **The package is larger.** HelloApp's is 87 MB instead of 46 MB, with every method of ten assemblies compiled (eleven after 1.3.1, about 3 MB more). An
  [AOT profile](#compiled-from-a-profile) recorded from the app brings that down, and starts it faster still.
- **Once an app is running, AOT code is about as fast as the JIT's.** On a devkit the Avalonia bench's managed work was
  a little slower with AOT. The details are in dotnet-runtime-xenon's `src/mono/xsdk/CONSOLE.md`, under "Ahead of time"
  and "Against Silverlight and XboxNGen".

## What a Release build does

1. **It takes the images that come with the kit.** CoreLib, `System.Linq`, `System.Collections`, Avalonia's four,
   SkiaSharp and the kit's own libraries are the same in every app, so the kit brings their images compiled already
   ([below](#the-images-that-come-with-the-kit)).
2. **It compiles the app's own assembly**, and after 1.3.1 the libraries it references, in xenia-edge on the PC, which it downloads if you have none set
   ([The xenia it compiles on](#the-xenia-it-compiles-on)). HelloApp's takes about 10 seconds. The image is kept, so a
   build with no change to the code compiles nothing.
3. **If that compile fails**, the build warns (`ADK1002`) and still makes the package. The app then compiles its own
   assembly on the console, at its first start ([below](#when-the-pc-cant-compile-the-consoles-first-start)).

HelloApp on Windows (2026-12-28): a Release build takes 5 s when its image is kept, as the same build without AOT
does; compiling its image adds about 10 s. In 1.3.1 an AOT publish that had to compile the framework's images took two to three
minutes.

**With an AOT profile** (`app.aotprofile` beside the project) every image is compiled from the profile instead, the
framework's too, so the kit's own images aren't used: [Compiled from a profile](#compiled-from-a-profile). A build
without one says so in a warning (`ADK1001`), once a build; `<Adk360AotProfileHint>false</Adk360AotProfileHint>` in the
project file turns it off.

## The images that come with the kit

The runtime package (`Adk360.Runtime.Xenon`, [NuGet packages](nuget.md)) and a release's runtime have, in
`aot\images`, the image of each assembly every app has alike: `System.Private.CoreLib`, `System.Linq`,
`System.Collections`, `Avalonia.Base`, `Avalonia.Controls`, `Avalonia.Skia`, `Avalonia.Themes.Simple`, `SkiaSharp`, and in
the package `Adk360.Platform`, `Adk360.Controls` and `Adk360.NativeImages`. They're 45 MB; without
`Avalonia.Themes.Simple`'s 2.7 MB, which is new after 1.3.1, they were 42 MB and about 12.5 MB of the package's download.
`Avalonia.Themes.Simple` is there for the controls `XboxTheme` leaves to `SimpleTheme`
([Controls](controls.md#avalonias-own-controls)): with its image FormApp's page of them showed in 1.6 s in xenia-edge
instead of 2.6 to 3.1 s, and an app's 11 or 12 images loaded in the same 0.19 to 0.22 s (two runs each, 2026-12-28).

- **When one is used.** An image fits one build of its assembly and of the assemblies that one references. The build
  checks that for each (the module version ids, as for the images it keeps itself), and takes the kit's image when it
  fits and the build has no AOT profile. One that doesn't fit is compiled on the PC, as before: after an app pins
  another Avalonia, say.
- **In a clone of the kit** the three libraries are built from their source, so their images are compiled at the first
  AOT build (about 25 s, then kept). The framework's seven come with the release's runtime.
- **Where they go.** Each image is made for the address it has in an app with the default 8 MB JIT pool and no native
  DLL in the way, and is copied as it is there. In another layout (`Adk360AotJitPool`, `Adk360Media`'s DLL moved) the
  build moves it, with the list of addresses in it that `<assembly>.ni.relocs` keeps. A moved image is the same file,
  byte for byte, as one compiled for its new address (checked for all ten on 2026-12-28).
- **Making them.** `tools\New-CoreImages.ps1` compiles them into a runtime profile; `tools\New-Release.ps1` runs it
  for the release's runtime and again for the package, with the libraries as packed.

## When the PC can't compile: the console's first start

The compile on the PC can fail: there's no xenia-edge for the PC, it can't start, or the download is blocked. A build
with no AOT profile then warns and goes on:

```
warning ADK1002: the images couldn't be compiled on Xenia: … The app is packaged without them and compiles
them on the console at its first start, which takes a while there.
```

The package has the kit's images and `aot-pending.txt`, which names the assemblies left over (the app's own, as a
rule). On the console:

1. **The first start** shows the splash screen, then starts the title again to compile.
2. **The compile** shows "Compiling, please wait" under the splash image, and starts the app again when it's done.
3. **That start** writes the image beside `default.xex` and adds it to `ni.txt`. The app's own code still runs through
   the JIT this once.
4. **Every start after** loads the image as it loads those the build made.

`XboxApp.Run` does this (`NativeImages.CompilePending`, in `Adk360.NativeImages`), so an app needs no code for it.
Each assembly is asked for once: one that doesn't compile is left to the JIT, with the reason in `aot\job.log` in the
app's folder. An update of the app replaces `ni.txt` and its assembly, and the first start after it compiles again. When the same
files are copied over the app again, the image the console wrote is still there, and the next start lists it again
without compiling.

`-p:Adk360AotCompileOn=Console` leaves the compile to the console without trying the PC.

**A build with an AOT profile stops instead**, with the compile's error. The console compiles whole assemblies, so
going on would quietly ship a larger, slower app than the profile was recorded for. Fix the compile, compile on a
devkit (`-p:Adk360AotCompileOn=Devkit`), or build without the profile.

HelloApp ran the whole chain in xenia on 2026-12-28, each start begun by hand, as xenia doesn't follow a title that
starts itself: the first start asked for the compile, the second compiled it, the third wrote the image at 0x89000000,
and the fourth loaded it with the others. On the devkit, 2026-12-29, FormApp built with
`Adk360AotCompileOn=Console` compiled its four images (its own and, in a clone, the kit's three libraries'),
started again, wrote them from 0x89000000 and passed its 31 checks, from the SSD and from a USB drive: the start
that wrote them reached `main` 36 s after the restart from the SSD and 143 s after it from the USB drive, where a
start with nothing to compile takes 20 s. Before that day's change the images were lost on a USB drive: it refuses
a rename into another folder, which is how they were moved beside `default.xex`, and the app ran on through the
JIT. They're copied now.

## Making a runtime profile ready for AOT

A release's runtime profile from 0.2.0 on, and `Adk360.Runtime.Xenon` ([NuGet packages](nuget.md)), are ready for AOT:
they have `aot\compiler.xex` and `aot\host.xex`, and the default build, images in `.ni.dll` files, needs nothing
else. Making a profile ready yourself, and `-NoDll` or `-Relink`, which link the host in WSL, need the
runtime built from source ([Building from source](building-from-source.md)). An older release's profile isn't ready,
and `-Aot` stops with a message saying so.

AOT needs the runtime built with Mono's AOT compiler, as well as the plain runtime:

```sh
AOT=1 XSDK=~/xsdk bash src/mono/xsdk/build.sh
```

Run that in WSL, in the dotnet-runtime-xenon checkout. It builds into `~/build/dotnet-xenon-mono-aot`.

Then make the profile with `-Aot`:

```powershell
.\tools\New-RuntimeProfile.ps1 -Aot
```

This adds `aot\compiler.xex`, a host that compiles assemblies instead of running them. It also adds `aot\host.xex`, an app's host over the AOT runtime with no images in it: an app
whose images are `.ni.dll` files (the default, below) runs it as it is, so that build needs no WSL. Only the profile is
made in WSL.

## Building an app ahead of time

```powershell
dotnet build samples\ui\HelloApp\HelloApp.csproj -c Release
```

This makes the package as usual (`bin\Release\xbox`), then compiles it ahead of time there
([What a Release build does](#what-a-release-build-does)). `dotnet publish -c Release` does the same in the publish
folder (`bin\Release\net10.0\publish`, or the folder `-o` names). `adk360 aot <package> --runtime-profile <profile>`
is the step on its own, and in a clone `tools\Aot-XboxApp.ps1` runs it with the options below as its parameters.

While an assembly compiles, the console shows the app's splash image with "Compiling, please wait" on a
dark box below the middle, its dots counting: the compiler's host draws it when `app.txt` starts `--aot=`.

It takes files beside the project (`aot-assemblies.txt`, `app.aotprofile`, below) and properties:
`Adk360AotCompileOn` (`Xenia`, `Devkit` or `Console`), `Adk360XeniaDownload` (below), `Adk360AotJitPool`,
`Adk360AotCompress` ("Read ahead, and compressed images", below), `Adk360SingleFile` ("One file", below), `Adk360AotDll` (`false` links the images into
`default.xex`) and `Adk360AotRelink` (`true` links the host for this app alone, the images still in their files:
"Native code nothing calls", below).

**Which assemblies get images.** By default:
- the app's own assembly;
- after 1.3.1, the assemblies the app brings itself: those of its project references and of its NuGet packages (and of
  the packages those need). `<Adk360AotReferences>false</Adk360AotReferences>` leaves them to the JIT, as before;
- `Adk360.Platform`, `Adk360.Controls` and `Adk360.NativeImages`;
- `Avalonia.Base`, `Avalonia.Controls`, `Avalonia.Skia`, `Avalonia.Themes.Simple` (after 1.3.1) and `SkiaSharp`;
- `System.Private.CoreLib`, `System.Linq` and `System.Collections`.

The app's references are compiled on its build, each by itself, and cached like its own assembly. One that doesn't
compile is left to the JIT with a warning (`ADK1003`), and the rest of the package is made as usual. A test app with
a library project and Newtonsoft.Json 13.0.3 built both in xenia-edge and ran with its 14 images there (2026-12-28):
Newtonsoft.Json's image is 3 MB for a 0.7 MB assembly. A big package costs its size several times over, which an
[AOT profile](#compiled-from-a-profile) brings down. A build that links the images into the host
(`Adk360AotDll=false`, `Adk360AotRelink=true`) still compiles the default list without them.

To choose others, list them in `aot-assemblies.txt` beside the project, one name a line (`#` starts a comment line).
The file replaces the default list rather than adding to it, the app's references included, so to add an assembly,
list the defaults above too, with the app's own assembly by its name. Assemblies without an image still run through the JIT, in the host's `.jit`
pool (below):
code that generates a lot of it at run time, such as `dynamic` (`Microsoft.CSharp` and `System.Linq.Expressions`) or
Deflate, GZip and Brotli (`System.IO.Compression`, `System.IO.Compression.Brotli`), does better with its assemblies
compiled. Those that are in the default list still come from the kit's own images. A test app with all four of those added to the defaults (14 images, 0x83CB0000 to 0x86FB0000) passed on the
devkit and in xenia on 2026-12-10, with 1984 KB of the pool used. `aot.txt` in the package lists the assemblies that
have images.

**The JIT pool.** The host's pool is 8 MB unless `Adk360AotJitPool` (`-JitPool`) sets another size, at least 2 MB
(0x200000) and a multiple of 64 KB. The pool is the image's last section, zeros the XEX doesn't store but the console
maps, so it costs launch time and memory: 8 MB launched about 0.15 s later than 2 MB on the devkit (the host's
`main at`, three runs each). The profile's `aot\host.xex` is linked with 2 MB (`AotHostJitPool` in `profile.json`),
and `adk360 aot` grows it for each app by adding pages to the image's end, with the page descriptors, sizes and
digests that go with them (`msbuild\Adk360.Build\HostXex.cs`); the host takes its pool to run to the image's end. So
setting the size needs no WSL, from a release's profile or the NuGet packages, from 0.2.1 on. The pool starts at
0x834B0000 in 0.2.1's host, so one of more than 11.3 MB (0xB50000) holds 0x84000000, where xenia-edge doesn't run JIT
code ([media.md](media.md)): the build warns, and such an app runs on a console but crashes in xenia once its JIT
reaches that address.

**Sizing it.** The host logs the pool's use when the app ends (`host: JIT pool 1280 KB used of 8192 KB` in
`default.log`), so an app's own figure is a session away. Silverdash, compiled from its profile with the default
8 MB, over 61 runs on the devkit (2026-12-23/24): 0.6-0.7 MB by its hub, 1.0-1.3 MB after a tour of its pages, and
1.5-1.9 MB after the tour and its six test suites, with no plug-in installed. A pool of 4 MB would hold twice the
most it has used and give 4 MB of memory back. It wasn't built that way: Silverdash compiles a plug-in's image on the
console at its first use ("Compiling on the console"), so a plug-in's code comes out of the pool only when that
leaves no image, but what one takes then hasn't been measured, and a full pool ends the app. As a rule: twice the
largest use the app's longest session logs, and more for an app that may run code it has no image for.

**When the pool is full**, the app ends: its `default.log` says how much of the pool was used and the two ways to give
it room (a larger `Adk360AotJitPool`, or more assemblies in `aot-assemblies.txt`), and the app exits with status 3
at once, with XAM's notification queued to say to read the log; XAM shows it after the app has ended.

```
host: the JIT's pool is full: 8192 KB of 8192 KB used, 65536 bytes more wanted, so the app ends here.
host: give it room: build with a larger pool (-p:Adk360AotJitPool=0x1000000 for 16 MB), or compile more of its ...
```

The host also writes why to `game:\last-exit.txt`, as for any end but Main's return or an exit with 0, and
`XboxApp.Run` says so at the next start. The log of the run that ended is `default.log.last` by then.

Before 0.2.1 the runtime aborted instead (`has no room for 65536 more`, then an assertion in `mini.c`), and when that
happened after the first frame the console hung: the abort's exit wrote into the GPU's ring while the render thread
was writing its own packets. xsdk now ends the GPU's work from another thread without writing to it. On the devkit,
an app that compiled expressions until the pool ran out ended with status 3 on its UI thread and on a worker thread,
with the 2 MB pool (about 1,000 lambdas) and the 8 MB one (123,500).

**Compiling the images.** Mono's AOT compiler is part of the runtime, so it compiles on the console's own terms:
1. The profile's `compiler.xex` runs over a copy of the package, once for each assembly that has no image yet.
2. It writes PowerPC assembly text, with the options the bench's images used: `hybrid`, `MONO_XSDK_AOT_INSTANCES=calls`
   and `MONO_XSDK_AOT_INSTANCE_DEPTH=3`.
3. The compile runs in xenia-edge by default. `-p:Adk360AotCompileOn=Devkit` runs it on a devkit instead.

### The xenia it compiles on

If you've set a xenia-edge with `adk360 configure --xenia <path>`, the images are compiled on that one. If you haven't,
the build downloads one, so a Release build needs no setup, on a PC or on a build server such as GitHub's
([Building on GitHub](github-actions.md)):

- It's one release of [xenia-edge](https://github.com/has207/xenia-edge) that each version of the kit names
  (`msbuild/Adk360.Build/XeniaDownload.cs`), not the latest, so a change in xenia-edge can't break a build. The file
  is checked against the SHA-256 the kit has for it.
- It's downloaded once, 18 MB on Windows, 33 MB on Linux and 25 MB on macOS, into `xenia/<release>` in the user's folder for the kit
  (`%LOCALAPPDATA%\Adk360`, `~/.local/share/Adk360`, `~/Library/Application Support/Adk360`). Its settings and caches stay there, apart from those of a xenia
  of your own. `dotnet run` and `adk360 run` don't use it: they need a xenia that's set.
- It runs without graphics, sound or controllers, so it needs no graphics card.
- It's for x64 Windows and Linux, and from 1.3.1 on for Macs with Apple silicon and macOS 15 or later. On another PC,
  compile on a devkit, or set a xenia-edge of your own if there's one for it.
- **On a Mac with 1.3.0 or earlier**, set xenia-edge's macOS build yourself: copy `Xenia-edge.app` out of the `.dmg`,
  then `adk360 configure --xenia <folder>/Xenia-edge.app/Contents/MacOS/Xenia-edge`. On an M1 with macOS 15.7 it
  compiled the ten default images in about 3 minutes, and ran the app (2026-12-27).
- **On Linux without a display** xenia still wants an X server, and the build starts Xvfb for it if it's installed:
  `sudo apt-get install xvfb` on Debian and Ubuntu.
- `-p:Adk360XeniaDownload=false` (`--no-xenia-download` with `adk360 aot`) turns the download off: with no xenia
  set, the app's image is then left to the console's first start, and a build with an AOT profile stops.

**Where the images go.** Each image becomes a title DLL beside the host, `<assembly>.ni.dll`, and the host is the
profile's `aot\host.xex`, which holds none ([Images in .ni.dll files](#images-in-nidll-files)). Nothing runs in WSL.
`-p:Adk360AotDll=false` (`-NoDll` with the scripts) assembles the images in WSL and links them with the host into the
package's `default.xex` instead.

**Native code nothing calls** (when the host is linked: `-p:Adk360AotDll=false`, or `-p:Adk360AotRelink=true`, which
is `-Relink` with the scripts and keeps the images in `.ni.dll` files; both need WSL and the runtime built from
source). The console loads `default.xex` at about 25 MB/s, so each megabyte the host loses is about 39 ms sooner in
`main`: Silverdash's host went from 20.7 MB to 18.6 MB and its load from 793 ms to 736 ms (devkit, 2026-12-24). The
host is linked against the xsdk checkout `tools\Config.ps1` names (`Xsdk`), as the profile's own was. Skia and HarfBuzz are linked into the XEX statically, with a table of their entry points
for the runtime's P/Invoke lookup, and every function in that table stays in the XEX. SkiaSharp declares a DllImport
for nearly all of Skia's C API, but an app calls only some of it. So `Aot-XboxApp.ps1` makes the tables from what the
package's assemblies can call: `Adk360.Build nativecalls` walks their IL from every method of the assemblies that
don't import the library (the app, Avalonia) and lists the entry points reached (`msbuild\Adk360.Build\NativeCalls.cs`).
For Silverdash that's 332 of Skia's 923 entry points and 35 of HarfBuzz's 510. Its loaded sections went from 40.6 MB
to 38.4 MB: HarfBuzz from 2.2 MB to 0.9, Skia from 8.2 MB to 8.0, because the core of Skia that any drawing uses stays.
An app that reaches an entry point in a way the walk can't see (reflection over SkiaSharp's own P/Invoke methods)
gets `EntryPointNotFoundException`. `-KeepNative` links every entry point, as the profile's own host does.

**The image cache.** Images are kept in `%LOCALAPPDATA%\Adk360\aot-images\<id>` (`~/.local/share/Adk360` on Linux;
`-ImageCache` for another folder; `adk360 aot-cache <profile>` prints it), named by each assembly's module version id
and a hash of those of the package's assemblies it references, directly or through others; the profile itself, which
may be a NuGet package's, isn't written. An image fits only the exact build of the assembly it was compiled from and of
every assembly its code reaches, and only the runtime that compiled it. (Until 2026-12-23 the name had only the
assembly's own id. A change to Adk360.Platform that left Adk360.Controls.dll byte for byte the same then kept
Adk360.Controls' old image, which Mono leaves unused once it sees another Adk360.Platform, saying so only in its AOT
trace: the whole assembly ran through the JIT, and Silverdash drew its hub 0.6 s later, 5.93 s against 5.32, with
128 KB more in the JIT pool and one more full collection before the first frame.) The id stands for that runtime: `profile.json`'s
`AotCompiler`, a hash of Mono's AOT runtime (the contents of `libmonosgen-2.0.a` in `-AotOut`) and CoreLib, which
`tools\New-RuntimeProfile.ps1 -Aot` records. The host's own code (`host.c`, xsdk) isn't in it: it changes
`compiler.xex` but not the images, so a profile made again after a change there keeps its images. (A profile made
before `AotCompiler` existed goes by `compiler.xex`'s hash.) So:
- CoreLib's and Avalonia's images are compiled once for each profile. For HelloApp's ten images that took about two
  minutes in xenia; CoreLib's, the largest at 132 MB of assembly text, took 32 s.
- After a change to the app, only the app's own image is compiled again.
- Making the profile again keeps the cache, unless the runtime itself (Mono or CoreLib) changed.

The AOT package runs like any other: copy the publish folder to the console, or `adk360 devkit <folder>`. The images make it much
larger: HelloApp's, in full, are 40 MB of `.ni.dll` files, or a 57 MB `default.xex` with `Adk360AotDll=false` (2026-12-09). On a devkit,
HelloApp built with the images linked in logged "AOT images linked in", and its JIT pool held 1024 KB at the end, against 4032 KB
without AOT; built with `.ni.dll` files, it loaded its 10 images in 123 ms in xenia.

## Compiled from a profile

By default an image holds every method of its assembly, and the generic instances the compiled code calls directly.
That makes a large XEX (Silverdash's twenty images: 99 MB, and the console reads all of it before `main`, about
1 s for each 23 MB), and it still leaves code to the JIT: instances over value types reached through a virtual call
or an interface (`ArrayPool<char>.Shared.Rent`, `StyledPropertyMetadata<bool>`), and runtime wrappers. In one start of
Silverdash, 7848 methods came from the images and 1156 went through the JIT.

An AOT profile lists the methods a run used. It's recorded by Mono's AOT profiler, which the kit's hosts have, while
you use the app. Recording one and putting it beside the project is all it takes: every build after that compiles from
it.

**Recording a profile**

1. **Build the app to record**, without AOT:

    ```sh
    dotnet build -c Release -p:Adk360Aot=false -p:Adk360AotRecordProfile=true
    ```

    `Adk360AotRecordProfile` adds a line to the package's `app.txt`
    (`env:XSDK_AOT_PROFILE=output=/game:/app.aotprofile,duration=150`): the profiler writes the methods run in the
    app's first 150 seconds to `app.aotprofile` beside `default.xex`. `-p:Adk360AotRecordSeconds=300` gives it longer.
2. **Run it and use it** the way its users would, every screen of it, within that time. On the console is best; in
   xenia-edge (`dotnet run -c Release` with the same properties) records too, and HelloApp's profile was written there
   on 2026-12-28.
3. **Copy `app.aotprofile` back**, from the app's folder on the console (or `bin/Release/xbox` after xenia), and put it
   beside the app's project file. Keep it with the app's source.
4. **Build as usual.** `dotnet build -c Release` now compiles from the profile, and the `ADK1001` warning is gone. The
   first such build compiles every image, the framework's too, which takes a few minutes; they're kept after.
5. **Optional, for the last tenth of a second: record once more on that AOT build**
   (`dotnet build -c Release -p:Adk360AotRecordProfile=true`, and run it the same way). Name the first profile
   `jit.aotprofile` and the new one `aot.aotprofile`, and merge the two into the one the build reads:
   `python tools/aotprofile.py merge app.aotprofile jit.aotprofile aot.aotprofile` (the script is in the kit's
   repository, [`tools/aotprofile.py`](../tools/aotprofile.py)).

   The second recording matters because the JIT inlines small methods into their callers, such as
   `Visual.get_VisualParent`, so the first profile never lists them. An AOT image doesn't inline a method from another
   assembly, so the AOT build calls them, and the JIT compiles them there. Recorded on the AOT build, the profiler
   lists them too, along with what the app's code has gained since.

   For Silverdash this took the methods compiled by the JIT during the start from 2243 to 198, mostly runtime
   wrappers, and the hub came up 0.05 s sooner (5.18–5.19 s against 5.22–5.29 s, both in one devkit session).
   `aotprofile.py stats A B` tells how many methods B lists that A doesn't.

An assembly the recorded run called nothing of gets no image at all (after 1.3.1; before, an image with no code in it,
still loaded at every start). It runs through the JIT if something of it is called after all, and the console doesn't
compile it at the first start: that's only for a build with no profile. HelloApp uses none of the controls that take
`SimpleTheme`'s templates, so its profile build has no `Avalonia.Themes.Simple` image: eleven images, where a build
without a profile has twelve (xenia-edge, 2026-12-28).

HelloApp, from a profile recorded over 12 seconds in xenia (2026-12-28): its eleven images are 6 MB instead of 42 MB,
and its package 53 MB instead of 87 MB. The first build from the profile took 89 s.

Take `-p:Adk360AotRecordProfile=true` off for the build you hand out: a recording app writes its profile at every run.

**What a profile build does differently**

An AOT build with `app.aotprofile` beside the project then compiles from it (`Aot-XboxApp.ps1 -Profile <file> -ProfileOnly`):
- each image gets only the methods the profile lists, and the generic instances it lists
  (`MONO_XSDK_AOT_PROFILE_INSTANCES=listed`; without it, every instance the compiled code calls is compiled too,
  which made Silverdash's XEX 37.4 MB instead of 29.3 and its hub 0.27 s later);
- the instances compiled code calls are not followed further (`MONO_XSDK_AOT_INSTANCE_DEPTH=0`): the profile
  already has those that ran;
- methods the run didn't use go through the JIT when first called.

`aot-assemblies.txt` beside the project, one assembly name a line, chooses the assemblies in place of the default
list. Listing every assembly in the package was slower: each image costs a little to load, more than the JIT takes
for the few methods an assembly like `System.Console` runs. Images compiled from a profile are cached apart from the
others, by a hash of the options and the profile.

Silverdash on the devkit (its `src/Silverdash360.Avalonia` has both files), launch to the first frame on screen:

| | `default.xex` | launch to first frame | JIT-compiled at the start |
|---|---|---|---|
| JIT | 23 MB | 18.4 s | everything |
| AOT, every method | 99 MB | about 8 s | 1156 methods |
| AOT from a profile | 43 MB | 5.1–5.3 s | about 160, mostly runtime-invoke wrappers |
| the same, listed instances only, 2026-12-08 | 29 MB | 4.35–4.40 s to the hub* | about 150 |

\* A later runtime (direct AOT calls, typeof folded, no unwind tables, a 2 MB JIT pool), and the console's output
off (640x480, no display), so its frames weren't waiting on the TV; same session as 4.62–4.64 s with every
instance compiled.

How it's timed: the devkit is rebooted, the title launched with XBDM's `magicboot`, and the time taken from the
launch to the app's "first frame presented" line on the debug channel (XBDM's own timestamps); polling the app's
debug server for the hub page with a frame presented agrees within 0.1 s. Silverlight's build has no frame count, so
its figure is when its debug server first answers with the hub page up. It answers 4.5 s after the launch.

Steady scrolling is the same with AOT as with the JIT (games 33 ms a frame; apps 19–20 ms with the JIT, 20.5 ms from
AOT). The first scroll after the start is where AOT counts: the JIT build's first pass over games averaged 149 ms a
frame, the AOT build's 67 ms.

**Record the profile again** when the app changes much. A method the profile doesn't name still works, through the
JIT, but a screen added since the profile was recorded starts as slowly as it would without AOT.

### Resolved ahead

Compiled code reaches classes, method tables, strings and the like through a table in its image, and the runtime
fills a method's entries the first time the method is called. At a start that is most of the work: on Silverdash's,
over half of the main thread's time went to it rather than to the app's code. So for an app built from a profile the
build also writes `ahead.txt` into the package, the assemblies with images in the order to go through them, and the
host starts a thread that fills the entries of their methods ahead of the calls, on a core of its own, while the app
starts. Static constructors still run at the first use, on the app's thread.

| Silverdash on the devkit, 2026-12-23 (640x480 output) | before | resolved ahead |
|---|---|---|
| `main` to the first frame, no debug server (3 launches each, in turn) | 3.49–3.66 s | 2.98–2.99 s |
| launch to the hub drawn, with the tests' debug server | 4.93–4.96 s | 4.66–4.76 s |
| memory available at the hub | 325.5 MB | 315.5 MB |
| memory available after a tour of the pages | 265.7 MB | 264.1 MB |

The thread goes through 14 000 methods in about 1.2 s. What it resolves the app would mostly have resolved by the end
of a tour, which is why the memory it takes at the hub is nearly all there after the tour either way. The order
counts: the thread and the app wait on each other's locks, so the build lists the app's own assembly first and
CoreLib last, which the app has been through itself by the time the thread would. The figures need the host of a
runtime profile made from xsdk's `adk` branch at f4c45a7 or later, whose locks try a few times before they wait:
without that the first frame came at 3.12 s.

An app built without a profile gets no `ahead.txt`: its images hold every method of their assemblies (HubApp's:
80 000), and resolving them all would load classes the app never uses. A line `env:XSDK_AOT_AHEAD=0` in the package's
`app.txt`, after the app's name, turns the thread off in a profile build.

## Images in .ni.dll files

By default an AOT build writes each image as a title DLL beside the host, `<assembly>.ni.dll` (`ni<n>.ni.dll` if the
name would pass 42 characters); `-NoDll` links the images into `default.xex` instead. It is how Silverlight's runtime
on the console used native images: a prebuilt `.ni.dll` beside each assembly, loaded at a fixed address with no
fixups.

`Adk360.Build nidll <base> <limit> <folder> <file>=<image.s>...` writes them, in C# on the PC with no assembler,
linker or Python. It reads the AOT compiler's PowerPC assembly text (only the forms it writes: data directives,
sections, labels, and the few instructions of its PLT and GOT), lays each image out from the base one after another
on 64 KB pages (read-only data, code with a `DllMain` that returns 1, data, bss, as `native\aot\aotdll.ld` does),
and writes the XEX title DLL with ordinal 1 the image's info symbol. `adk360 aot` places the framework's images first
from the host's end (or `-DllBase`) and the app's own last, so a rebuilt app moves no other while its pool stays the
same size, ending below 0x8C000000, and lists the files in `ni.txt`. The images skip the 64 KB at 0x84000000, where
xenia-edge runs no code, and the native DLLs beside `default.xex` (`adkmedia.dll` at 0x88000000, or where the build
moved it to: [media.md](media.md), "The DLL"); plugins' images do the same on the console. Until 0.2.1 they went from
0x89000000, which held only 48 MB. A host linked with no images reads `game:\ni.txt` before the runtime starts, loads each DLL and registers its image as it registers linked ones; a DLL that doesn't load is reported and
its assembly left to the JIT. The images need nothing of the host: each has no undefined symbols, and the JIT's calls
into them are indirect (no branch-reach limit). The host needs the runtime built with AOT=1, which a profile's
`package\default.xex` isn't: it is the profile's `aot\host.xex`, linked when the profile was made, its `.jit` pool grown to the app's size, and every Skia and
HarfBuzz entry point. So the build compiles its images in xenia (or on the devkit) and writes the DLLs in C#, with
no WSL; HelloApp built so (`dotnet publish -p:Adk360Aot=true`) ran on the devkit on 2026-12-09.
`-Relink` links the host in WSL instead, keeping only the entry points the package can call (about 2.2 MB less for
Silverdash); so do `-JitPool` with a profile made before 0.2.1, and a profile made before `aot\host.xex`.

`tools\Test-NiDll.ps1` checks nidll against GNU as, ld (`aotdll.ld`) and elf2xex.py (`native\aot\reference_nidll.sh`):
all 39 of Silverdash's cached images, from the profile and in full, are the same byte for byte; CoreLib's full image
(17 MB) takes nidll 14 s.

Silverdash's package on the devkit, 2026-12-09, the same assemblies throughout, hub drawn (launchtime). The first
four rows are one session, the last two another:

| | `default.xex` | images | hub drawn | JIT pool used |
|---|---|---|---|---|
| images linked in | 28.8 MB | - | 4.26–4.34 s | 1280 KB |
| all 20 images in one `aot.dll` (an earlier prototype) | 17.5 MB | 11.3 MB, loaded in 0.32 s | 4.33–4.46 s | 1280 KB |
| 19 framework images in `aot.dll`, the app's own to the JIT | 17.5 MB | 9.8 MB, loaded in 0.28 s | 5.02–5.18 s | 1856 KB |
| the same 19 compiled in full (every method, no profile), at 0x84000000 | 17.5 MB | 63 MB, loaded in 1.67 s | 7.47–7.51 s | over 2048 KB |
| images linked in | 28.8 MB | - | 4.27–4.48 s | 1280 KB |
| 20 `.ni.dll` files (nidll) | 17.5 MB | 20 files, loaded in 0.42 s | 4.36–4.62 s | 1280 KB |

So DLLs cost about 0.15 s against linking and use the images as fully. On a retail console (RGH, DashLaunch,
launched from Silverdash's `app.launch`), the 20 `.ni.dll` files loaded in 0.41 s at the same bases and the hub came
4.2 s after the launch; the app exited cleanly (status 0), and then the console hung on the way back to the
dashboard (not investigated; no other run was tried there).

What shipping framework images with a release would take:

- Framework images shared by every app have to be compiled without the app's profile, and compiled in full they
  don't pay: Silverdash's 19 framework assemblies make 391 MB of assembly text and a 63 MB DLL (48.5 MB of code),
  too large for 0x89000000 (it went at 0x84000000, below adkmedia.dll), loaded in 1.67 s. The hub came 2.4 s later
  than with the profile's images, and the app's code still overflowed the 2 MB JIT pool ("has no room"): a full
  image has the generic instances its own code calls, not those the app's profile adds. Two of three runs hung the
  devkit after the hub (not investigated; the full pool is the suspect). Images from a profile of the kind of app
  the ADK makes (its samples, merged with tools\aotprofile.py) are the candidate for a release.
- An image fits only the assembly build it was compiled from (its module version id): shipped images serve only the
  release's own CoreLib, libraries, Avalonia and SkiaSharp. A mismatched image is left out and the JIT takes over.
- The host is linked against the AOT runtime, once, as the profile's `aot\host.xex`, so Skia's entry points aren't
  trimmed per app (2.2 MB) unless the app is built with `-Relink`. A release's profile could ship it as it is.
- The AOT compiler is the console runtime's own (in xenia, or on a devkit with `-CompileOn Devkit`); what follows it
  is on the PC, and on the console itself for a plugin (below).

### Read ahead, and compressed images

Both are after 1.3.1.

**Read ahead.** The console loads one image at a time, and for each it reads the file and only then checks its
pages, so the drive waits while pages are checked and the processor while the drive reads. The host therefore reads
the next image's file on one thread while the console loads the one before from memory on another. It holds two
files in memory at most and gives each back as its image is loaded; an image the main thread is waiting for is
loaded straight from its file. A console whose kernel has no load from memory loads from the files, as before, and
so does a package with a file `ni-file.txt` beside `default.xex`. The retail firmware has it, as the devkit's does.

**Compressed images.** `<Adk360AotCompress>lzx</Adk360AotCompress>` compresses the package's `.ni.dll` files as
XEXs (LZX, the compression the console's loader reads): a quarter of their size, so less to read and more for the
console to do. It pays on a slow drive and costs on a fast one. The default, `lz4`, packs them to a third for the
host to unpack, which gains on both ([One file](#one-file), below); `lzx` is for the smallest package. A number from 1 to 100 in place of `lzx` compresses that share of the images' bytes, the
largest images first (`35` is CoreLib's alone in the table below); that came out between the two on both drives,
and best on neither.

The build compresses the package's copies last, with an encoder of its own (`Lzx.cs`, `XexCompress.cs`: no other
tool is needed, on any host). It weighs each place's matches by the bits they cost, and makes the same size as
xextool does of the same images, to within half a percent; it adds about 4 s to FormApp's build. Each compressed image is
decoded again and checked against the one it came from, so an image the console couldn't load fails the build
instead. The images kept on the PC and the ones that come with the kit stay as they are, and an image the console
compiles on its first start isn't compressed. `adk360 compress <dll> <out>` does one file. A build that links the
host for the app (`Adk360AotRelink`, or `Adk360AotDll` set to `false`) doesn't compress.

FormApp's 12 images (whole assemblies, 43.7 MB of files, the package folder 87 MB) on the devkit, 2026-12-28, three
starts of each, all 12 images loaded in every one. The first row of each drive is 1.3.1's host, measured earlier
the same day:

| | image files | images loaded in | first frame after `main` |
|---|---|---|---|
| SATA SSD, as in 1.3.1 | 43.7 MB | 1.51 s | 5.28–5.29 s |
| SATA SSD, read ahead | 43.7 MB | 1.45–1.48 s | 5.25–5.41 s |
| SATA SSD, read ahead, `35` | 30.8 MB | 1.66–1.67 s | 5.46–5.47 s |
| SATA SSD, read ahead, `60` | 22.9 MB | 1.82–1.83 s | 5.61–5.62 s |
| SATA SSD, read ahead, `lzx` | 10.5 MB | 2.10 s | 5.88–5.89 s |
| USB drive, as in 1.3.1 | 43.7 MB | 4.60–4.64 s | 9.4–9.9 s |
| USB drive, read ahead | 43.7 MB | 3.90–3.92 s | 9.1–9.9 s |
| USB drive, read ahead, `35` | 30.8 MB | 3.39–3.44 s | 8.9–9.3 s |
| USB drive, read ahead, `60` | 22.9 MB | 2.87–2.88 s | 8.4–9.2 s |
| USB drive, read ahead, `lzx` | 10.5 MB | 2.96–3.02 s | 7.8–8.2 s |

From the SSD the files are read in 0.6 s and the console's own work on them takes 1.2 s, 2.0 s compressed, which
no thread of ours shortens: reading ahead gains little there and compression loses 0.6 s. From the USB drive the
plain files take 3.6 s to read and the compressed ones under a second. With `60` the images are in soonest there,
the drive and the console each busy about as long, but the first frame comes soonest with all of them compressed:
the app reads its assemblies from the same drive, and has it sooner. In xenia reading a file is slower than
loading it, so an app's images are in about 1.4 s later than before there (they still load while the app starts).

**Native DLLs and the host.** The setting compresses the package's native DLLs as well (`adkmedia.dll`, 11.0 MB
in 4.6 MB, and an app's own), which load the same way at the app's first use of them. `default.xex` it leaves
alone: compressed by hand (`adk360 compress`, 20.7 MB in 8.5 MB) the app's `main` came 0.6 s later from the SSD and
no sooner from the USB drive than its start varies there (20.3–21.3 s after the restart either way).

VideoApp (12 images, `adkmedia.dll`) on the same console with its retail firmware, started from Silverdash, and
on the devkit, 2026-12-28, three starts of each, all 12 images loaded in every one. Compressed is `lzx`: the
images and the DLL.

| | images loaded in | `adkmedia.dll` loaded in | first frame after `main` |
|---|---|---|---|
| retail, SATA SSD, as in 1.3.1 | 1.67–1.69 s | 0.38–0.39 s | 4.04–4.10 s |
| retail, SATA SSD, read ahead | 1.44–1.63 s | 0.39 s | 3.82–4.09 s |
| retail, SATA SSD, read ahead, compressed | 2.08 s | 0.62 s | 4.47–4.53 s |
| retail, USB drive, as in 1.3.1 | 4.53–4.54 s | 1.36–1.37 s | 8.27–8.29 s |
| retail, USB drive, read ahead | 3.75–3.88 s | 1.37 s | 8.15–8.17 s |
| retail, USB drive, read ahead, compressed | 2.69–2.88 s | 1.02–1.22 s | 6.80–6.81 s |
| devkit, SATA SSD, read ahead | 1.54–1.55 s | 0.40 s | 3.98–4.10 s |
| devkit, SATA SSD, read ahead, compressed | 2.11 s | 0.62 s | 4.55–4.56 s |
| devkit, USB drive, read ahead | 3.79–3.90 s | 1.37–1.59 s | 8.2–8.5 s |
| devkit, USB drive, read ahead, compressed | 2.69–2.91 s | 1.03–1.24 s | 6.8–7.0 s |

So the retail firmware has the load from memory and behaves as the devkit does: all 24 starts there ran VideoApp's
21 checks and went back to the dashboard, and the 18 that could read their images ahead did.

### One file

*After 1.3.1.* An AOT build puts what every app has alike into `default.xex`, after the XEX itself, each file
packed with LZ4: the runtime's libraries, Avalonia's and the kit's assemblies, their AOT images, and the host. The
app's own assemblies and their images stay in files beside it, with those of its project references and NuGet
packages. FormApp's 106 files become 11, and its package 36 MB where it was 87 MB. `Adk360SingleFile` says which:

| `Adk360SingleFile` | in `default.xex` | beside it |
|---|---|---|
| `runtime` (an AOT build's default) | the runtime's and the kit's assemblies and images, the host | the app's assemblies and images |
| `true` | every assembly and image, the host | none of them |
| `store` | every assembly and image, as they are | none of them |
| `false` | nothing | all of them |

**How it's read.** The console's loader reads a XEX by the sizes in its headers, so what follows it costs the start
nothing: with 70 MB after it the devkit reached `main` at the same time from its SSD (19.56 s both ways) and within
the spread from a USB drive (20.9–21.1 s against 20.8 s). The host finds the bundle by the 32 bytes at the end of
its own file, gives the runtime each assembly from it as the assembly is asked for, and reads the images from it
ahead of their loads as it reads their files, unpacking each as it comes.

**The host goes in too.** The console reads the whole of a title's XEX before any of it runs, and 20 MB of it is
the host, which packs to half. So the XEX the console starts is a stub of 20 KB with the app's title and icon; it
unpacks the host from the bundle, has the kernel load it from memory, as the host has it load the images, and
calls it. The host is linked for the address after the stub's, and its JIT pool, the native DLLs and the images are
laid out around it as around any host. A stub that can't load the host writes why to `stub.log` beside the app.

**Why LZ4**, when the images can be compressed as XEXs (`Adk360AotCompress=lzx`): the console's loader unpacks a
compressed XEX itself, one image at a time and with its loader lock held, at about 55 MB a second, which costs more
than a fast drive saves. The host's LZ4 decoder writes 400 MB a second on one of the console's threads (it copies
with VMX and clears each cache line it is about to fill instead of reading it), runs on the reader's thread before
the loader is asked, and gives the loader a plain image: FormApp's 66 MB unpack in 0.14–0.17 s. LZ4 packs the
images to a third where LZX packs them to a quarter.

**The images that stay in files are packed the same way** (`Adk360AotCompress`, `lz4` by default): the app's own
image, and with `Adk360SingleFile=false` all of them, 43.7 MB in 14.6 MB for FormApp. Assemblies in files are
never packed: they are what the app's code, an updater and the console's compiler read. `false` leaves the images
plain, and `lzx` compresses them as XEXs instead ([above](#read-ahead-and-compressed-images)).

**What stays beside `default.xex`** whatever the setting: the lists (`app.txt`, `ni.txt`, `names.txt`,
`files.txt`), native DLLs (`adkmedia.dll`, which a user may replace), satellite assemblies in culture folders, and
everything the app opens by its path. With `runtime` also every assembly that isn't the runtime's or the kit's:
the app's, a plugin's, one a target of the project copies in. So an update replaces the app's few files, a plugin
dropped beside the app loads, and its image is compiled on the console and loaded as before
([Compiling on the console](#compiling-on-the-console)): `tests\PluginCheck` does that through the stub, on the
devkit and the retail firmware. An assembly whose image the build left to the console's first start
(`aot-pending.txt`) stays in its file too, whichever setting.

**The bundle's file goes before a file of its name beside it.** A build copied over an older one's files leaves
that one's hundred assemblies there; the host says how many it passed over and uses its own (FormApp over its
1.3.1-style package in xenia-edge: 95 passed over, 31 of 31). To replace one of the runtime's assemblies, build
with `Adk360SingleFile=false`.

**From an AOT profile** (`app.aotprofile`) the kit's images aren't used and every image is compiled from the
profile, the runtime's too; those go into `default.xex` in the kit's images' place. FormApp from a profile of 18
seconds: a package of 25 MB, `default.xex` 23.8 MB of it, its 12 images 8.6 MB.

**When it doesn't apply.** A build with `Adk360Aot=false`, which runs through the JIT, keeps its files; so does a
build that links the images into the host (`Adk360AotDll=false`, `Adk360AotRelink`). A runtime profile whose host reads no bundle
(1.3.1's) leaves the package in its files, and one without the stub (`aot\stub.xex`, `aot\host-module.xex`)
leaves the host as it is in front of the bundle; the build says so either way. With `true` or `store`, code that
looks for an assembly's file (`File.Exists` on a `.dll` beside the app) finds none; with `runtime` that holds for
the runtime's own files alone.

FormApp from the same console's SSD and a slow USB drive, three starts of each, 2026-12-28, every one passing. On the
devkit, from the restart to the first frame; on the retail firmware, started from Silverdash, from `main` to the
first frame (what comes before `main` can't be timed there, which flatters the rows whose `default.xex` is
larger). Files are `Adk360SingleFile=false`; LZX is `Adk360AotCompress=lzx`; linked is `Adk360AotDll=false` with
its assemblies after the XEX.

| | devkit, SSD | devkit, USB | retail, SSD | retail, USB |
|---|---|---|---|---|
| files, images plain | 24.74–24.85 s | 30.3–30.5 s | 5.44–5.61 s | 9.1–9.6 s |
| files, images LZX | 25.40–25.41 s | 29.0–30.8 s | 5.81–5.87 s | 8.4 s |
| files, images LZ4 | 24.66–24.72 s | 28.0–28.7 s | 5.03–5.05 s | 7.7 s |
| `store` | 24.78–24.85 s | 30.8–31.4 s | 5.32–5.40 s | 9.4–9.9 s |
| `true`, the host as it is | 24.65–24.71 s | 27.7–29.7 s | 5.15–5.34 s | 7.0–8.6 s |
| `true` | 24.69–24.76 s | 27.6–27.8 s | 5.07–5.09 s | 7.5–8.6 s |
| `runtime`, the default | 24.78–24.87 s | 27.7–28.2 s | 5.16–5.19 s | 7.3–8.4 s |
| linked | 24.68–24.77 s | 30.6–31.1 s | 4.10–4.25 s | 5.9 s |

So packing with LZ4 is what gains, in files or in one: 0.1–0.2 s on the SSD, where LZX loses 0.6 s, and 2 to 2.7 s
on the USB drive. With the host packed too the start from the USB drive is the soonest and the steadiest. Stored,
one file starts as its files do. The linked host's first frame comes sooner after `main` and its `main` as much
later (1.0 s from the SSD, 3.5 s from the USB drive on the devkit), the console having 57 MB of XEX to load first,
none of it packed.

## Compiling on the console

The app's own images, when its build left them to the console, need no code: `XboxApp.Run` compiles them
([When the PC can't compile](#when-the-pc-cant-compile-the-consoles-first-start)). This section is about the assemblies
an app gets later.

An app can compile the native image of an assembly it gets after it was built, such as a downloaded plugin, on the
console itself, and load it before the assembly loads. Mono's AOT compiler is part of the runtime, so the title's own
host compiles, and `NiDll.cs`, the same C# as the PC's nidll, writes the `.ni.dll`. The app references
`library\Adk360.NativeImages` and is built with `-Aot`, not `-NoDll` (its host has the compiler and loads `.ni.dll`
images):

```csharp
List<string> missing = plugins.Where(p => !NativeImages.Load(p)).ToList(); // before the assemblies load
if (missing.Count > 0)
    NativeImages.CompileAndRestart(missing, "Compiling plugins");          // or run them through the JIT this time
```

- **`CompileAndRestart`** takes one name or a list. It writes `game:\aot\job.txt`, an `app.txt` for the compiler
  (`--aot=static,asmonly,hybrid` with the app's own images' options, then the assemblies, `game:\<name>.dll` each), and
  starts the title again. The host (dotnet-runtime-xenon `tests/host.c`) runs the job in place of the app: one start of
  the title and one run of the compiler, whatever the number of assemblies. However the run ends, the compiler's own
  `exit(1)` included, xsdk's `xsdk_launch_at_exit` starts the title again as the app.
- **One that fails** doesn't stop the others: what can't be opened or compiled is left out, and one whose compile ends
  the title costs one more start, which goes on with those after it. The compiler's output goes to `aot\job.log` and
  `aot\job.err` (`NativeImages.LastCompileLog`), not `default.log`. An app should count its tries, so that an assembly that
  never compiles doesn't restart it for ever.
- **`Load`** turns `aot\<name>.s` into `aot\<name>.ni.dll` on the app's next start, at the first address from 0x89000000
  clear of the app's images (`ni.txt` gives each one's range) and the other plugins' (`aot\images.txt`), below
  0x8C000000, then loads and registers it (the host's `xsdk_host_ni_load`; Mono takes an image registered while it
  runs). It never throws: false leaves the assembly to the JIT.
- **What an image fits.** `aot\<name>.hash` keeps the SHA-1 of the assembly file and of what it was compiled against: the
  package's `mvids.txt` (the compiler's id, and the name and module version id of every assembly in it, which the build
  writes) with the running CoreLib's and app's own ids. `Load` says no when any of it has changed, so a new version of
  the app compiles its plugins again. Mono leaves out an image whose references changed too, but only its log says so.
- **Broken files.** Each is written under another name and renamed once it's whole, and `Load` checks that the compiler's
  output runs to its last line and that the image is as long as it was written. An image that's lost or that the console
  refuses is written again from the `.s`; when that's broken as well, all of the assembly's image files go, and `Load`
  returns false.
- **`Remove(name)`** deletes an assembly's image files and frees its addresses, for a plugin that's taken off.
  **`Prune(names)`** does so for all but the names given, and forgets images whose files are gone.
- **`MissingAppImages`** names the app's own images (`ni.txt`) that didn't load at the start. One compiled from another
  build of its assembly loads and isn't named: Mono leaves it out later, and only its log says so.

**The screen while it compiles** has "Compiling, please wait" under the app's splash image (or on black), for at least
2 s, as a compile from the PC does (below). `CompileAndRestart`'s `message` replaces the text: one line of at most 58
characters of printable ASCII, as the host draws it with a small font of its own. A longer one is cut, and one with any
other character shows the English text. An app in another language draws the text itself and hands it over as a picture:

```csharp
// bitmap: an SKBitmap with the text, such as 600x60
NativeImages.CompileScreen = NativeImages.PackCompileScreen(
    MemoryMarshal.Cast<SKColor, uint>(bitmap.Pixels), bitmap.Width, bitmap.Height);
NativeImages.CompileAndRestart(missing);
```

`CompileScreen` is the picture's file, `game:\aot\compile.raw`, in `splash.raw`'s format: the width and the height, 32 bits
each, big-endian, at most 1280x720, then each pixel as 0x00RRGGBB, big-endian, row by row. It's drawn as it is, centred
low on the screen where the text would be, on a darkened box 16 pixels wider all round and with no counting dots; one of
1280x720 is the whole screen. (The several-at-once compile, the message and the picture are from 2026-12-16, and haven't
run on a console yet.)

`tests\NativeImagesCheck` checks the files, ranges and broken images on the PC, and `tests\PluginCheck` the whole chain
on the console: its first run compiles `PluginCheck.Plugin` and the title starts again, the second
loads its image (`Mono: AOT: PluginCheck.Plugin's PLT`) and runs it. 2026-12-09:

| | the compile | the chain, launch to the plugin's answer | `Load` (writing the DLL) | the plugin |
|---|---|---|---|---|
| devkit | 24 of 24 methods, 0.13 s | within the 40 s run | 0.6 s | from its image, PASS |
| retail (RGH, launched from Silverdash) | 24 of 24 methods, 0.12 s | 25 s, back on the dashboard after | 0.6 s | from its image, PASS |

Nearly all of the time is the title starting three times. The console's `.ni.dll` is byte for byte what the PC's
nidll writes from the same `.s` at the same base. Both consoles loaded an image the console itself wrote, unconverted,
and every image of the app's from 0x89000000 to 0x8A440000. xenia doesn't follow a title's launch of itself, so
there each run is started by hand (`tools\Test-XboxApp.ps1` three times).
