<#
.SYNOPSIS
Compiles an app's package ahead of time: its assemblies' AOT images, linked into the package's default.xex.

.DESCRIPTION
An app built as usual runs its code through the runtime's JIT. AOT starts faster: methods come compiled in the XEX
instead of compiled on first call, and the JIT's pool stays small. Steady speed is about the JIT's
(dotnet-runtime-xenon's src/mono/xsdk/CONSOLE.md, "Ahead of time"); code the images leave out (some generic code)
still goes through the JIT.

The compiling, and the default layout (the images in .ni.dll files beside the profile's host), are adk360 aot
(msbuild\Adk360.Build\Aot.cs), which this runs; what links the host in WSL (-NoDll, -Relink, -JitPool) is here.

For each assembly (-Assemblies; by default the app's own, the ADK's libraries, Avalonia's and Skia's that the UI runs
on, and CoreLib, System.Linq and System.Collections):
1. Its image is looked up in the image cache (-ImageCache; %LOCALAPPDATA%\Adk360\aot-images\<the profile's
   AotCompiler id>, since an image fits only the runtime that compiled it), by the assembly's module version id. An
   image fits only the build of the assembly it was compiled from, so a rebuilt app compiles again, while CoreLib's
   and Avalonia's images are compiled once for the profile.
2. A missing image is compiled by the runtime itself, the way Mono's AOT compiler works on its own target: the
   profile's aot\compiler.xex runs over the package, in xenia-edge (-CompileOn Xenia, the default) or on a devkit
   (-CompileOn Devkit), with "--aot=static,asmonly,<Options>" and writes PowerPC assembly text. The options
   (hybrid, MONO_XSDK_AOT_INSTANCES=calls, MONO_XSDK_AOT_INSTANCE_DEPTH=3) are the ones the bench's images were
   compiled with. CoreLib's is the largest (about 130 MB of text, half a minute in xenia).
Then each image becomes a title DLL beside the host, <assembly>.ni.dll, as Silverlight's runtime had a .ni.dll beside
each assembly: Adk360.Build nidll lays them out from the host's end (or -DllBase; the framework's first, the app's
last) with no assembler or linker, and ni.txt lists them for the host to load. The host holds no images: it is the
profile's aot\host.xex (linked by tools\New-RuntimeProfile.ps1 -Aot, every Skia and HarfBuzz entry point in it), its
.jit pool grown to -JitPool's size by adding pages to its image (msbuild\Adk360.Build\HostXex.cs), so the build needs
no WSL.

-NoDll links the images into the package's default.xex instead: they are assembled and linked with the host, as the
profile's default.xex is (in WSL, against the runtime built with AOT=1). -Relink links the host in WSL too, with the
images still in .ni.dll files. When the host is linked (-NoDll, -Relink, -JitPool with a profile made before 0.2.1, or
a profile made before it had aot\host.xex), Skia's and HarfBuzz's P/Invoke tables keep only the entry points the package's assemblies can call
(Adk360.Build nativecalls, msbuild\Adk360.Build\NativeCalls.cs), so the link drops the native code nothing calls:
2.2 MB less of Silverdash's XEX to load. -KeepNative keeps them all, for an app that reaches an entry point in a way
the walk can't see (EntryPointNotFoundException).
The host's .jit pool, where the JIT writes the code of what the images don't have, is 8 MB, against a JIT-only
package's 16 MB (Silverdash's AOT build uses about 1 MB of it): the pool is part of the image, zeros the XEX doesn't
store but the console maps. -JitPool sets another size, at least 2 MB, for an app whose JIT outgrows it (the app ends
with "the JIT's pool is full" in its default.log, and a notification).

-Profile takes an AOT profile, the methods a run of the app used, recorded on the console by Mono's AOT profiler
("env:XSDK_AOT_PROFILE=output=/game:/app.aotprofile,duration=<s>" in app.txt; docs\aot.md, "Compiled from a
profile"): the compiler adds the generic instances it lists (List<char>, StyledProperty<bool>: code the images
otherwise leave to the JIT), and with -ProfileOnly compiles only the methods it lists, so the images are smaller and
the XEX loads sooner, while what the run didn't use goes through the JIT. An image compiled with other options or
another profile is cached apart.

