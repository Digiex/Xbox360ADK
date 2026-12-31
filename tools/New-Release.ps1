<#
.SYNOPSIS
Makes a release of the kit: the kit's files with a runtime profile and adkmedia.dll built already, so apps build on a
PC with only the .NET 10 SDK (docs/getting-started.md).

.DESCRIPTION
Writes two zips to -Out (dist\ by default), each with a .sha256 file beside it:
  Xbox360ADK-<Version>.zip          the kit at its committed HEAD (git archive), with runtime\xenon and runtime\media;
  Xbox360ADK-runtime-<Version>.zip  runtime\ alone, for a git clone of the same commit;
and the kit as NuGet packages in -Out\nuget (docs/nuget.md): Adk360.Sdk, Adk360.Platform, Adk360.Controls,
Adk360.NativeImages, Adk360.Runtime.Xenon, Adk360.Media, Adk360.Templates, Adk360.Tool and Adk360.Preview, all of -Version
(-NoNuGet: none),
and Xbox360ADK-<Version>-sources.md, the release notes' "Sources" section: every source's repository, branch
and commit, linked (the runtime, xsdk, Skia, vulkan4xenon, FFmpeg, OpenSSL and Avalonia).

runtime\xenon is the profile -Profile names (runtime\<Profile>, from tools\New-RuntimeProfile.ps1): its package\ and
libraries\, and from an AOT profile (-Aot) aot\compiler.xex and aot\host.xex, the hosts that compile an app's images
and run them from .ni.dll files with no WSL (the images themselves are kept per user, not in the profile). The
packages need an AOT profile. Its profile.json is written again without this PC's paths: the version, and each
source's commit as published (dotnet-runtime-xenon, xsdk, skia-xenon, vulkan4xenon), with OpenSSL's version. runtime\media is adkmedia.dll with FFmpeg's licence and notice
(tools\Build-MediaDll.ps1). runtime\updater is updater.xex, which an app with Adk360Updater takes
(tools\Build-Updater.ps1); Adk360.Sdk carries it as tools\updater\updater.xex.

Stops when the kit has changes not committed, or the profile isn't made from the runtime checkout's HEAD as it is. A
source commit that isn't on any of its repository's remote branches is replaced by a published commit with the same
files, when there is one; otherwise the release says so and isn't made, unless -AllowUnpublished (a trial).

Uses Runtime, Xsdk and WslDistro from tools\Configure.ps1; skia-xenon and vulkan4xenon are looked for at
~/build/skia-xenon and ~/build/vulkan4xenon in WSL, where the runtime's build takes them from.

.EXAMPLE
.\tools\New-RuntimeProfile.ps1 -Name release -Aot
.\tools\New-Release.ps1 -Version 1.2.3
#>
param(
    [Parameter(Mandatory)][string]$Version,
    # The runtime profile to release (runtime\<Profile>).
    [string]$Profile = 'release',
    [string]$Out,
    # Make the release though a source's commit isn't published (for a trial, not to hand out).
    [switch]$AllowUnpublished,
    # No NuGet packages, only the zips.
    [switch]$NoNuGet
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $Out) { $Out = Join-Path $root 'dist' }
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path
$config = Join-Path $PSScriptRoot 'Config.ps1'
. (Join-Path $PSScriptRoot 'Wsl.ps1')

if (git -C $root status --porcelain --untracked-files=no) { throw 'the kit has changes not committed: commit them first' }
$kitCommit = git -C $root rev-parse --short HEAD
$kitCommitFull = git -C $root rev-parse HEAD
$kitBranch = git -C $root branch --show-current

