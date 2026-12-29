<#
.SYNOPSIS
Builds an app project into its package for the console: bin\<Configuration>\xbox, with the default.xex the console
starts.

.DESCRIPTION
Runs dotnet build on a project that imports msbuild\Adk360.targets; the build packages the app with the runtime
profile (runtime\xenon, from tools\New-RuntimeProfile.ps1). Then tools\Test-XboxApp.ps1 runs the package in xenia,
or tools\Run-OnDevkit.ps1 on a devkit, or copy the package folder to the console (an RGH console starts its
default.xex as it is).

A Release build's package is compiled ahead of time by the build itself (Adk360Aot, msbuild\Adk360.targets;
docs\aot.md); a Debug build's takes the images that come with the kit and compiles none. -Aot has any build compiled
ahead of time (Adk360Aot=true): for a Release build it changes nothing. The first such build for a runtime profile
compiles CoreLib's and Avalonia's images (about two minutes in xenia for HelloApp's ten); later builds compile only
what changed. Beside the project, aot-assemblies.txt (one name a line) chooses the assemblies, and app.aotprofile, an
AOT profile recorded on the console, has only the methods it lists compiled, with the generic instances it lists
(docs\aot.md, "Compiled from a profile"). The options below are the build's own properties, which a project file
can set as well.

.EXAMPLE
.\tools\Build-XboxApp.ps1 -Project samples\ui\HelloApp\HelloApp.csproj
#>
param(
    [Parameter(Mandatory)][string]$Project,
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    # Main's arguments, written to app.txt.
    [string[]]$Arguments = @(),
    # Compile ahead of time, a Debug build too (Adk360Aot=true); a Release build is already.
    [switch]$Aot,
    # Where missing images are compiled (Adk360AotCompileOn; Xenia by default).
    [ValidateSet('Xenia', 'Devkit', 'Console')][string]$CompileOn,
    # The size of the host's .jit pool (Adk360AotJitPool; 8 MB by default).
    [string]$JitPool,
    # The images linked into default.xex (in WSL), not in .ni.dll files beside the host (Adk360AotDll=false).
    [switch]$NoDll,
    # The host linked for this app (in WSL), the images still in .ni.dll files: without the Skia and HarfBuzz code the
    # package can't call, a smaller default.xex that the console loads sooner (Adk360AotRelink=true).
    [switch]$Relink
)
$ErrorActionPreference = 'Stop'
$extra = @()
if ($Arguments) { $extra += "-p:Adk360Arguments=$($Arguments -join '%3B')" }
# The build compiles ahead of time itself, with the project's own settings (the package in one file, the images
# packed): running tools\Aot-XboxApp.ps1 over its finished package would find the assemblies gone into default.xex.
if ($Aot) { $extra += '-p:Adk360Aot=true' }
if ($CompileOn) { $extra += "-p:Adk360AotCompileOn=$CompileOn" }
if ($JitPool) { $extra += "-p:Adk360AotJitPool=$JitPool" }
if ($NoDll) { $extra += '-p:Adk360AotDll=false' }
if ($Relink) { $extra += '-p:Adk360AotRelink=true' }
# Windows PowerShell stops a script at a native command's first line on stderr when its output is redirected and
# $ErrorActionPreference is Stop: dotnet's exit code says whether the build failed.
& { $ErrorActionPreference = 'Continue'; dotnet build $Project -c $Configuration -nologo -v:minimal @extra }
if ($LASTEXITCODE) { throw "building $Project failed" }
$package = Join-Path (Split-Path -Parent (Resolve-Path $Project)) "bin\$Configuration\xbox"
"package: $package"
