<#
.SYNOPSIS
Makes the runtime profile apps are packaged with (runtime\<Name>, xenon by default) from a built dotnet-runtime-xenon:
the host XEX, CoreLib, and the console's builds of the framework libraries.

.DESCRIPTION
The profile has two folders:
  package\    what every app's package starts from: default.xex (the host: .NET 10's Mono runtime, Skia,
              vulkan4xenon and the ADK's native platform, linked through xsdk) and System.Private.CoreLib.dll;
  libraries\  the framework's libraries built for the console (linux-ppc), from which a build takes the ones the app
              uses (msbuild\Adk360.Build).
and profile.json, which says what it was made from.

The host is linked in WSL with the runtime's src/mono/xsdk/link_check.sh (TITLE=host.c, SKIA=1, V4X=1, CRYPTO=1 for .NET's
hashing and TLS over the OpenSSL the runtime's build.sh built, and the kit's
native\ as NATIVE with NATIVE_REGISTER=adk_native_register), as its BUILDING.md describes, against the runtime
build.sh last built, the Skia that skia-xenon's xsdk/build_skia.sh built for the GPU (SKIA_GPU=vulkan, -SkiaOut) and
xsdk as last built (its make), which must have
xost's fixes for Skia's shaders (xenosworks/xsdk#8). -HostXex takes a XEX linked already instead.

CoreLib and the framework libraries are built first, with the runtime's own SDK, for the console (linux-ppc, Mono):
src\libraries\sfx-src.proj, the whole shared framework, CoreLib, every library and the facades (mscorlib, netstandard),
as a stock .NET 10 install has them. The first build takes a few minutes; after that only what changed is built.
The libraries come from the runtime pack folder that build writes (artifacts\bin\microsoft.netcore.app.runtime.linux-ppc).

-Aot readies the profile for apps compiled ahead of time (tools\Aot-XboxApp.ps1): it links aot\compiler.xex, the
host over the runtime built with Mono's AOT compiler (build.sh's AOT=1, -AotOut), which compiles assemblies to
images on the console's own terms, and aot\host.xex, the host over that runtime with no images, which an app whose
images are .ni.dll files runs as it is (Aot-XboxApp.ps1 by default, with no WSL). The images are kept in
%LOCALAPPDATA%\Adk360\aot-images, by profile.json's AotCompiler (a hash of Mono's AOT runtime and CoreLib, not of the
host's own code): an image fits only the runtime that compiled it and the build of the assembly it came from.

