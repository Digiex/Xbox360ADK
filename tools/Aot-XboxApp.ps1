<#
.SYNOPSIS
Compiles an app's package ahead of time: its assemblies' AOT images, linked into the package's default.xex.

.DESCRIPTION
An app built as usual runs its code through the runtime's JIT. AOT starts faster: methods come compiled in the XEX
instead of compiled on first call, and the JIT's pool stays small. Steady speed is about the JIT's
(dotnet-runtime-xenon's src/mono/xsdk/CONSOLE.md, "Ahead of time"); code the images leave out (some generic code)
still goes through the JIT.

For each assembly (-Assemblies; by default the app's own, the ADK's libraries, Avalonia's and Skia's that the UI runs
on, and CoreLib, System.Linq and System.Collections):
1. Its image is looked up in the image cache (-ImageCache; %LOCALAPPDATA%\Adk360\aot-images\<the profile's
   compiler's hash>, since an image fits only the runtime that compiled it), by the assembly's module version id. An
   image fits only the build of the assembly it was compiled from, so a rebuilt app compiles again, while CoreLib's
   and Avalonia's images are compiled once for the profile.
2. A missing image is compiled by the runtime itself, the way Mono's AOT compiler works on its own target: the
   profile's aot\compiler.xex runs over the package, in xenia-edge (-CompileOn Xenia, the default) or on a devkit
   (-CompileOn Devkit), with "--aot=static,asmonly,<Options>" and writes PowerPC assembly text. The options
   (hybrid, MONO_XSDK_AOT_INSTANCES=calls, MONO_XSDK_AOT_INSTANCE_DEPTH=3) are the ones the bench's images were
   compiled with. CoreLib's is the largest (about 130 MB of text, half a minute in xenia).
Then each image becomes a title DLL beside the host, <assembly>.ni.dll, as Silverlight's runtime had a .ni.dll beside
each assembly: Adk360.Build nidll lays them out from -DllBase (the framework's first, the app's last) with no
assembler or linker, and ni.txt lists them for the host to load. The host holds no images: it is the profile's
aot\host.xex (linked by tools\New-RuntimeProfile.ps1 -Aot, its .jit pool 2 MB, every Skia and HarfBuzz entry point in
it), so the build needs no WSL.

-NoDll links the images into the package's default.xex instead: they are assembled and linked with the host, as the
profile's default.xex is (in WSL, against the runtime built with AOT=1). -Relink links the host in WSL too, with the
images still in .ni.dll files. When the host is linked (-NoDll, -Relink, -JitPool, or a profile made before it had
aot\host.xex), Skia's and HarfBuzz's P/Invoke tables keep only the entry points the package's assemblies can call
(Adk360.Build nativecalls, msbuild\Adk360.Build\NativeCalls.cs), so the link drops the native code nothing calls:
2.2 MB less of Silverdash's XEX to load. -KeepNative keeps them all, for an app that reaches an entry point in a way
the walk can't see (EntryPointNotFoundException).
The host's .jit pool, where the JIT writes the code of what the images don't have, is 2 MB, against a JIT-only
package's 16 MB (Silverdash's AOT build uses about 1 MB of it): the pool is part of the image, and 12 MB of it cost
0.3 s of the launch and as much memory. -JitPool sets another size, for an app whose JIT outgrows it (Mono warns
that the pool "has no room").

-Profile takes an AOT profile, the methods a run of the app used, recorded on the console by Mono's AOT profiler
("env:XSDK_AOT_PROFILE=output=/game:/app.aotprofile,duration=<s>" in app.txt; docs\aot.md, "Compiled from a
profile"): the compiler adds the generic instances it lists (List<char>, StyledProperty<bool>: code the images
otherwise leave to the JIT), and with -ProfileOnly compiles only the methods it lists, so the images are smaller and
the XEX loads sooner, while what the run didn't use goes through the JIT. An image compiled with other options or
another profile is cached apart.

Needs a profile made with tools\New-RuntimeProfile.ps1 -Aot, and Xenia (or Devkit, Xextool and Python) from
tools\Configure.ps1; and, when the host is linked (-NoDll, -Relink, -JitPool), WSL with the runtime's AOT build, Skia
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
    # The size of the host's .jit pool (above), e.g. 0x400000.
    [string]$JitPool,
    # The images linked into default.xex (in WSL), not in .ni.dll files from DllBase (hex).
    [switch]$NoDll,
    [string]$DllBase = '89000000',
    # With the images in .ni.dll files: link the host in WSL, dropping the native entry points the package can't call,
    # instead of taking the profile's aot\host.xex.
    [switch]$Relink,
    # Where compiled images are kept (default: %LOCALAPPDATA%\Adk360\aot-images\<the compiler's hash>).
    [string]$ImageCache,
    [string]$RuntimeProfile = (Join-Path (Split-Path -Parent $PSScriptRoot) 'runtime\xenon')
)
$ErrorActionPreference = 'Stop'
$Dll = -not $NoDll
$config = Join-Path $PSScriptRoot 'Config.ps1'
. (Join-Path $PSScriptRoot 'Wsl.ps1')
# A file's hash, in hex. (Not Get-FileHash: Windows PowerShell started by MSBuild under pwsh 7 inherits pwsh's module
# path and can't load it.)
function Get-Hash([string]$Path, [string]$Algorithm) {
    $hasher = [Security.Cryptography.HashAlgorithm]::Create($Algorithm)
    $stream = [IO.File]::OpenRead($Path)
    try { -join ($hasher.ComputeHash($stream) | ForEach-Object { $_.ToString('X2') }) } finally { $stream.Dispose() }
}
$Package = (Resolve-Path $Package).Path
$profileJson = Get-Content (Join-Path $RuntimeProfile 'profile.json') -Raw | ConvertFrom-Json
$compiler = Join-Path $RuntimeProfile 'aot\compiler.xex'
if (-not $profileJson.Aot -or -not (Test-Path $compiler)) {
    throw ("the runtime profile $RuntimeProfile isn't ready for AOT: make it with tools\New-RuntimeProfile.ps1 -Aot " +
        "(docs/aot.md). A release made before 0.2.0 has no AOT in its profile.")
}
# The kit as NuGet packages (Adk360.Sdk) has no runtime source or WSL setup to link a host with.
if ((Test-Path (Join-Path (Split-Path -Parent $PSScriptRoot) '.nupkg.metadata')) -and ($NoDll -or $Relink -or $JitPool)) {
    throw ('-NoDll, -Relink and -JitPool (Adk360AotDll=false, Adk360AotJitPool) link the host in WSL against the ' +
        'runtime built from source, which the kit as NuGet packages has no way to: build without them, or with the ' +
        'kit cloned and the runtime built (docs/building-from-source.md)')
}
# The images compiled, kept per user and per compiler, not in the profile (a NuGet package's isn't to be written): an
# image fits only the runtime that compiled it, so a profile made again, or another version's, starts afresh.
if (-not $ImageCache) {
    $compilerId = (Get-Hash $compiler SHA256).Substring(0, 16).ToLowerInvariant()
    $ImageCache = Join-Path $env:LOCALAPPDATA "Adk360\aot-images\$compilerId"
}
New-Item -ItemType Directory -Force $ImageCache | Out-Null
$cache = $ImageCache
# Adk360.Build: built already in tools\build in Adk360.Sdk; built by the app's build in a clone.
$tool = Join-Path $PSScriptRoot 'build\Adk360.Build.dll'
if (-not (Test-Path $tool)) { $tool = Join-Path (Split-Path -Parent $PSScriptRoot) 'msbuild\Adk360.Build\bin\Release\net10.0\Adk360.Build.dll' }

