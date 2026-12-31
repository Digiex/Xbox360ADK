<#
.SYNOPSIS
Builds updater.xex, which finishes an app's update of its own files once the app has ended, into runtime\updater, where
an app with Adk360Updater takes it (docs/updater.md).

.DESCRIPTION
Runs native\updater\Makefile in WSL: native\updater\updater.c, linked with xsdk. xsdk is the one tools\Configure.ps1
names (Xsdk), as last built (its make), and has to be of a version whose rename and unlink take files that are open
elsewhere. runtime\updater gets updater.xex and updater.commit, the kit's commit its source is from, which
tools\New-Release.ps1 checks. -Test builds it for the PC as well and runs tests\updater_vectors.py's jobs through it.

.EXAMPLE
.\tools\Build-Updater.ps1 -Test
#>
param(
    # Where the objects and the ELF go (in WSL).
    [string]$BuildDir = '~/build/adk-updater',
    # Also the PC build, and the job tests through it (python3 in WSL).
    [switch]$Test
)
$ErrorActionPreference = 'Stop'
$config = Join-Path $PSScriptRoot 'Config.ps1'
. (Join-Path $PSScriptRoot 'Wsl.ps1')
$root = Split-Path -Parent $PSScriptRoot
$xsdk = & $config Xsdk
$distro = & $config WslDistro -Optional
$out = New-Item -ItemType Directory -Force (Join-Path $root 'runtime\updater')
$sourceWsl = ConvertTo-WslPath (Join-Path $root 'native\updater')
$outWsl = ConvertTo-WslPath $out.FullName

"building updater.xex in WSL ($distro)"
$targets = if ($Test) { 'all test' } else { 'all' }
Invoke-Wsl $distro ("set -e; cd '$sourceWsl'; make -s XSDK=$xsdk OUT=$BuildDir $targets; cp $BuildDir/updater.xex '$outWsl/updater.xex'")
$xex = Join-Path $out 'updater.xex'
if (-not (Test-Path $xex)) { throw 'building updater.xex failed' }
# The commit that last changed its source: a change not committed isn't in it.
$commit = (git -C $root log -1 --format=%h -- native/updater 2>$null)
if (git -C $root status --porcelain -- native/updater 2>$null) {
    Write-Warning "native\updater has changes not committed: updater.commit says $commit, which doesn't have them"
    $commit = "$commit+changes"
}
"$commit native/updater" | Set-Content (Join-Path $out 'updater.commit') -Encoding ascii
"updater.xex built in ${out}: {0:N0} KB, native\updater at $commit" -f ((Get-Item $xex).Length / 1KB)
