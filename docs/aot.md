# Ahead of time

An app's code normally runs through the runtime's JIT: each method is compiled the first time it's called. Compiled
ahead of time (AOT), the methods come already compiled, as images linked into the app's `default.xex`.

**When AOT helps:**
- **Start-up is faster.** It also takes fewer hitches the first time each screen or animation runs. On a devkit,
  dotnet-runtime-xenon's Avalonia bench drew its first scene's first frame in 1.5 s instead of 4 s.
- **The JIT's pool stays small**, since less code is compiled while the app runs.

**Where it doesn't help yet:**
- Once an app is running, AOT code is about as fast as the JIT's. On a devkit the Avalonia bench's managed work was a
  little slower with AOT.
- The details are in dotnet-runtime-xenon's `src/mono/xsdk/CONSOLE.md`, under "Ahead of time" and "Against
  Silverlight and XboxNGen".

## Making a profile ready for AOT

AOT needs the runtime built with Mono's AOT compiler, as well as the plain runtime:

```sh
AOT=1 XSDK=~/xsdk bash src/mono/xsdk/build.sh
```

Run that in WSL, in the dotnet-runtime-xenon checkout. It builds into `~/build/dotnet-xenon-mono-aot`.

Then make the profile with `-Aot`:

```powershell
.\tools\New-RuntimeProfile.ps1 -Aot
```

This adds `aot\compiler.xex`, a host that compiles assemblies instead of running them, and `aot\images`, where the
compiled images are kept.

## Building an app ahead of time

```powershell
.\tools\Build-XboxApp.ps1 -Project samples\ui\HelloApp\HelloApp.csproj -Aot
```

This builds the package as usual, then runs `tools\Aot-XboxApp.ps1` on it.

**Which assemblies get images.** By default:
- the app's own assembly;
- `Adk360.Platform` and `Adk360.Controls`;
- `Avalonia.Base`, `Avalonia.Controls`, `Avalonia.Skia` and `SkiaSharp`;
- `System.Private.CoreLib`, `System.Linq` and `System.Collections`.

To choose others, run `Aot-XboxApp.ps1 -Assemblies` yourself. Assemblies without an image still run through the JIT.
`aot.txt` in the package lists the ones that have images.

**Compiling the images.** Mono's AOT compiler is part of the runtime, so it compiles on the console's own terms:
1. The profile's `compiler.xex` runs over a copy of the package, once for each assembly that has no image yet.
2. It writes PowerPC assembly text, with the options the bench's images used: `hybrid`, `MONO_XSDK_AOT_INSTANCES=calls`
   and `MONO_XSDK_AOT_INSTANCE_DEPTH=3`.
3. The compile runs in xenia-edge by default. `-CompileOn Devkit` runs it on a devkit instead.

**Linking.** The images are assembled in WSL and linked with the host into the package's `default.xex`.

**The image cache.** Images are kept in the profile's `aot\images`, named by each assembly's module version id. An
image fits only the exact build of the assembly it was compiled from, and only the runtime that compiled it. So:
- CoreLib's and Avalonia's images are compiled once for each profile. For HelloApp's ten images that took about two
  minutes in xenia; CoreLib's, the largest at 132 MB of assembly text, took 32 s.
- After a change to the app, only the app's own image is compiled again.
- Making the profile again starts the cache afresh.

The AOT package runs like any other: copy it to the console, or use `tools\Run-OnDevkit.ps1`. Its `default.xex` is
much larger (HelloApp's is 66 MB). On a devkit, HelloApp built this way logged "AOT images linked in", and its JIT
pool held 1024 KB at the end, against 4032 KB without AOT.

## Compiled from a profile

By default an image holds every method of its assembly, and the generic instances the compiled code calls directly.
That makes a large XEX (Silverdash's twenty images: 99 MB, which the console takes about 3 s to load), and it still
leaves code to the JIT: instances over value types reached through a virtual call or an interface
(`ArrayPool<char>.Shared.Rent`, `StyledPropertyMetadata<bool>`), and the P/Invoke and icall wrappers. In one start of
Silverdash, 7848 methods came from the images and 1156 went through the JIT.

An AOT profile fixes both. It lists the methods a run used, and is recorded on the console by Mono's AOT profiler,
which the runtime profile's host links in:

1. Build the app as usual (JIT) and put this line in its package's `app.txt`, after the app's name:
   `env:XSDK_AOT_PROFILE=output=/game:/app.aotprofile,duration=150`. The profiler then writes the methods run in the
   first 150 seconds to `app.aotprofile` beside `default.xex`.
2. Run it on the console and use the app the way its users would, every screen of it, within that time.
3. Copy `app.aotprofile` back and put it beside the app's project.

`Build-XboxApp.ps1 -Aot` then passes it to `Aot-XboxApp.ps1 -Profile <file> -ProfileOnly`:
- each image gets only the methods the profile lists, with the instances it lists;
- methods the run didn't use go through the JIT when they're first called.

`aot-assemblies.txt` beside the project, one assembly name a line, chooses the assemblies in place of the default
list. Images compiled from a profile are cached apart from the others, by a hash of the options and the profile.

Silverdash on the devkit (its `src/Silverdash360.Avalonia` has both files):

| | JIT | AOT, every method | AOT from a profile |
|---|---|---|---|
| `default.xex` | 23 MB | 99 MB | 51 MB |
| launch to the hub on screen | about 16 s | 8.2–8.4 s | 5.8–6.3 s |
| the host's `main` to the first frame presented | 17 s | 5.5 s | 4.4 s |

Silverlight's NGen build of Silverdash shows its hub 5.6 s after the launch. Steady scrolling is the same either way
(games 33 ms a frame; apps 19–20 ms with the JIT, 20.5 ms from AOT). The first scroll after the start is where AOT
counts: the JIT build's first pass over games averaged 149 ms a frame, the AOT build's 67 ms.

**Record the profile again** when the app changes much. A method the profile doesn't name still works, through the
JIT, but a screen added since the profile was recorded starts as slowly as it would without AOT.