# The app's package as the host sees it: app.txt names the app; names.txt maps renamed files.
$appLines = @(Get-Content (Join-Path $Package 'app.txt'))
$app = $appLines[0]
$renamed = @{}
if (Test-Path (Join-Path $Package 'names.txt')) {
    foreach ($line in Get-Content (Join-Path $Package 'names.txt')) {
        $short, $long = $line -split ' ', 2
        $renamed[$long] = $short
    }
}
function Get-PackageFile([string]$name) {
    $file = "$name.dll"
    if ($renamed[$file]) { $file = $renamed[$file] }
    $path = Join-Path $Package $file
    if (Test-Path $path) { $path }
}

if (-not $Assemblies) {
    $Assemblies = @($app, 'Adk360.Platform', 'Adk360.Controls', 'Avalonia.Base', 'Avalonia.Controls', 'Avalonia.Skia',
        'SkiaSharp', 'System.Private.CoreLib', 'System.Linq', 'System.Collections')
}
# From a profile only, the instances come from the profile: following the calls of compiled code too (three deep)
# made Silverdash's images 15% larger and its start no faster. So did compiling every method of 16 bytes of IL or
# fewer (MONO_XSDK_AOT_PROFILE_SMALL=16, runtime's CONSOLE.md): 8 MB more XEX to load for the JIT's few hundred small methods.
# Only the instances the profile lists (MONO_XSDK_AOT_PROFILE_INSTANCES=listed), not every one compiled code calls:
# Silverdash's XEX 29.3 MB instead of 37.4, the hub 0.27 s sooner, scrolling no slower (docs/aot.md).
if ($ProfileOnly -and -not $PSBoundParameters.ContainsKey('Env')) {
    $Env = @('MONO_XSDK_AOT_INSTANCES=calls', 'MONO_XSDK_AOT_INSTANCE_DEPTH=0', 'MONO_XSDK_AOT_PROFILE_INSTANCES=listed')
}
# Images compiled other than by default (the options, the environment, a profile) are cached by a hash of how.
$variant = ''
$how = "$Options|$($Env -join ';')"
if ($Profile) {
    $Profile = (Resolve-Path $Profile).Path
    $how += "|$((Get-Hash $Profile SHA1))|$([bool]$ProfileOnly)"
}
if ($how -ne "hybrid|MONO_XSDK_AOT_INSTANCES=calls;MONO_XSDK_AOT_INSTANCE_DEPTH=3") {
    $sha = [Security.Cryptography.SHA1]::Create()
    $variant = '-' + (-join ($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($how))[0..3] | ForEach-Object { $_.ToString('x2') }))
}
$images = [ordered]@{}
foreach ($name in $Assemblies) {
    $path = Get-PackageFile $name
    if (-not $path) { "not in the package, left to the JIT: $name"; continue }
    $mvid = (& dotnet $tool mvid $path).Split(' ')[1]
    $images[$name] = Join-Path $cache "$name-$mvid$variant.s"
}