Needs a profile made with tools\New-RuntimeProfile.ps1 -Aot, and Xenia (or Devkit) from
tools\Configure.ps1; and, when the host is linked (-NoDll, -Relink), WSL with the runtime's AOT build, Skia
and xsdk, as the profile was made with. tools\Build-XboxApp.ps1 -Aot builds and then runs this.

.EXAMPLE
.\tools\Aot-XboxApp.ps1 -Package samples\ui\HelloApp\bin\Release\xbox
#>
param(
    [Parameter(Mandatory)][string]$Package,
    # Assemblies to compile, by name; those the package doesn't have are left out.
    [string[]]$Assemblies = @(),
    [string]$Options = 'hybrid',
    [string[]]$Env = @('MONO_XSDK_AOT_INSTANCES=calls', 'MONO_XSDK_AOT_INSTANCE_DEPTH=3'),
    [ValidateSet('Xenia', 'Devkit')][string]$CompileOn = 'Xenia',
    # An AOT profile recorded on the console (above), and whether to compile only what it lists.
    [string]$Profile,
    [switch]$ProfileOnly,
    # The longest one assembly's compile may take.
    [int]$CompileSeconds = 7200,
    # Link every Skia and HarfBuzz entry point, not only those the package's assemblies can call.
    [switch]$KeepNative,
    # The size of the host's .jit pool (above), e.g. 0x1000000; 8 MB by default.
    [string]$JitPool,
    # The images linked into default.xex (in WSL), not in .ni.dll files from DllBase (hex, or after the host's end).
    [switch]$NoDll,
    [string]$DllBase = 'after',
    # With the images in .ni.dll files: link the host in WSL, dropping the native entry points the package can't call,
    # instead of taking the profile's aot\host.xex.
    [switch]$Relink,
    # Where compiled images are kept (default: %LOCALAPPDATA%\Adk360\aot-images\<the profile's AotCompiler>).
    [string]$ImageCache,
    [string]$RuntimeProfile = (Join-Path (Split-Path -Parent $PSScriptRoot) 'runtime\xenon')
)
$ErrorActionPreference = 'Stop'
$Dll = -not $NoDll
$config = Join-Path $PSScriptRoot 'Config.ps1'
. (Join-Path $PSScriptRoot 'Wsl.ps1')
$Package = (Resolve-Path $Package).Path
$profileJson = Get-Content (Join-Path $RuntimeProfile 'profile.json') -Raw | ConvertFrom-Json
$compiler = Join-Path $RuntimeProfile 'aot\compiler.xex'
if (-not $profileJson.Aot -or -not (Test-Path $compiler)) {
    throw ("the runtime profile $RuntimeProfile isn't ready for AOT: make it with tools\New-RuntimeProfile.ps1 -Aot " +
        "(docs/aot.md). A release made before 0.2.0 has no AOT in its profile.")
}
# The profile's host takes a pool size set after the link (profile.json's AotHostJitPool, from 0.2.1); an older one's
# pool is set by linking it again.
$poolSettable = [bool]$profileJson.PSObject.Properties['AotHostJitPool'] -and $profileJson.AotHostJitPool
$relinkForPool = $JitPool -and -not $poolSettable
# The kit as NuGet packages (Adk360.Sdk) has no runtime source or WSL setup to link a host with.
if ((Test-Path (Join-Path (Split-Path -Parent $PSScriptRoot) '.nupkg.metadata')) -and ($NoDll -or $Relink -or $relinkForPool)) {
    throw ('-NoDll, -Relink, and -JitPool with a profile made before 0.2.1 (Adk360AotDll=false, Adk360AotJitPool) link the host in WSL against the ' +
        'runtime built from source, which the kit as NuGet packages has no way to: build without them, or with the ' +
        'kit cloned and the runtime built (docs/building-from-source.md)')
}
. (Join-Path $PSScriptRoot 'Tool.ps1')
$toolArgs = @('--runtime-profile', $RuntimeProfile, '--compile-on', $CompileOn, '--compile-seconds', $CompileSeconds,
    "--options=$Options", '--dll-base', $DllBase)