$profileDir = Join-Path $root "runtime\$Profile"
$made = Get-Content (Join-Path $profileDir 'profile.json') -Raw | ConvertFrom-Json
$runtime = & $config Runtime
$runtimeHead = git -C $runtime rev-parse --short=11 HEAD
if (-not $runtimeHead.StartsWith($made.Commit) -and -not $made.Commit.StartsWith($runtimeHead)) {
    throw "runtime\$Profile was made from the runtime at $($made.Commit), and its checkout is at $runtimeHead now: make it again"
}
if (git -C $runtime status --porcelain --untracked-files=no) {
    throw "the runtime checkout ($runtime) has changes not committed, which runtime\$Profile may have been built with"
}
foreach ($file in 'package\default.xex', 'package\System.Private.CoreLib.dll') {
    if (-not (Test-Path (Join-Path $profileDir $file))) { throw "runtime\$Profile has no $file" }
}
$aotHosts = @('aot\compiler.xex', 'aot\host.xex') | ForEach-Object { Join-Path $profileDir $_ }
$aot = [bool]$made.Aot -and -not ($aotHosts | Where-Object { -not (Test-Path $_) })
if (-not $aot -and -not $NoNuGet) {
    throw "runtime\$Profile has no AOT hosts, which the NuGet packages need: make it with tools\New-RuntimeProfile.ps1 -Aot, or -NoNuGet"
}
$media = Join-Path $root 'runtime\media'
foreach ($file in 'adkmedia.dll', 'adkmedia.relocs', 'COPYING.LGPLv2.1', 'FFMPEG-NOTICE.txt') {
    if (-not (Test-Path (Join-Path $media $file))) { throw "runtime\media has no ${file}: build it with tools\Build-MediaDll.ps1" }
}
$updater = Join-Path $root 'runtime\updater'
if (-not (Test-Path (Join-Path $updater 'updater.xex'))) { throw 'runtime\updater has no updater.xex: build it with tools\Build-Updater.ps1' }
# Built from native\updater as committed: updater.commit, which the build writes, names the commit.
$updaterCommit = git -C $root log -1 --format=%h -- native/updater
if ((Get-Content -Raw (Join-Path $updater 'updater.commit') -ErrorAction SilentlyContinue) -notmatch "^$updaterCommit\s") {
    throw "runtime\updater\updater.xex isn't built from native\updater as of ${updaterCommit}: build it again with tools\Build-Updater.ps1"
}
# The DLL's notice names the kit commit its source is from: the last one to change native\media.
$mediaCommit = git -C $root log -1 --format=%h -- native/media
if (-not (Select-String -Quiet -SimpleMatch "Xbox360ADK at commit $mediaCommit" (Join-Path $media 'FFMPEG-NOTICE.txt'))) {
    throw "runtime\media\adkmedia.dll isn't built from native\media as of ${mediaCommit}: build it again with tools\Build-MediaDll.ps1"
}