$missing = @($images.Keys | Where-Object { -not (Test-Path $images[$_]) })
if ($missing) {
    # The compiler runs over a copy of the package, so that each assembly finds its references as the app does.
    $work = Join-Path ([IO.Path]::GetTempPath()) "adk360-aot-$(Split-Path -Leaf (Split-Path -Parent (Split-Path -Parent $Package)))"
    if (Test-Path $work) { Remove-Item -Recurse -Force $work }
    New-Item -ItemType Directory $work | Out-Null
    Get-ChildItem $Package -Exclude out, *.log, default.xex, app.txt | Copy-Item -Destination $work -Recurse
    Copy-Item $compiler (Join-Path $work 'default.xex')
    New-Item -ItemType Directory (Join-Path $work 'out') | Out-Null
    $extra = if ($Options) { ",$Options" } else { '' }
    if ($Profile) {
        Copy-Item $Profile (Join-Path $work 'app.aotprofile')
        $extra += ',profile=/game:/app.aotprofile'
        if ($ProfileOnly) { $extra += ',profile-only' }
    }
    foreach ($name in $missing) {
        $file = ($name -replace '\.', '_') + '.s'
        $lines = @("--aot=static,asmonly$extra,outfile=/game:/out/$file", $name) + @($Env | ForEach-Object { "env:$_" })
        Set-Content (Join-Path $work 'app.txt') ($lines -join "`n") -NoNewline -Encoding ascii
        $started = Get-Date
        "compiling $name on $CompileOn"
        if ($CompileOn -eq 'Xenia') {
            & (Join-Path $PSScriptRoot 'Test-XboxApp.ps1') -Package $work -Seconds $CompileSeconds -Headless |
                Select-String 'Compiled|returned|Assert|exit:' | ForEach-Object { "  $($_.Line)" }
            $produced = Join-Path $work "out\$file"
        } else {
            $fetched = Join-Path $work 'devkit'
            & (Join-Path $PSScriptRoot 'Run-OnDevkit.ps1') -Package $work -Name AdkAot -Seconds $CompileSeconds -Out $fetched |
                Select-String 'Compiled|returned|Assert|exit:' | ForEach-Object { "  $($_.Line)" }
            $produced = Join-Path $fetched "out\$file"
        }
        if (-not (Test-Path $produced)) { throw "compiling $name made no image (the log above says why)" }
        Move-Item $produced $images[$name] -Force
        '  {0:N1} MB of assembly text in {1:N0} s' -f ((Get-Item $images[$name]).Length / 1MB), ((Get-Date) - $started).TotalSeconds
    }
    Remove-Item -Recurse -Force $work
}

# The host. With the images in .ni.dll files it holds none: the profile's aot\host.xex, linked when the profile was
# made, serves as it is, with no WSL. Relinked instead with -Relink (dropping the native entry points the package
# can't call, 2.2 MB of Silverdash's XEX), -JitPool, or a profile made before it had one; and with -NoDll, the images
# linked in.
$hostXex = Join-Path $RuntimeProfile 'aot\host.xex'
$prelinked = $Dll -and -not $Relink -and -not $JitPool -and (Test-Path $hostXex)
if ($Dll -and -not $Relink -and -not $JitPool -and -not $prelinked) {
    "the runtime profile has no aot\host.xex (tools\New-RuntimeProfile.ps1 -Aot links one): relinking the host in WSL"
}
if ($prelinked) {
    Copy-Item $hostXex (Join-Path $Package 'default.xex') -Force
    "the host: the profile's aot\host.xex, every native entry point in it; $($images.Count) images into .ni.dll files"
} else {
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
        # The host without images, its pool as an AOT host's (link_check.sh gives 2 MB only when AOT_ASM is set).
        $hostAsm = ''
        if (-not $JitPool) { $JitPool = '0x200000' }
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
        "python3 $xsdk/tools/elf2xex.py $elf '$(ConvertTo-WslPath $Package)/default.xex' > /dev/null")
    if (-not $KeepNative) { Remove-Item -Recurse -Force $keepDir }
}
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