foreach ($name in $Assemblies) { $toolArgs += '--assembly', $name }
if ($PSBoundParameters.ContainsKey('Env')) { foreach ($e in $Env) { $toolArgs += '--env', $e } }
if ($Profile) { $toolArgs += '--profile', (Resolve-Path $Profile).Path; if ($ProfileOnly) { $toolArgs += '--profile-only' } }
if ($ImageCache) { $toolArgs += '--image-cache', $ImageCache }
# (--options=: Windows PowerShell drops an empty argument.)
# The images in .ni.dll files beside the profile's aot\host.xex: all of it is adk360 aot (msbuild\Adk360.Build\Aot.cs).
$hostXex = Join-Path $RuntimeProfile 'aot\host.xex'
if ($Dll -and -not $Relink -and -not $relinkForPool -and (Test-Path $hostXex)) {
    if ($JitPool) { $toolArgs += '--jit-pool', $JitPool }
    Invoke-Adk360 aot $Package @toolArgs
    return
}
if ($Dll -and -not $Relink -and -not $relinkForPool) {
    "the runtime profile has no aot\host.xex (tools\New-RuntimeProfile.ps1 -Aot links one): relinking the host in WSL"
}
# Otherwise the tool compiles the images and lists them, and the host is linked here, in WSL.
$list = Join-Path ([IO.Path]::GetTempPath()) "adk360-images-$([Guid]::NewGuid().ToString('n')).txt"
Invoke-Adk360 aot $Package @toolArgs --compile-only $list
$images = [ordered]@{}
foreach ($line in Get-Content $list) { $name, $image = $line -split ' ', 2; $images[$name] = $image }
Remove-Item $list
$app = @(Get-Content (Join-Path $Package 'app.txt'))[0]
$tool = Get-Adk360Tool

# The host. With the images in .ni.dll files it holds none: the profile's aot\host.xex, linked when the profile was
# made, serves as it is, with no WSL. Relinked instead with -Relink (dropping the native entry points the package
# can't call, 2.2 MB of Silverdash's XEX), -JitPool, or a profile made before it had one; and with -NoDll, the images
# linked in.
# The host with the images, as the profile's default.xex is linked, over the AOT runtime.
$runtimeWsl = ConvertTo-WslPath $profileJson.Runtime
$nativeWsl = ConvertTo-WslPath (Resolve-Path (Join-Path $PSScriptRoot '..\native')).Path
$native = "NATIVE='$nativeWsl/xenon_display.c $nativeWsl/xenon_display_shaders.c' NATIVE_REGISTER=adk_native_register"
# As tools\New-RuntimeProfile.ps1 linked the profile's host (an older profile.json has no JitAvoid84).
if ($profileJson.PSObject.Properties['JitAvoid84'] -and $profileJson.JitAvoid84) { $native += ' JIT_AVOID_84=1' }
$xsdk = & $config Xsdk
$distro = & $config WslDistro -Optional
$asm = ($images.Values | ForEach-Object { ConvertTo-WslPath $_ }) -join ' '
$keep = ''
if (-not $KeepNative) {
    $keepDir = Join-Path ([IO.Path]::GetTempPath()) "adk360-keep-$([Guid]::NewGuid().ToString('n'))"
    New-Item -ItemType Directory $keepDir | Out-Null
    # Not a previous build's .ni.dll images: XEX files, not assemblies.
    $assemblyFiles = @(Get-ChildItem $Package -Filter *.dll | Where-Object Name -notlike '*.ni.dll' | ForEach-Object FullName)
    $counts = foreach ($library in 'SkiaSharp', 'HarfBuzzSharp') {
        $file = Join-Path $keepDir "$library.txt"
        & dotnet $tool nativecalls "lib$library" @assemblyFiles | Set-Content $file -Encoding ascii
        if ($LASTEXITCODE) { throw "Adk360.Build nativecalls lib$library failed" }
        $keep += "$($library.Replace('Sharp', '').ToUpperInvariant())_KEEP=$(ConvertTo-WslPath $file) "
        "$(@(Get-Content $file).Count) of $library's"
    }
    "native entry points the package can call, kept: $($counts -join ', ')"
}
$hostAsm = $asm
if ($Dll) {
    # The host without images, its pool as adk360 aot gives the profile's host (link_check.sh gives 2 MB only when
    # AOT_ASM is set).
    $hostAsm = ''
    if (-not $JitPool) { $JitPool = '0x800000' }
    "linking the host into $Package\default.xex, $($images.Count) images into .ni.dll files"
} else {
    "linking $($images.Count) images into $Package\default.xex"
}
# link_check.sh exits 0 when the link itself fails (it lists what's undefined), so its last line is checked; and the
# last link's ELF goes first, so a failed compile or link can't put it into the package. (No double quotes: wsl.exe's
# command line loses them.)
$elf = "$($profileJson.AotOut)/link_check.elf"
$linked = "$($profileJson.AotOut)/aot_link.txt"
Invoke-Wsl $distro ("set -e; cd '$runtimeWsl'; rm -f $elf; " +
    "if ! SKIA=1 SKIA_OUT=$($profileJson.SkiaOut) V4X=1 CRYPTO=1 $native $keep AOT_ASM='$hostAsm' " +
    "$(if ($JitPool) { "JIT_POOL=$JitPool " })OUT=$($profileJson.AotOut) TITLE=host.c XSDK=$xsdk bash src/mono/xsdk/link_check.sh > $linked 2>&1; " +
    "then tail -40 $linked; exit 1; fi; tail -1 $linked; " +
    "if ! tail -1 $linked | grep -q 'link exited 0;'; then tail -40 $linked; " +
    "tail -40 $($profileJson.AotOut)/link_check.log; exit 1; fi; " +
    "python3 $xsdk/tools/elf2xex.py $elf '$(ConvertTo-WslPath $Package)/linked.xex' > /dev/null")
