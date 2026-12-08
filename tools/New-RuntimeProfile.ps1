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
xost's fixes for Skia's shaders (xenosworks/xsdk#8). -HostXex takes a XEX linked already instead. -Libraries builds
more of the framework's libraries for the console first (the runtime's build, a few minutes each the first time).

-Aot readies the profile for apps compiled ahead of time (tools\Aot-XboxApp.ps1): it links aot\compiler.xex, the
host over the runtime built with Mono's AOT compiler (build.sh's AOT=1, -AotOut), which compiles assemblies to
images on the console's own terms. The images go in aot\images, kept until the profile is made again: an image fits
only the runtime that compiled it and the build of the assembly it came from.

-Media links media playback into the host (native\adk_media.c, which Adk360.Platform's MediaPlayer calls): FFmpeg's
libraries as Digiex/FFmpeg-xenon's xsdk/build_ffmpeg.sh built them (-FfmpegOut; link_check.sh's FFMPEG=1). They add
about 8 MB to the host, so only apps that play media should take such a profile: make it under a name of its own
(-Name xenon-media) and point those apps at it (Adk360RuntimeProfile). FFmpeg is LGPL: the profile's package\ gets
its licence's text and a notice, so every app packaged with it carries them (docs/media.md, "Licence").

Uses Runtime, Xsdk and WslDistro from tools\Configure.ps1.

.EXAMPLE
.\tools\New-RuntimeProfile.ps1

.EXAMPLE
.\tools\New-RuntimeProfile.ps1 -Aot

.EXAMPLE
.\tools\New-RuntimeProfile.ps1 -Name xenon-media -Media -Aot

.EXAMPLE
.\tools\New-RuntimeProfile.ps1 -Libraries System.Text.Json,System.Net.Http
#>
param(
    [string]$Name = 'xenon',
    # A host XEX linked already, instead of linking one.
    [string]$HostXex,
    # Framework libraries to build for the console first, beside the ones built already.
    [string[]]$Libraries = @(),
    # The out folder (in WSL) of skia-xenon's xsdk/build_skia.sh, Skia built for the GPU (SKIA_GPU=vulkan).
    [string]$SkiaOut = '~/build/skia-xsdk-vk',
    # Ready the profile for AOT: link the compiler host from the runtime built with AOT=1.
    [switch]$Aot,
    # The build.sh out folder (in WSL) of the runtime built with AOT=1.
    [string]$AotOut = '~/build/dotnet-xenon-mono-aot',
    # Link media playback (FFmpeg) into the host.
    [switch]$Media,
    # The out folder (in WSL) of FFmpeg-xenon's xsdk/build_ffmpeg.sh.
    [string]$FfmpegOut = '~/build/ffmpeg-xsdk',
    # Move the host's JIT pool past 0x84000000, where Xenia can't run JIT code (link_check.sh's JIT_AVOID_84): for a
    # profile run in Xenia whose host is large enough that the pool holds that address, as a -Media one's does. It
    # costs the title the memory of the padding, up to 16 MB.
    [switch]$JitAvoid84
)
$ErrorActionPreference = 'Stop'
$config = Join-Path $PSScriptRoot 'Config.ps1'
. (Join-Path $PSScriptRoot 'Wsl.ps1')
$runtime = & $config Runtime
$bin = Join-Path $runtime 'artifacts\bin'
$profileDir = Join-Path (Split-Path -Parent $PSScriptRoot) "runtime\$Name"
$corelib = Join-Path $bin 'mono\linux.ppc.Release\IL\System.Private.CoreLib.dll'
if (-not (Test-Path $corelib)) {
    throw "no CoreLib for the console in $runtime (artifacts\bin\mono\linux.ppc.Release): build the runtime first (src\mono\xsdk\BUILDING.md)"
}

# The network libraries the runtime's own build leaves out (HttpWebRequest, WebClient, WebSockets, Ping, mail, the
# HTTP listener) are part of every profile: built here when they haven't been yet.
$network = 'System.Net.WebHeaderCollection', 'System.Net.WebProxy', 'System.Net.Requests', 'System.Net.WebClient',
    'System.Net.WebSockets', 'System.Net.WebSockets.Client', 'System.Net.Ping', 'System.Net.Mail', 'System.Net.HttpListener'
foreach ($library in $network) {
    if ($Libraries -notcontains $library -and -not (Test-Path (Join-Path $bin $library))) { $Libraries += $library }
}

foreach ($library in $Libraries) {
    $project = Join-Path $runtime "src\libraries\$library\src\$library.csproj"
    if (-not (Test-Path $project)) { throw "no project for $library in $runtime" }
    "building $library for the console"
    & (Join-Path $runtime 'dotnet.cmd') build $project -c Release -p:TargetOS=linux -p:TargetArchitecture=ppc -p:RuntimeFlavor=Mono |
        Select-String ' error ' | Select-Object -First 5 | Out-Host
    if ($LASTEXITCODE) { throw "building $library failed" }
}

