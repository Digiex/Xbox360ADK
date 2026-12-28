<#
.SYNOPSIS
The AOT images every app has alike, compiled already, into a runtime profile: aot\images (docs/aot.md, "The images that
come with the kit").

.DESCRIPTION
An app's build takes these as they are instead of compiling CoreLib, Avalonia and the rest itself, which leaves it its own
assembly to compile. An image fits one build of its assembly and of what that references, so:

- the framework's (CoreLib, System.Linq, System.Collections, Avalonia's with its SimpleTheme, SkiaSharp) are the profile's and the pinned
  Avalonia's own, the same for every app;
- the kit's libraries' (Adk360.Platform, Adk360.Controls, Adk360.NativeImages) fit the DLLs in the NuGet packages, which
  -Packages names: a clone builds its own libraries, whose images its first AOT build compiles.

They're compiled as an app's are, in xenia-edge (the settings' or the one the build downloads), over HelloApp's package.
tools\New-Release.ps1 runs this for a release's profile, and again for the NuGet packages' with their libraries.

.EXAMPLE
.\tools\New-CoreImages.ps1 -RuntimeProfile runtime\xenon
#>
param(
    [Parameter(Mandatory)] [string]$RuntimeProfile,
    # A folder of the kit's library packages (Adk360.Platform.<Version>.nupkg and the other two): their DLLs' images too.
    [string]$Packages,
    [string]$Version
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$RuntimeProfile = (Resolve-Path $RuntimeProfile).Path
$tool = Join-Path $root 'msbuild\Adk360.Build\bin\Release\net10.0\Adk360.Build.dll'

# HelloApp's package, not compiled ahead of time, with this profile's framework.
$project = Join-Path $root 'samples\ui\HelloApp\HelloApp.csproj'
dotnet build $project -c Release -nologo -v:q "-p:Adk360Aot=false" "-p:Adk360RuntimeProfile=$RuntimeProfile"
if ($LASTEXITCODE) { throw 'building HelloApp failed' }
$work = Join-Path ([IO.Path]::GetTempPath()) "adk360-core-images-$([guid]::NewGuid().ToString('n'))"
Copy-Item -Recurse (Join-Path $root 'samples\ui\HelloApp\bin\Release\xbox') $work
try {
    # In the order an app's build lays them out, so that most apps take them where they are.
    $assemblies = @('Avalonia.Base', 'Avalonia.Controls', 'Avalonia.Skia', 'SkiaSharp', 'System.Private.CoreLib', 'System.Linq',
        'System.Collections', 'Avalonia.Themes.Simple')
    if ($Packages) {
        if (-not $Version) { throw '-Packages needs -Version' }
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $libraries = 'Adk360.Platform', 'Adk360.Controls', 'Adk360.NativeImages'
        foreach ($library in $libraries) {
            $zip = [IO.Compression.ZipFile]::OpenRead((Join-Path $Packages "$library.$Version.nupkg"))
            try {
                $entry = $zip.Entries | Where-Object { $_.FullName -eq "lib/net10.0/$library.dll" }
                if (-not $entry) { throw "$library.$Version.nupkg has no lib/net10.0/$library.dll" }
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $work "$library.dll"), $true)
            } finally { $zip.Dispose() }
        }
        $assemblies = @('Adk360.Platform', 'Adk360.Controls') + $assemblies + @('Adk360.NativeImages')
    }
    $images = Join-Path $RuntimeProfile 'aot\images'
    if (Test-Path $images) { Remove-Item -Recurse -Force $images }
    $arguments = @($tool, 'aot', $work, '--runtime-profile', $RuntimeProfile, '--ship-images', $images, '--packed-host')
    foreach ($assembly in $assemblies) { $arguments += '--assembly', $assembly }
    dotnet @arguments
    if ($LASTEXITCODE) { throw 'compiling the images failed' }
    $shipped = @(Get-Content (Join-Path $images 'images.txt'))
    if ($shipped.Count -ne $assemblies.Count) { throw "$($shipped.Count) images of $($assemblies.Count) were made" }
    "$($shipped.Count) images in $images, $([math]::Round((Get-ChildItem $images | Measure-Object Length -Sum).Sum / 1MB)) MB"
} finally {
    Remove-Item -Recurse -Force $work
}
