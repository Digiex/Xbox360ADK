<#
.SYNOPSIS
Checks that Adk360.Build's nidll writes, for each AOT image, the same title DLL as GNU as, ld and xsdk's elf2xex.py.

.DESCRIPTION
For each image (by default every one Aot-XboxApp.ps1 compiled with the runtime profile's compiler, in
%LOCALAPPDATA%\Adk360\aot-images\<its hash>), native\aot\reference_nidll.sh makes the DLL
in WSL with the toolchain, and nidll makes it with none; the two files must be the same, byte for byte. Prints each
image's result, the first differing offset of one that differs, and fails if any does. Needs WSL with xsdk and its
toolchain (docs/building-from-source.md); nidll itself needs neither.

.EXAMPLE
.\tools\Test-NiDll.ps1
#>
param(
    [string[]]$Images,
    [string]$Base = '89000000',
    [string]$RuntimeProfile = (Join-Path (Split-Path -Parent $PSScriptRoot) 'runtime\xenon')
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Wsl.ps1')
$config = Join-Path $PSScriptRoot 'Config.ps1'
$xsdk = & $config Xsdk
$distro = & $config WslDistro -Optional
# Adk360.Build: built already in tools\build in Adk360.Sdk; built by the app's build in a clone.
$tool = Join-Path $PSScriptRoot 'build\Adk360.Build.dll'
if (-not (Test-Path $tool)) { $tool = Join-Path (Split-Path -Parent $PSScriptRoot) 'msbuild\Adk360.Build\bin\Release\net10.0\Adk360.Build.dll' }
$reference = ConvertTo-WslPath (Resolve-Path (Join-Path $PSScriptRoot '..\native\aot\reference_nidll.sh')).Path
if (-not $Images) {
    # The profile's image cache, as adk360 aot keeps it (msbuild\Adk360.Build\Aot.cs, CacheFolder).
    $cache = & dotnet $tool aot-cache $RuntimeProfile
    if ($LASTEXITCODE) { throw 'adk360 aot-cache failed' }
    $Images = @(Get-ChildItem $cache -Filter *.s | ForEach-Object FullName)
}
$work = Join-Path ([IO.Path]::GetTempPath()) "adk360-nidll-$([Guid]::NewGuid().ToString('n'))"
New-Item -ItemType Directory $work | Out-Null
$failed = 0
try {
    foreach ($image in $Images) {
        $name = [IO.Path]::GetFileNameWithoutExtension($image)
        $expected = Join-Path $work "$name.reference.dll"
        Invoke-Wsl $distro "set -e; XSDK=$xsdk bash '$reference' '$(ConvertTo-WslPath $expected)' $Base '$(ConvertTo-WslPath $image)'"
        $started = Get-Date
        # A folder of its own: nidll lays images out around the XEX files in its folder, which the reference is.
        $out = Join-Path $work "$name.nidll"
        & dotnet $tool nidll $Base 90000000 $out "$name.dll=$image" | Out-Null
        if ($LASTEXITCODE) { throw "nidll failed on $image" }
        $seconds = ((Get-Date) - $started).TotalSeconds
        $a = [IO.File]::ReadAllBytes($expected)
        $b = [IO.File]::ReadAllBytes((Join-Path $out "$name.dll"))
        $at = -1
        for ($i = 0; $i -lt [Math]::Min($a.Length, $b.Length); $i++) { if ($a[$i] -ne $b[$i]) { $at = $i; break } }
        if ($at -lt 0 -and $a.Length -ne $b.Length) { $at = [Math]::Min($a.Length, $b.Length) }
        if ($at -lt 0) {
            '{0}: same, {1:N1} MB, nidll {2:N1} s' -f $name, ($a.Length / 1MB), $seconds
        } else {
            $failed++
            '{0}: DIFFERS at 0x{1:X} (reference {2} bytes, nidll {3})' -f $name, $at, $a.Length, $b.Length
        }
    }
} finally {
    Remove-Item -Recurse -Force $work
}
if ($failed) { throw "$failed of $($Images.Count) images differ" }
