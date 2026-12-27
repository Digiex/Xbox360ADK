<#
.SYNOPSIS
Takes the screenshots the documentation site shows, in xenia-edge or with adk360-preview, into docs\images.
.DESCRIPTION
Builds each sample. The ones in $previews are drawn by adk360-preview (pack\Adk360.Preview, docs/preview.md), headless,
with no window: the view named, made in design mode, at 1280x720, scaled to 960x540. The rest are taken in xenia-edge:
each package is run in xenia-edge with its window (the screenshot is of the window: run it when the
window popping up over other work is fine), waits for the app to draw, captures the window's picture, and stops that
xenia. Each is saved as a 960x540 PNG, docs\images\<name>.png. The samples run without arguments, so each shows its
first screen and stays on it, except where $shots gives one after a '|' (StarfallApp's demo, which plays itself, and VideoApp's loop).

xenia is an emulator: its pictures are the app as xenia draws it, which for these screens is the console's drawing.
adk360-preview's are Avalonia and Skia on the PC, with the app's theme and fonts: the console's layout.
.EXAMPLE
.\tools\Take-Screenshots.ps1
.\tools\Take-Screenshots.ps1 -Only list,video -Seconds 40
.\tools\Take-Screenshots.ps1 -Only hub,text
#>
param(
    # The screenshots to take, by name (see $shots); all of them by default.
    [string[]]$Only,
    # How long each app has to start and draw before the capture.
    [int]$Seconds = 30,
    [string]$Out = (Join-Path (Split-Path -Parent $PSScriptRoot) 'docs\images')
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$xenia = & (Join-Path $PSScriptRoot 'Config.ps1') Xenia

# name = sample project, under samples\, and after a '|' the argument it's built to start with (Adk360Arguments).
$shots = [ordered]@{
    hello = 'ui\HelloApp\HelloApp.csproj'
    list = 'ui\ListApp\ListApp.csproj'
    images = 'ui\ImagesApp\ImagesApp.csproj'
    input = 'input\InputApp\InputApp.csproj'
    video = 'media\VideoApp\VideoApp.csproj|loop'
    animation = 'ui\AnimationApp\AnimationApp.csproj'
    binding = 'xaml\BindingXaml\BindingXaml.csproj'
    weather = 'xaml\WeatherApp\WeatherApp.csproj'
    starfall = 'game\StarfallApp\StarfallApp.csproj|demo'
}
# name = sample project, under samples\, and after a '|' the view adk360-preview draws.
$previews = [ordered]@{
    hub = 'ui\HubApp\HubApp.csproj|HubApp.HomePage'
    text = 'ui\TextApp\TextApp.csproj|TextApp.MainView'
    form = 'ui\FormApp\FormApp.csproj|FormApp.MainView'
    guide = 'system\GuideApp\GuideApp.csproj|GuideApp.MainView'
    storage = 'storage\StorageApp\StorageApp.csproj|StorageApp.MainView'
    network = 'network\NetworkApp\NetworkApp.csproj|NetworkApp.MainView'
    helloxaml = 'xaml\HelloXaml\HelloXaml.csproj|HelloXaml.MainView'
}

Add-Type -AssemblyName System.Drawing
if (-not ('Adk360Shots.Window' -as [type])) {
    Add-Type @"
using System;
using System.Runtime.InteropServices;
namespace Adk360Shots {
public static class Window {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
}
}
"@
}

# The window's client area (xenia's picture, without its title bar and menu), scaled to 960x540. PrintWindow of
# xenia's window sometimes gives a stale frame of its splash, white at the bottom right: tried again then.
function Save-Window([System.Diagnostics.Process]$p, [string]$file) {
    for ($try = 0; $try -lt 10; $try++) {
        $p.Refresh()
        $window = $p.MainWindowHandle
        if ($p.HasExited) { throw "xenia ended before the capture: see its log" }
        if ($window -eq [IntPtr]::Zero) { Start-Sleep -Seconds 2; continue }
        $w = New-Object Adk360Shots.Window+RECT; $c = New-Object Adk360Shots.Window+RECT
        $origin = New-Object Adk360Shots.Window+POINT
        [void][Adk360Shots.Window]::GetWindowRect($window, [ref]$w)
        [void][Adk360Shots.Window]::GetClientRect($window, [ref]$c)
        [void][Adk360Shots.Window]::ClientToScreen($window, [ref]$origin)
        $full = New-Object System.Drawing.Bitmap ($w.Right - $w.Left), ($w.Bottom - $w.Top)
        $g = [System.Drawing.Graphics]::FromImage($full)
        $hdc = $g.GetHdc(); [void][Adk360Shots.Window]::PrintWindow($window, $hdc, 2); $g.ReleaseHdc($hdc); $g.Dispose()
        # xenia's picture is the client area below its menu: the 16:9 part at the client area's bottom.
        $cw = $c.Right; $ch = $c.Bottom; $ph = [int][Math]::Round($cw * 9 / 16)
        $x = $origin.X - $w.Left; $y = $origin.Y - $w.Top + [Math]::Max(0, $ch - $ph)
        $picture = $full.Clone((New-Object System.Drawing.Rectangle $x, $y, $cw, ([Math]::Min($ph, $ch))), $full.PixelFormat)
        $full.Dispose()
        $corner = $picture.GetPixel($picture.Width - 20, $picture.Height - 20)
        $stale = $corner.R -gt 240 -and $corner.G -gt 240 -and $corner.B -gt 240
        if (-not $stale -or $try -eq 9) {
            $small = New-Object System.Drawing.Bitmap 960, 540
            $g = [System.Drawing.Graphics]::FromImage($small)
            $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $g.DrawImage($picture, 0, 0, 960, 540); $g.Dispose()
            $small.Save($file, [System.Drawing.Imaging.ImageFormat]::Png)
            $small.Dispose(); $picture.Dispose()
            "  $file$(if ($stale) { ' (still a stale frame: take it again)' })"
            return
        }
        $picture.Dispose()
        Start-Sleep -Seconds 3
    }
}

# A 1280x720 PNG scaled to 960x540, as the window's picture is.
function Save-Scaled([string]$from, [string]$file) {
    $picture = [System.Drawing.Image]::FromFile($from)
    try {
        $small = New-Object System.Drawing.Bitmap 960, 540
        $g = [System.Drawing.Graphics]::FromImage($small)
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.DrawImage($picture, 0, 0, 960, 540); $g.Dispose()
        $small.Save($file, [System.Drawing.Imaging.ImageFormat]::Png)
        $small.Dispose()
    } finally {
        $picture.Dispose()
    }
    "  $file"
}

New-Item -ItemType Directory -Force $Out | Out-Null
$drawn = Join-Path ([System.IO.Path]::GetTempPath()) "adk360-screenshots-$PID"
try {
    foreach ($name in $previews.Keys) {
        if ($Only -and $name -notin $Only) { continue }
        $sample, $view = $previews[$name] -split '\|', 2
        $project = Join-Path $root "samples\$sample"
        "$name ($($previews[$name]), adk360-preview)"
        $preview = @('run', '--project', (Join-Path $root 'pack\Adk360.Preview'), '-c', 'Release', '--', $project, '--build',
            '--view', $view, '--out', $drawn)
        & { $ErrorActionPreference = 'Continue'; dotnet @preview } | Out-Null
        if ($LASTEXITCODE) { throw "adk360-preview couldn't draw $view (exit $LASTEXITCODE)" }
        Save-Scaled (Join-Path $drawn "$view.png") (Join-Path $Out "$name.png")
    }
} finally {
    Remove-Item -Recurse -Force $drawn -ErrorAction SilentlyContinue
}
foreach ($name in $shots.Keys) {
    if ($Only -and $name -notin $Only) { continue }
    $sample, $argument = $shots[$name] -split '\|', 2
    $project = Join-Path $root "samples\$sample"
    "$name ($($shots[$name]))"
    $build = @($project, '-c', 'Release', '-nologo', '-v:q', "-p:Adk360Arguments=$argument")
    & { $ErrorActionPreference = 'Continue'; dotnet build @build } | Out-Null
    if ($LASTEXITCODE) { throw "building $project failed" }
    $package = Join-Path (Split-Path $project) 'bin\Release\xbox'
    $xeniaLog = Join-Path $package 'xenia.log'
    $arguments = @('--unattended=true', '--disable_ui=false', "--log_file=`"$xeniaLog`"", '--log_level=2',
        '--allow_game_relative_writes=true', '--writable_code_segments=true', "`"$(Join-Path $package 'default.xex')`"")
    $p = Start-Process $xenia -ArgumentList $arguments -PassThru
    try {
        Start-Sleep -Seconds $Seconds
        Save-Window $p (Join-Path $Out "$name.png")
    } finally {
        if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force }
    }
}
