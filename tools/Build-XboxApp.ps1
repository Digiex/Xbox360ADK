<#
.SYNOPSIS
Builds an app project into its package for the console: bin\<Configuration>\xbox, with the default.xex the console
starts.

.DESCRIPTION
Runs dotnet build on a project that imports msbuild\Adk360.targets; the build packages the app with the runtime
profile (runtime\xenon, from tools\New-RuntimeProfile.ps1). Then tools\Test-XboxApp.ps1 runs the package in xenia,
or tools\Run-OnDevkit.ps1 on a devkit, or copy the package folder to the console (an RGH console starts its
default.xex as it is).

-Aot then compiles the package ahead of time (tools/Aot-XboxApp.ps1): the AOT images of the app's assemblies, the
ADK's, Avalonia's and CoreLib's, in .ni.dll files beside the profile's host (-NoDll: linked into default.xex, in WSL).
The first such build for a runtime profile compiles CoreLib's
and Avalonia's images (about two minutes in xenia for HelloApp's ten); later builds compile only what changed.
Beside the project, aot-assemblies.txt (one name a line) chooses the assemblies, and app.aotprofile, an AOT profile
recorded on the console, has only the methods it lists compiled, with the generic instances it lists
(docs\aot.md, "Compiled from a profile").

.EXAMPLE
.\tools\Build-XboxApp.ps1 -Project samples\ui\HelloApp\HelloApp.csproj
#>
param(
    [Parameter(Mandatory)][string]$Project,
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    # Main's arguments, written to app.txt.
    [string[]]$Arguments = @(),
    # Compile ahead of time (tools/Aot-XboxApp.ps1).
    [switch]$Aot,
    # With -Aot: where missing images are compiled.
    [ValidateSet('Xenia', 'Devkit')][string]$CompileOn = 'Xenia',
    # With -Aot: the size of the host's .jit pool, 2 MB by default (tools/Aot-XboxApp.ps1).
    [string]$JitPool,
    # With -Aot: the images linked into default.xex (in WSL), not in .ni.dll files beside the host (tools/Aot-XboxApp.ps1).
    [switch]$NoDll,
    # With -Aot: the host linked for this app (in WSL), the images still in .ni.dll files: without the Skia and HarfBuzz
    # code the package can't call, a smaller default.xex that the console loads sooner (tools/Aot-XboxApp.ps1).
    [switch]$Relink
)
$ErrorActionPreference = 'Stop'
$extra = @()
if ($Arguments) { $extra += "-p:Adk360Arguments=$($Arguments -join '%3B')" }
# Windows PowerShell stops a script at a native command's first line on stderr when its output is redirected and
# $ErrorActionPreference is Stop: dotnet's exit code says whether the build failed.
& { $ErrorActionPreference = 'Continue'; dotnet build $Project -c $Configuration -nologo -v:minimal @extra }
if ($LASTEXITCODE) { throw "building $Project failed" }
$package = Join-Path (Split-Path -Parent (Resolve-Path $Project)) "bin\$Configuration\xbox"
if ($Aot) {
    $projectDir = Split-Path -Parent (Resolve-Path $Project)
    $options = @{ Package = $package; CompileOn = $CompileOn }
    if ($JitPool) { $options.JitPool = $JitPool }
    if ($NoDll) { $options.NoDll = $true }
    if ($Relink) { $options.Relink = $true }
    $list = Join-Path $projectDir 'aot-assemblies.txt'
    if (Test-Path $list) {
        $options.Assemblies = @(Get-Content $list | ForEach-Object { $_.Trim() } | Where-Object { $_ -and -not $_.StartsWith('#') })
    }
    $profile = Join-Path $projectDir 'app.aotprofile'
    if (Test-Path $profile) {
        $options.Profile = $profile
        $options.ProfileOnly = $true
    }
    & (Join-Path $PSScriptRoot 'Aot-XboxApp.ps1') @options
}
"package: $package"
