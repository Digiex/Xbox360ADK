<#
.SYNOPSIS
Builds an app project into its package for the console: bin\<Configuration>\xbox, with the default.xex the console
starts.

.DESCRIPTION
Runs dotnet build on a project that imports msbuild\Adk360.targets; the build packages the app with the runtime
profile (runtime\xenon, from tools\New-RuntimeProfile.ps1). Then tools\Test-XboxApp.ps1 runs the package in xenia,
or tools\Run-OnDevkit.ps1 on a devkit, or copy the package folder to the console (an RGH console starts its
default.xex as it is).

.EXAMPLE
.\tools\Build-XboxApp.ps1 -Project samples\ui\HelloApp\HelloApp.csproj
#>
param(
    [Parameter(Mandatory)][string]$Project,
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    # Main's arguments, written to app.txt.
    [string[]]$Arguments = @()
)
$ErrorActionPreference = 'Stop'
$extra = @()
if ($Arguments) { $extra += "-p:Adk360Arguments=$($Arguments -join '%3B')" }
dotnet build $Project -c $Configuration -nologo -v:minimal @extra
if ($LASTEXITCODE) { throw "building $Project failed" }
$package = Join-Path (Split-Path -Parent (Resolve-Path $Project)) "bin\$Configuration\xbox"
"package: $package"