# A commit as published: "<commit> (<remote's URL>, <branch>)", the commit itself when a remote branch has it, else a
# remote branch's commit with the same files (a local merge of what's been pushed), else "". Windows git reads the
# WSL checkouts too, over \\wsl.localhost.
function Get-Published([string]$Repo, [string]$Commit) {
    function Invoke-Git {
        $ErrorActionPreference = 'Continue'
        git -c safe.directory=* -C $Repo @args 2>$null
    }
    $found = Invoke-Git rev-parse --verify -q "$Commit^{commit}"
    if (-not $found) { return '' }
    $branch = Invoke-Git branch -r --contains $found --format='%(refname:lstrip=2)' | Where-Object { $_ -notmatch '/HEAD$' } |
        Select-Object -First 1
    if (-not $branch) {
        $tree = Invoke-Git rev-parse "$found^{tree}"
        foreach ($line in Invoke-Git for-each-ref refs/remotes --format='%(objectname) %(refname:lstrip=2)' | Where-Object { $_ -notmatch '/HEAD$' }) {
            $tip, $name = $line -split ' ', 2
            if ((Invoke-Git rev-parse "$tip^{tree}") -eq $tree) { $found = $tip; $branch = $name; break }
        }
    }
    if (-not $branch) { return '' }
    $remote, $name = $branch -split '/', 2
    "$(Invoke-Git rev-parse --short $found) ($((Invoke-Git remote get-url $remote) -replace '\.git$'), $name)"
}
$distro = & $config WslDistro
$wslHome = "\\wsl.localhost\$distro" + ((wsl.exe -d $distro --exec bash -c 'echo $HOME') -replace '/', '\')
$sources = [ordered]@{
    Runtime      = Get-Published $runtime $made.Commit
    Xsdk         = Get-Published ($wslHome + ((& $config Xsdk) -replace '^~', '' -replace '/', '\')) ($made.Xsdk -split ' ')[0]
    Skia         = Get-Published "$wslHome\build\skia-xenon" $made.Skia
    Vulkan4xenon = Get-Published "$wslHome\build\vulkan4xenon" ($made.Vulkan4xenon -split ' ')[0]
}
$unpublished = @($sources.Keys | Where-Object { -not $sources[$_] })
if ($unpublished) {
    $message = "not published, or not found: $($unpublished -join ', ') (runtime\$Profile\profile.json says what was built)"
    if (-not $AllowUnpublished) { throw "$message; push them first, or -AllowUnpublished for a trial" }
    Write-Warning $message
    foreach ($name in $unpublished) { $sources[$name] = 'not published' }
}

$stage = Join-Path $Out "Xbox360ADK-$Version"
if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
New-Item -ItemType Directory -Force $stage | Out-Null
$archive = Join-Path $Out "kit-$kitCommit.zip"
git -C $root archive --format=zip -o $archive HEAD
if ($LASTEXITCODE) { throw 'git archive failed' }
Expand-Archive $archive $stage
Remove-Item $archive

$target = New-Item -ItemType Directory -Force (Join-Path $stage 'runtime\xenon')
Copy-Item -Recurse (Join-Path $profileDir 'package'), (Join-Path $profileDir 'libraries') $target
if ($aot) {
    $aotTarget = New-Item -ItemType Directory -Force (Join-Path $target 'aot')
    Copy-Item $aotHosts $aotTarget
    # The stub and the host as a module, for a package in one file with its host packed (Adk360SingleFile); a profile
    # without them makes such a package with its host as it is.
    $packedHost = @('aot\stub.xex', 'aot\host-module.xex') | ForEach-Object { Join-Path $profileDir $_ }
    if (-not ($packedHost | Where-Object { -not (Test-Path $_) })) { Copy-Item $packedHost $aotTarget }
}
Copy-Item -Recurse $media (Join-Path $stage 'runtime\media')
Copy-Item -Recurse $updater (Join-Path $stage 'runtime\updater')

# The license texts of what the host and the libraries are built from (THIRD-PARTY-NOTICES.md), which go with an app
# that's handed out: from the sources' checkouts.
$licenses = New-Item -ItemType Directory -Force (Join-Path $stage 'runtime\licenses')
$skiaExternals = "$wslHome\build\skia-xenon\third_party\externals"
$gccSources = "$wslHome\xsdk-gcc-work\src"
$licenseFiles = [ordered]@{
    'dotnet-runtime.txt'                = Join-Path $runtime 'LICENSE.TXT'
    'dotnet-runtime-third-party.txt'    = Join-Path $runtime 'THIRD-PARTY-NOTICES.TXT'
    'xsdk.txt'                          = $wslHome + ((& $config Xsdk) -replace '^~', '' -replace '/', '\') + '\LICENSE'
    'vulkan4xenon.txt'                  = "$wslHome\build\vulkan4xenon\LICENSE"
    'skia.txt'                          = "$wslHome\build\skia-xenon\LICENSE"
    'freetype.txt'                      = "$skiaExternals\freetype\LICENSE.TXT"
    'freetype-ftl.txt'                  = "$skiaExternals\freetype\docs\FTL.TXT"
    'harfbuzz.txt'                      = "$skiaExternals\harfbuzz\COPYING"
    'libpng.txt'                        = "$skiaExternals\libpng\LICENSE"
    'zlib.txt'                          = "$skiaExternals\zlib\LICENSE"
    'libjpeg-turbo.md'                  = "$skiaExternals\libjpeg-turbo\LICENSE.md"
    'libwebp.txt'                       = "$skiaExternals\libwebp\COPYING"
    'wuffs.txt'                         = "$skiaExternals\wuffs\LICENSE"
    'zlib-ng.md'                        = Join-Path $runtime 'src\native\external\zlib-ng\LICENSE.md'
    'brotli.txt'                        = Join-Path $runtime 'src\native\external\brotli\LICENSE'
    'openssl.txt'                       = (Get-Item "$wslHome\build\openssl-$($made.OpenSSL)\LICENSE.txt",
        "$wslHome\build\openssl-src\openssl-$($made.OpenSSL)\LICENSE.txt" -ErrorAction SilentlyContinue |
        Select-Object -First 1).FullName
    'newlib.txt'                        = (Get-ChildItem "$gccSources\newlib-*\COPYING.NEWLIB" | Select-Object -First 1).FullName
    'gcc-runtime-library-exception.txt' = (Get-ChildItem "$gccSources\gcc-*\COPYING.RUNTIME" | Select-Object -First 1).FullName
    'gcc-gpl3.txt'                      = (Get-ChildItem "$gccSources\gcc-*\COPYING3" | Select-Object -First 1).FullName
}
foreach ($name in $licenseFiles.Keys) {
    if (-not $licenseFiles[$name] -or -not (Test-Path -LiteralPath $licenseFiles[$name])) {
        throw "no license text for ${name}: $($licenseFiles[$name])"
    }
    Copy-Item -LiteralPath $licenseFiles[$name] (Join-Path $licenses $name)
}
$libraries = @(Get-ChildItem (Join-Path $target 'libraries') -Filter *.dll).Count
[ordered]@{
    Release = $Version
    Kit = "$kitCommit (https://github.com/Digiex/Xbox360ADK)"
    Runtime = $sources.Runtime
    Made = $made.Made
    Host = $made.Host
    JitAvoid84 = [bool]$made.JitAvoid84
    Xsdk = $sources.Xsdk
    Skia = $sources.Skia
    Vulkan4xenon = $sources.Vulkan4xenon
    OpenSSL = $made.OpenSSL
    Aot = $aot
    AotCompiler = $(if ($aot) { $made.AotCompiler } else { $null })
    AotHostJitPool = $(if ($aot) { $made.AotHostJitPool } else { $null })
    Libraries = $libraries
} | ConvertTo-Json | Set-Content (Join-Path $target 'profile.json') -Encoding utf8

# The images every app has alike, compiled already (docs/aot.md): the framework's here, for the zips, whose kit
# builds its own libraries; the NuGet packages' profile gets the libraries' as well, below.
if ($aot) {
    & (Join-Path $PSScriptRoot 'New-CoreImages.ps1') -RuntimeProfile $target
}

# Zips with / in their names, which every unzip reads (Windows PowerShell's Compress-Archive writes \).
$tar = Join-Path $env:SystemRoot 'System32\tar.exe'
$kitZip = Join-Path $Out "Xbox360ADK-$Version.zip"
$runtimeZip = Join-Path $Out "Xbox360ADK-runtime-$Version.zip"
Remove-Item -Force -ErrorAction SilentlyContinue $kitZip, $runtimeZip
& $tar -a -c -f $kitZip -C $Out "Xbox360ADK-$Version"
if ($LASTEXITCODE) { throw 'zipping the kit failed' }
& $tar -a -c -f $runtimeZip -C $stage runtime
if ($LASTEXITCODE) { throw 'zipping the runtime failed' }
foreach ($zip in $kitZip, $runtimeZip) {
    "$((Get-FileHash $zip -Algorithm SHA256).Hash.ToLower())  $(Split-Path -Leaf $zip)" |
        Set-Content "$zip.sha256" -Encoding ascii -NoNewline
}

# The NuGet packages: the libraries from their projects, the SDK, runtime and media packages from pack\, over the
# staged runtime\ (its profile and license texts) as Adk360.Runtime.Xenon and Adk360.Media take them.
$packages = @()
if (-not $NoNuGet) {
    $nuget = New-Item -ItemType Directory -Force (Join-Path $Out 'nuget')
    Get-ChildItem $nuget -Filter "*.$Version.nupkg" | Remove-Item
    $nugetStage = Join-Path $Out "nuget-stage-$Version"
    if (Test-Path $nugetStage) { Remove-Item -Recurse -Force $nugetStage }
    New-Item -ItemType Directory $nugetStage | Out-Null
    Copy-Item -Recurse $target (Join-Path $nugetStage 'profile')
    Copy-Item -Recurse $licenses (Join-Path $nugetStage 'licenses')
    Copy-Item -Recurse (Join-Path $stage 'runtime\media') (Join-Path $nugetStage 'media')
    $projects = 'library\Adk360.Platform\Adk360.Platform.csproj', 'library\Adk360.Controls\Adk360.Controls.csproj',
        'library\Adk360.NativeImages\Adk360.NativeImages.csproj', 'pack\Adk360.Sdk\Adk360.Sdk.csproj',
        'pack\Adk360.Runtime.Xenon\Adk360.Runtime.Xenon.csproj', 'pack\Adk360.Media\Adk360.Media.csproj',
        'pack\Adk360.Templates\Adk360.Templates.csproj', 'pack\Adk360.Tool\Adk360.Tool.csproj',
        'pack\Adk360.Preview\Adk360.Preview.csproj'
    foreach ($project in $projects) {
        # The libraries are packed by now: the images of their DLLs as packed go with the runtime's package.
        if ($aot -and $project -like '*Adk360.Runtime.Xenon*') {
            & (Join-Path $PSScriptRoot 'New-CoreImages.ps1') -RuntimeProfile (Join-Path $nugetStage 'profile') -Packages $nuget -Version $Version
        }
        dotnet pack (Join-Path $root $project) -c Release -nologo -v:q "-p:Version=$Version" "-p:Adk360Stage=$nugetStage" "-p:RepositoryCommit=$kitCommitFull" "-p:RepositoryBranch=$kitBranch" -o $nuget
        if ($LASTEXITCODE) { throw "packing $project failed" }
    }
    Remove-Item -Recurse -Force $nugetStage
    $packages = @(Get-ChildItem $nuget -Filter "*.$Version.nupkg")
}

# What the release is built from, as the release notes' "Sources" section: each repository, branch and commit,
# linked. The kit and the runtime's sources from above; FFmpeg from adkmedia.dll's notice; Avalonia from the targets.
function Format-Source([string]$Name, [string]$Published) {
    if ($Published -notmatch '^(\S+) \((\S+), (.+)\)$') { return "| $Name | $Published | | |" }
    $commit, $url, $branch = $Matches[1], $Matches[2], $Matches[3]
    $repo = $url -replace '^https://github\.com/', ''
    "| $Name | [$repo]($url) | ``$branch`` | [``$commit``]($url/commit/$commit) |"
}
$notice = Get-Content -Raw (Join-Path $media 'FFMPEG-NOTICE.txt')
$ffmpeg = if ($notice -match "FFmpeg's source as built: (https://\S+) at commit ([0-9a-f]+)") {
    "$($Matches[2].Substring(0, 11)) ($($Matches[1]), xenon)" } else { 'not found in FFMPEG-NOTICE.txt' }
$avalonia = ([xml](Get-Content (Join-Path $root 'msbuild\Adk360.targets'))).Project.PropertyGroup.Adk360AvaloniaVersion |
    Where-Object { $_ } | Select-Object -First 1
$notes = @(
    '## Sources', '',
    '| | Repository | Branch | Commit |', '|---|---|---|---|',
    (Format-Source 'Kit' "$kitCommit (https://github.com/Digiex/Xbox360ADK, $kitBranch)"),
    (Format-Source '.NET runtime (dotnet-runtime-xenon)' $sources.Runtime),
    (Format-Source 'xsdk' $sources.Xsdk),
    (Format-Source 'Skia (skia-xenon)' $sources.Skia),
    (Format-Source 'vulkan4xenon' $sources.Vulkan4xenon),
    (Format-Source 'FFmpeg (adkmedia.dll)' $ffmpeg),
    "| OpenSSL | [openssl/openssl](https://github.com/openssl/openssl) | | [``openssl-$($made.OpenSSL)``](https://github.com/openssl/openssl/releases/tag/openssl-$($made.OpenSSL)) |",
    "| Avalonia | [AvaloniaUI/Avalonia](https://github.com/AvaloniaUI/Avalonia) | | [``$avalonia``](https://www.nuget.org/packages/Avalonia/$avalonia) (NuGet) |",
    '', "The runtime profile was made $($made.Made)$(if ($aot) { ", AOT compiler $($made.AotCompiler)" }), with $libraries libraries; " +
        '`runtime/xenon/profile.json` in the zips says the same.'
)
$notesFile = Join-Path $Out "Xbox360ADK-$Version-sources.md"
# Without a byte order mark (Windows PowerShell's utf8 writes one), as GitHub's release notes take it.
[IO.File]::WriteAllLines($notesFile, [string[]]$notes, (New-Object Text.UTF8Encoding $false))

Remove-Item -Recurse -Force $stage
'release {0}: {1} ({2:N1} MB) and {3} ({4:N1} MB) in {5}' -f $Version, (Split-Path -Leaf $kitZip),
    ((Get-Item $kitZip).Length / 1MB), (Split-Path -Leaf $runtimeZip), ((Get-Item $runtimeZip).Length / 1MB), $Out
'sources: ' + (($sources.GetEnumerator() | ForEach-Object { "$($_.Key) $($_.Value)" }) -join '; ')
foreach ($package in $packages) { '{0} ({1:N1} MB)' -f $package.Name, ($package.Length / 1MB) }
"release notes' sources: $notesFile"
