<#
.SYNOPSIS
Builds adkmedia.dll, the kit's media playback over FFmpeg, into runtime\media, where an app with Adk360Media takes it.

.DESCRIPTION
Runs native\media\Makefile in WSL: native\media\adk_media.c and its runtime over the FFmpeg libraries that
Digiex/FFmpeg-xenon's xsdk/build_ffmpeg.sh built (-FfmpegOut), linked as a DLL with xsdk's elf2xex --title-dll. xsdk is
the one tools\Configure.ps1 names (Xsdk), as last built (its make), and must have title DLLs. runtime\media gets
adkmedia.dll, FFmpeg's licence (COPYING.LGPLv2.1) and FFMPEG-NOTICE.txt, which say what an app that ships the DLL owes
under it (docs/media.md, "Licence"); a package with Adk360Media carries all three beside default.xex.

.EXAMPLE
.\tools\Build-MediaDll.ps1
#>
param(
    # The out folder (in WSL) of FFmpeg-xenon's xsdk/build_ffmpeg.sh.
    [string]$FfmpegOut = '~/build/ffmpeg-xsdk',
    # Where the objects and the ELF go (in WSL).
    [string]$BuildDir = '~/build/adkmedia'
)
$ErrorActionPreference = 'Stop'
$config = Join-Path $PSScriptRoot 'Config.ps1'
. (Join-Path $PSScriptRoot 'Wsl.ps1')
$root = Split-Path -Parent $PSScriptRoot
$xsdk = & $config Xsdk
$distro = & $config WslDistro -Optional
$out = New-Item -ItemType Directory -Force (Join-Path $root 'runtime\media')
$sourceWsl = ConvertTo-WslPath (Join-Path $root 'native\media')
$outWsl = ConvertTo-WslPath $out.FullName

"building adkmedia.dll in WSL ($distro)"
Invoke-Wsl $distro ("set -e; cd '$sourceWsl'; make -s XSDK=$xsdk FFMPEG_OUT=$FfmpegOut BUILD=$BuildDir OUT='$outWsl'")
$dll = Join-Path $out 'adkmedia.dll'
if (-not (Test-Path $dll) -or -not (Test-Path (Join-Path $out 'adkmedia.relocs'))) { throw 'building adkmedia.dll failed' }

$ffmpegCommit = (Invoke-Wsl $distro "head -1 $FfmpegOut/ffmpeg-xenon.commit").Trim()
# The commit that last changed the DLL's source, which the notice points at: a change not committed isn't in it.
$adkCommit = (git -C $root log -1 --format=%h -- native/media 2>$null)
if (git -C $root status --porcelain -- native/media 2>$null) {
    Write-Warning "native\media has changes not committed: FFMPEG-NOTICE.txt points at $adkCommit, which doesn't have them"
}
@"
This app plays media with FFmpeg (https://ffmpeg.org), licensed under the GNU Lesser General Public License,
version 2.1 or later (COPYING.LGPLv2.1, beside this file). FFmpeg's libraries are linked into adkmedia.dll, a DLL of
its own beside default.xex, which the app loads when it plays something: a build of your own of adkmedia.dll, with
FFmpeg changed or not, takes its place.

FFmpeg's source as built: https://github.com/Digiex/FFmpeg-xenon at commit $ffmpegCommit
(its xsdk/build_ffmpeg.sh builds the libraries, and zlib, https://zlib.net, which they use).
adkmedia.dll's own source, and how to build it: https://github.com/Digiex/Xbox360ADK at commit $adkCommit
(native/media, tools/Build-MediaDll.ps1).
"@ | Set-Content (Join-Path $out 'FFMPEG-NOTICE.txt') -Encoding ascii
"adkmedia.dll built in ${out}: {0:N1} MB, FFmpeg-xenon $($ffmpegCommit.Substring(0, 10))" -f ((Get-Item $dll).Length / 1MB)