if (Test-Path $profileDir) { Remove-Item -Recurse -Force $profileDir }
$package = New-Item -ItemType Directory -Force (Join-Path $profileDir 'package')
$libraryDir = New-Item -ItemType Directory -Force (Join-Path $profileDir 'libraries')
$xsdk = & $config Xsdk
$distro = & $config WslDistro -Optional
$runtimeWsl = ConvertTo-WslPath $runtime
# The kit's native platform (native\), linked into the host, and the function that registers its P/Invokes.
$nativeWsl = ConvertTo-WslPath (Resolve-Path (Join-Path $PSScriptRoot '..\native')).Path
$native = "NATIVE='$nativeWsl/xenon_display.c $nativeWsl/xenon_display_shaders.c' NATIVE_REGISTER=adk_native_register"
if ($Media) {
    $native = "NATIVE='$nativeWsl/xenon_display.c $nativeWsl/xenon_display_shaders.c $nativeWsl/adk_media.c' " +
        "NATIVE_REGISTER='adk_native_register adk_media_register' FFMPEG=1 FFMPEG_OUT=$FfmpegOut"
}
if ($JitAvoid84) { $native += ' JIT_AVOID_84=1' }

if ($HostXex) {
    Copy-Item $HostXex (Join-Path $package 'default.xex')
} else {
    "linking the host in WSL ($distro)"
    Invoke-Wsl $distro ("set -e; cd '$runtimeWsl'; SKIA=1 SKIA_OUT=$SkiaOut V4X=1 CRYPTO=1 $native " +
        "TITLE=host.c XSDK=$xsdk bash src/mono/xsdk/link_check.sh | tail -1; " +
        "python3 $xsdk/tools/elf2xex.py ~/build/dotnet-xenon-mono/link_check.elf '$(ConvertTo-WslPath $package.FullName)/default.xex' > /dev/null")
    if (-not (Test-Path (Join-Path $package 'default.xex'))) { throw 'linking the host failed' }
}
$xsdkCommit = Invoke-Wsl $distro "git -C $xsdk log -1 --format='%h %s'"
Copy-Item $corelib $package
if ($Media) {
    # FFmpeg's licence and what an app built with this profile owes under it, beside every app's default.xex.
    $ffmpegCommit = (Invoke-Wsl $distro "head -1 $FfmpegOut/ffmpeg-xenon.commit").Trim()
    $licence = Invoke-Wsl $distro "cat $FfmpegOut/COPYING.LGPLv2.1"
    if (-not $licence) { throw "no COPYING.LGPLv2.1 in ${FfmpegOut}: build FFmpeg-xenon with its xsdk/build_ffmpeg.sh" }
    $licence | Set-Content (Join-Path $package 'COPYING.LGPLv2.1') -Encoding ascii
    @"
This app plays media with FFmpeg (https://ffmpeg.org), licensed under the GNU Lesser General Public License,
version 2.1 or later (COPYING.LGPLv2.1, beside this file). FFmpeg's libraries are linked into default.xex.

FFmpeg's source as built: https://github.com/Digiex/FFmpeg-xenon at commit $ffmpegCommit
(its xsdk/build_ffmpeg.sh builds the libraries).
"@ | Set-Content (Join-Path $package 'FFMPEG-NOTICE.txt') -Encoding ascii
}

if ($Aot) {
    $aotDir = New-Item -ItemType Directory -Force (Join-Path $profileDir 'aot')
    New-Item -ItemType Directory -Force (Join-Path $aotDir 'images') | Out-Null
    # The compiler needs none of an app's native code: the plain host over the AOT runtime.
    "linking the AOT compiler host in WSL ($distro)"
    Invoke-Wsl $distro ("set -e; cd '$runtimeWsl'; OUT=$AotOut TITLE=host.c XSDK=$xsdk bash src/mono/xsdk/link_check.sh | tail -1; " +
        "python3 $xsdk/tools/elf2xex.py $AotOut/link_check.elf '$(ConvertTo-WslPath $aotDir.FullName)/compiler.xex' > /dev/null")
    if (-not (Test-Path (Join-Path $aotDir 'compiler.xex'))) {
        throw "linking the AOT compiler host failed: is the runtime built with AOT=1 in $AotOut?"
    }
}

# Each library's console build: its Unix build where it has one, else the platform-neutral one.
$count = 0
foreach ($dir in Get-ChildItem $bin -Directory) {
    if ($dir.Name -eq 'System.Private.CoreLib') { continue }
    foreach ($tfm in 'net10.0-unix', 'net10.0-linux', 'net10.0') {
        $dll = Join-Path $dir.FullName "Release\$tfm\$($dir.Name).dll"
        if (Test-Path $dll) {
            Copy-Item $dll $libraryDir
            $count++
            break
        }
    }
}

$commit = (git -C $runtime rev-parse --short HEAD 2>$null)
[ordered]@{
    Runtime = $runtime
    Commit = $commit
    Made = (Get-Date).ToString('yyyy-MM-dd HH:mm')
    Host = $(if ($HostXex) { $HostXex } else { "linked: host.c, SKIA=1, V4X=1, CRYPTO=1, native\xenon_display.c$(if ($Media) { ', native\adk_media.c, FFMPEG=1' })" })
    Media = [bool]$Media
    FfmpegOut = $(if ($Media) { $FfmpegOut } else { $null })
    Ffmpeg = $(if ($Media) { $ffmpegCommit } else { $null })
    JitAvoid84 = [bool]$JitAvoid84
    Xsdk = $xsdkCommit
    SkiaOut = $SkiaOut
    Aot = [bool]$Aot
    AotOut = $(if ($Aot) { $AotOut } else { $null })
    Libraries = $count
} | ConvertTo-Json | Set-Content (Join-Path $profileDir 'profile.json') -Encoding utf8
"runtime profile $Name made in ${profileDir}: the host, CoreLib and $count libraries (runtime $commit)$(if ($Aot) { ', ready for AOT' })"