# With the title the package step gave the host it replaces (msbuild\Adk360.Build\HostXex.cs).
$linkedXex = Join-Path $Package 'linked.xex'
$defaultXex = Join-Path $Package 'default.xex'
if (Test-Path $defaultXex) {
    & dotnet $tool title $linkedXex --like $defaultXex
    if ($LASTEXITCODE) { throw "Adk360.Build title failed" }
}
Move-Item $linkedXex $defaultXex -Force
if (-not $KeepNative) { Remove-Item -Recurse -Force $keepDir }
# Native DLLs (adkmedia.dll) clear of the host just linked (msbuild\Adk360.Build\NativeDlls.cs).
& dotnet $tool place $Package
if ($LASTEXITCODE) { throw "Adk360.Build place failed" }
# A previous build's image DLLs go, whichever way this one is built.
Get-ChildItem $Package -Filter *.ni.dll | Remove-Item
foreach ($file in 'aot.dll', 'ni.txt') { if (Test-Path (Join-Path $Package $file)) { Remove-Item (Join-Path $Package $file) } }
if ($Dll) {
    # A DLL an image, as Silverlight's .ni.dll: the framework's first from DllBase, the app's own last, so a rebuilt
    # app moves no other. They end below 0x8C000000, where the devkit maps pages in an ADK app (native\media\Makefile).
    $order = @($images.Keys | Where-Object { $_ -ne $app }) + @($images.Keys | Where-Object { $_ -eq $app })
    $items = foreach ($name in $order) {
        # A file name the console takes: at most 42 characters.
        $file = "$name.ni.dll"
        if ($file.Length -gt 42) { $file = "ni$([Array]::IndexOf($order, $name)).ni.dll" }
        "$file=$($images[$name])"
    }
    $placed = & dotnet $tool nidll $DllBase 8C000000 $Package @items
    if ($LASTEXITCODE) { throw "Adk360.Build nidll failed" }
    $placed | ForEach-Object { "  $_" }
    # "<file> <base> <end>": the host reads the file, Adk360.NativeImages the range, to place a plugin's image above.
    @($placed) | Set-Content (Join-Path $Package 'ni.txt') -Encoding ascii
}
$images.Keys | Set-Content (Join-Path $Package 'aot.txt') -Encoding ascii
"$app compiled ahead of time: $($images.Keys -join ', ') (aot.txt)"
