# Building from source

A release ([Getting started](getting-started.md)) has the runtime built already, which is all an app compiled with
the JIT needs. Build the runtime from source to:
- compile apps ahead of time ([Ahead of time](aot.md)): each AOT app is linked with the runtime in WSL;
- change the runtime, Skia, vulkan4xenon or the kit's native platform (`native\`);
- build `adkmedia.dll` ([Media playback](media.md));
- make a release.

These steps take a clean Windows 10 or 11 PC to a runtime profile. The native side builds in WSL, and the managed side
on Windows. Each repository's own docs go further; the steps below are the ones the kit needs, in order. Paths in WSL
are the ones the kit's tools look in by default.

## 1. Windows

Install the following:
- [Git for Windows](https://git-scm.com/download/win);
- the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (`winget install Microsoft.DotNet.SDK.10`);
- WSL with Ubuntu 24.04. In an administrator PowerShell, run `wsl --install -d Ubuntu-24.04`, restart when asked,
  and then make the Linux user when Ubuntu first starts.

Let PowerShell run the kit's scripts: `Set-ExecutionPolicy -Scope CurrentUser RemoteSigned`.

## 2. Packages in WSL

In Ubuntu:

```sh
sudo apt update
sudo apt install build-essential bison flex texinfo libgmp-dev libmpfr-dev libmpc-dev curl xz-utils patch python3 \
  cmake ninja-build git
```

## 3. xsdk and its GCC

Use the `adk` branch of [jessenic/xsdk](https://github.com/jessenic/xsdk/tree/adk). It is
[xenosworks/xsdk](https://github.com/xenosworks/xsdk)'s `main` with the pull requests the kit needs merged in, until
they land there. These include xost's fixes for Skia's shaders, title DLLs, the app's own splash image and XAM's
notifications over it, sockets on a devkit, libm in registers, 1080p output and texture uploads.

```sh
git clone -b adk https://github.com/jessenic/xsdk.git ~/xsdk
~/xsdk/tools/toolchain/build.sh          # GCC 15, binutils and newlib for the console, into ~/xsdk-gcc
make -C ~/xsdk                           # libxsdk.a, elf2xex and xost
```

The toolchain build downloads its sources and checks their hashes. It takes the longest of all these steps.

## 4. vulkan4xenon

Use the `adk` branch of [jessenic/vulkan4xenon](https://github.com/jessenic/vulkan4xenon/tree/adk), for the same
reason as xsdk's.

```sh
git clone -b adk https://github.com/jessenic/vulkan4xenon.git ~/build/vulkan4xenon
make -C ~/build/vulkan4xenon XSDK=$HOME/xsdk
```

## 5. Skia

Use [Digiex/skia-xenon](https://github.com/Digiex/skia-xenon), branch `xenon`. Its externals (FreeType, HarfBuzz,
libpng and the others) come from `git-sync-deps`. The kit needs the GPU build:

```sh
git clone -b xenon https://github.com/Digiex/skia-xenon.git ~/build/skia-xenon
cd ~/build/skia-xenon && python3 tools/git-sync-deps
SKIA_GPU=vulkan XSDK=$HOME/xsdk ~/build/skia-xenon/xsdk/build_skia.sh ~/build/skia-xsdk-vk
```

A Skia built without `SKIA_GPU=vulkan` links, but apps then stop at `GRContext.CreateVulkan failed`.

## 6. The runtime

Clone [Digiex/dotnet-runtime-xenon](https://github.com/Digiex/dotnet-runtime-xenon) (branch `xenon`) on Windows,
with Windows git:

```powershell
git clone -b xenon https://github.com/Digiex/dotnet-runtime-xenon.git C:\src\dotnet-runtime-xenon
```

Then, in WSL, build OpenSSL for .NET's hashing and TLS, and then the runtime. Release 0.2.0 has OpenSSL 3.5.10
([openssl.org](https://www.openssl.org/source/) has its other releases).

```sh
curl -L https://github.com/openssl/openssl/releases/download/openssl-3.5.10/openssl-3.5.10.tar.gz | tar -xz -C ~/build
cd /mnt/c/src/dotnet-runtime-xenon
bash src/mono/xsdk/build_openssl.sh ~/build/openssl-3.5.10     # ~/build/openssl-xsdk
XSDK=~/xsdk bash src/mono/xsdk/build.sh                          # ~/build/dotnet-xenon-mono
AOT=1 XSDK=~/xsdk bash src/mono/xsdk/build.sh                    # ~/build/dotnet-xenon-mono-aot, for AOT apps
```

The runtime's own `src/mono/xsdk/BUILDING.md` describes these scripts and their options.

## 7. The kit and its runtime profile

Clone the kit and tell its tools where the runtime and xsdk are:

```powershell
git clone https://github.com/Digiex/Xbox360ADK.git C:\src\Xbox360ADK
cd C:\src\Xbox360ADK
.\tools\Configure.ps1 -Runtime C:\src\dotnet-runtime-xenon -Xsdk ~/xsdk -WslDistro Ubuntu-24.04
.\tools\New-RuntimeProfile.ps1 -Aot
```

`New-RuntimeProfile.ps1` makes `runtime\xenon`. It builds CoreLib and the whole framework, every library and facade
of a stock .NET 10 install, for the console, with the runtime's own SDK (`dotnet.cmd` fetches it into the checkout).
The first time takes a few minutes; after that only what changed is built. It then links the host, `default.xex`, in
WSL. An app's package takes only the libraries the app uses.
- **`-Aot`:** also links the AOT compiler (`aot\compiler.xex`) from the step 6 AOT build. Leave it out if you won't
  compile apps ahead of time.
- **When to run it again:** after rebuilding the runtime, Skia, vulkan4xenon or xsdk, or after changing `native\`.

`runtime\xenon\profile.json` records what the profile was made from: the runtime's commit, xsdk's, Skia's,
vulkan4xenon's and OpenSSL's version.

Build HelloApp as [Getting started](getting-started.md) does, with `-Aot` added to compile it ahead of time.

## 8. Media playback

`adkmedia.dll` is FFmpeg built for the console and the kit's player, linked as a DLL:

```sh
git clone -b xenon https://github.com/Digiex/FFmpeg-xenon.git ~/build/ffmpeg-xenon
XSDK=~/xsdk ~/build/ffmpeg-xenon/xsdk/build_ffmpeg.sh       # ~/build/ffmpeg-xsdk
```

```powershell
.\tools\Build-MediaDll.ps1                                  # runtime\media
```

[Media playback](media.md) has more, including what FFmpeg's licence asks of an app that ships it.

## Making a release

A release is the kit at a commit, plus a runtime profile and `adkmedia.dll`. The docs and examples name the version
(`mkdocs.yml`'s `extra.release`, the project files' `Adk360.Sdk/<version>`, the zip's download URL):
`python tools/set_version.py <version>` changes them all, and `New-Release.ps1` stops until that's committed.

```powershell
python tools/set_version.py 1.0.1   # then commit
.\tools\New-RuntimeProfile.ps1 -Name release
.\tools\New-Release.ps1 -Version 1.0.1
```

`dist\` then holds two zips and their SHA-256 files:
- `Xbox360ADK-<version>.zip`: the kit, with `runtime\xenon`, `runtime\media` and `runtime\licenses` (the license
  texts, copied from the sources' checkouts);
- `Xbox360ADK-runtime-<version>.zip`: `runtime\` alone, for a clone of the same commit.

`New-Release.ps1` stops in two cases:
- the kit has uncommitted changes, the profile wasn't made from the runtime checkout's current commit, or
  `adkmedia.dll` is older than the last change to `native\media`;
- a source the profile was built from isn't pushed to a remote branch. It writes each source's published commit into
  the release's `profile.json`.