-JitAvoid84 moves the host's JIT pool past 0x84000000, where Xenia can't run JIT code (link_check.sh's JIT_AVOID_84),
for a host large enough that the pool holds that address. Media playback isn't in the host: it's adkmedia.dll, which
an app takes with Adk360Media (tools\Build-MediaDll.ps1, docs/media.md).

Uses Runtime, Xsdk and WslDistro from tools\Configure.ps1.

.EXAMPLE
.\tools\New-RuntimeProfile.ps1

.EXAMPLE
.\tools\New-RuntimeProfile.ps1 -Aot

#>
param(
    [string]$Name = 'xenon',
    # A host XEX linked already, instead of linking one.
    [string]$HostXex,
    # The out folder (in WSL) of skia-xenon's xsdk/build_skia.sh, Skia built for the GPU (SKIA_GPU=vulkan).
    [string]$SkiaOut = '~/build/skia-xsdk-vk',
    # Ready the profile for AOT: link the compiler host from the runtime built with AOT=1.
    [switch]$Aot,
    # The build.sh out folder (in WSL) of the runtime built with AOT=1.
    [string]$AotOut = '~/build/dotnet-xenon-mono-aot',
    # Move the host's JIT pool past 0x84000000, where Xenia can't run JIT code (link_check.sh's JIT_AVOID_84): for a
    # profile run in Xenia whose host is large enough that the pool holds that address. It costs the title the memory
    # of the padding, up to 16 MB.
    [switch]$JitAvoid84
)
$ErrorActionPreference = 'Stop'
$config = Join-Path $PSScriptRoot 'Config.ps1'
. (Join-Path $PSScriptRoot 'Wsl.ps1')
$runtime = & $config Runtime
$bin = Join-Path $runtime 'artifacts\bin'
$profileDir = Join-Path (Split-Path -Parent $PSScriptRoot) "runtime\$Name"
$corelib = Join-Path $bin 'mono\linux.ppc.Release\IL\System.Private.CoreLib.dll'

# The console's builds (linux-ppc, Mono) of a project of the runtime's, with the runtime's own SDK (dotnet.cmd, which
# fetches it into the checkout's .dotnet\ the first time).
# Always built, not only when missing, so the profile never takes libraries older than the checkout: sfx-src.proj, not
# sfx.proj, whose finishing step (the shared framework's packaging data) has nothing for linux-ppc.
"building CoreLib and the framework's libraries for the console"
& (Join-Path $runtime 'dotnet.cmd') build (Join-Path $runtime 'src\libraries\sfx-src.proj') -c Release -nologo -v:m `
    -p:TargetOS=linux -p:TargetArchitecture=ppc -p:RuntimeFlavor=Mono |
    Select-String ' error ' | Select-Object -First 5 | Out-Host
if ($LASTEXITCODE) { throw 'building the framework for the console failed' }
$framework = Join-Path $bin 'microsoft.netcore.app.runtime.linux-ppc\Release\runtimes\linux-ppc\lib\net10.0'

if (Test-Path $profileDir) { Remove-Item -Recurse -Force $profileDir }
$package = New-Item -ItemType Directory -Force (Join-Path $profileDir 'package')
$libraryDir = New-Item -ItemType Directory -Force (Join-Path $profileDir 'libraries')
$xsdk = & $config Xsdk
$distro = & $config WslDistro -Optional
$runtimeWsl = ConvertTo-WslPath $runtime
# The kit's native platform (native\), linked into the host, and the functions that register its P/Invokes.
. (Join-Path $PSScriptRoot 'Native.ps1')
$native = Get-AdkNative $distro $xsdk
if ($JitAvoid84) { $native += ' JIT_AVOID_84=1' }

if ($HostXex) {
    Copy-Item $HostXex (Join-Path $package 'default.xex')
} else {
    "linking the host in WSL ($distro)"
    Invoke-Wsl $distro ("set -eo pipefail; cd '$runtimeWsl'; SKIA=1 SKIA_OUT=$SkiaOut V4X=1 CRYPTO=1 $native " +
        "TITLE=host.c XSDK=$xsdk bash src/mono/xsdk/link_check.sh | tail -1; " +
        "python3 $xsdk/tools/elf2xex.py ~/build/dotnet-xenon-mono/link_check.elf '$(ConvertTo-WslPath $package.FullName)/default.xex' > /dev/null")
    if (-not (Test-Path (Join-Path $package 'default.xex'))) { throw 'linking the host failed' }
}
$xsdkCommit = Invoke-Wsl $distro "git -C $xsdk log -1 --format='%h %s'"
# What else the host links, for profile.json: the skia-xenon commit Skia was built from, vulkan4xenon's commit and
# OpenSSL's version (link_check.sh's defaults for V4X_DIR and OPENSSL).
$skiaCommit = Invoke-Wsl $distro "head -c 7 $SkiaOut/skia-xenon.commit 2>/dev/null; true"
$v4xCommit = Invoke-Wsl $distro "git -C ~/build/vulkan4xenon log -1 --format='%h %s' 2>/dev/null; true"
$openssl = (Invoke-Wsl $distro 'awk ''/OPENSSL_VERSION_STR/ { print $NF }'' ~/build/openssl-xsdk/include/openssl/opensslv.h 2>/dev/null; true')
Copy-Item $corelib $package
if ($Aot) {
    $aotDir = New-Item -ItemType Directory -Force (Join-Path $profileDir 'aot')
    # The compiler needs none of an app's native code: the plain host over the AOT runtime.
    "linking the AOT compiler host in WSL ($distro)"
    Invoke-Wsl $distro ("set -eo pipefail; cd '$runtimeWsl'; OUT=$AotOut TITLE=host.c XSDK=$xsdk bash src/mono/xsdk/link_check.sh | tail -1; " +
        "python3 $xsdk/tools/elf2xex.py $AotOut/link_check.elf '$(ConvertTo-WslPath $aotDir.FullName)/compiler.xex' > /dev/null")
    if (-not (Test-Path (Join-Path $aotDir 'compiler.xex'))) {
        throw "linking the AOT compiler host failed: is the runtime built with AOT=1 in $AotOut?"
    }
    # What the images depend on, for the image cache's folder (profile.json's AotCompiler): Mono's AOT runtime, which
    # compiles them and runs them, and CoreLib. Not compiler.xex's hash, which the host's own code (host.c, xsdk)
    # changes as well, though it makes the same images. The archive's members' contents, not the archive, whose
    # timestamps a rebuild of the same code would change.
    $monoHash = ("$(Invoke-Wsl $distro "ar p $AotOut/mono/mini/libmonosgen-2.0.a | sha256sum")" -split ' ')[0]
    $sha256 = [Security.Cryptography.SHA256]::Create()
    $corelibHash = -join ($sha256.ComputeHash([IO.File]::ReadAllBytes($corelib)) | ForEach-Object { $_.ToString('x2') })
    $aotCompiler = (-join ($sha256.ComputeHash([Text.Encoding]::UTF8.GetBytes("$monoHash $corelibHash")) |
        ForEach-Object { $_.ToString('x2') })).Substring(0, 16)
    # The host for apps whose images are .ni.dll files (Aot-XboxApp.ps1 without -NoDll): the app's host over the AOT runtime,
    # with no images and a 2 MB .jit pool, every native entry point kept, so such a build needs no WSL. adk360 aot grows
    # the pool for each app (8 MB, or Adk360AotJitPool) by adding pages to the image's end (HostXex.cs), so it's linked
    # with the least an app may set; profile.json's AotHostJitPool says how much that is.
    "linking the AOT host for .ni.dll images in WSL ($distro)"
    Invoke-Wsl $distro ("set -eo pipefail; cd '$runtimeWsl'; SKIA=1 SKIA_OUT=$SkiaOut V4X=1 CRYPTO=1 $native JIT_POOL=0x200000 " +
        "OUT=$AotOut TITLE=host.c XSDK=$xsdk bash src/mono/xsdk/link_check.sh | tail -1; " +
        "python3 $xsdk/tools/elf2xex.py $AotOut/link_check.elf '$(ConvertTo-WslPath $aotDir.FullName)/host.xex' > /dev/null")
    if (-not (Test-Path (Join-Path $aotDir 'host.xex'))) { throw 'linking the AOT host failed' }
    # For a package in one file (Adk360SingleFile, msbuild\Adk360.Build\Bundle.cs): the same host linked as a module
    # past the end of stub.xex, the 20 KB title that takes its place as default.xex, unpacks it from the bundle after
    # itself and has the kernel load it from memory (the runtime's src/mono/xsdk/tests/stub.c). adk360 bundle checks
    # that the two fit.
    "linking the stub and the host as a module in WSL ($distro)"
    $stubRange = Invoke-Wsl $distro ("set -eo pipefail; cd '$runtimeWsl'; XSDK=$xsdk bash src/mono/xsdk/link_stub.sh " +
        "'$(ConvertTo-WslPath $aotDir.FullName)/stub.xex'")
    if ("$stubRange" -notmatch 'to (0x[0-9A-F]{8})') { throw "linking the stub failed: $stubRange" }
    Invoke-Wsl $distro ("set -eo pipefail; cd '$runtimeWsl'; SKIA=1 SKIA_OUT=$SkiaOut V4X=1 CRYPTO=1 $native JIT_POOL=0x200000 " +
        "HOST_MODULE=$($Matches[1]) OUT=$AotOut TITLE=host.c XSDK=$xsdk bash src/mono/xsdk/link_check.sh | tail -1; " +
        "python3 $xsdk/tools/elf2xex.py --title-dll $AotOut/link_check.elf '$(ConvertTo-WslPath $aotDir.FullName)/host-module.xex' > /dev/null")
    if (-not (Test-Path (Join-Path $aotDir 'host-module.xex'))) { throw 'linking the host as a module failed' }
}

# Every library of the shared framework, as the runtime pack has them (each its Linux build where it has one), but
# CoreLib, which is in package\. Analyzers and the build's tools aren't in the pack.
$dlls = @(Get-ChildItem $framework -Filter *.dll | Where-Object Name -ne 'System.Private.CoreLib.dll')
if ($dlls.Count -lt 150) { throw "the runtime pack has $($dlls.Count) libraries, not the framework's: $framework" }
$dlls | Copy-Item -Destination $libraryDir
$count = $dlls.Count

$commit = (git -C $runtime rev-parse --short HEAD 2>$null)
[ordered]@{
    Runtime = $runtime
    Commit = $commit
    Made = (Get-Date).ToString('yyyy-MM-dd HH:mm')
    Host = $(if ($HostXex) { $HostXex } else { "linked: host.c, SKIA=1, V4X=1, CRYPTO=1, native\xenon_display.c, native\xenon_mouse.c" })
    JitAvoid84 = [bool]$JitAvoid84
    Xsdk = $xsdkCommit
    SkiaOut = $SkiaOut
    Skia = "$skiaCommit".Trim()
    Vulkan4xenon = "$v4xCommit".Trim()
    OpenSSL = "$openssl".Trim().Trim('"')
    Aot = [bool]$Aot
    AotOut = $(if ($Aot) { $AotOut } else { $null })
    AotCompiler = $(if ($Aot) { $aotCompiler } else { $null })
    AotHostJitPool = $(if ($Aot) { '0x200000' } else { $null })
    Libraries = $count
} | ConvertTo-Json | Set-Content (Join-Path $profileDir 'profile.json') -Encoding utf8
"runtime profile $Name made in ${profileDir}: the host, CoreLib and $count libraries (runtime $commit)$(if ($Aot) { ', ready for AOT' })"
