<#
.SYNOPSIS
Saves the ADK's settings in config.json, for the other tools: where the runtime and xsdk are, and the emulator,
devkit and tools they run.

.DESCRIPTION
config.json is at the kit's root (not in git) in a clone or a release; for the kit as NuGet packages (Adk360.Sdk, whose
folder in the NuGet cache isn't to be written), and with -User, it's %LOCALAPPDATA%\Adk360\config.json, which
tools\Config.ps1 reads after the kit's own.

Each parameter given is saved; the others keep what config.json had. Then it says which settings are set, which are
missing and what each is for. Python is found on PATH when not given.

Needed to make a runtime profile (tools\New-RuntimeProfile.ps1): Runtime, and Xsdk and WslDistro to link the host.
Needed to run apps: Xenia for the emulator (tools\Test-XboxApp.ps1); Devkit, Xextool and Python for a devkit
(tools\Run-OnDevkit.ps1).

.EXAMPLE
.\tools\Configure.ps1 -Runtime C:\src\dotnet-runtime-xenon -Xsdk ~/xsdk -WslDistro Ubuntu-24.04

.EXAMPLE
.\tools\Configure.ps1 -Devkit 192.168.1.50 -Xextool C:\tools\xextool.exe
#>
param(
    # A checkout of dotnet-runtime-xenon (.NET 10 for the Xbox 360), built as its src\mono\xsdk\BUILDING.md says.
    [string]$Runtime,
    # The xsdk checkout, as WSL sees it (~/xsdk).
    [string]$Xsdk,
    # The WSL distribution the runtime was built in.
    [string]$WslDistro,
    # xenia_edge.exe.
    [string]$Xenia,
    # xextool.exe, which converts a XEX for a devkit's kernel.
    [string]$Xextool,
    # A devkit's (or an XBDM console's) address.
    [string]$Devkit,
    # python.exe (3.8 or later).
    [string]$Python,
    # Save in %LOCALAPPDATA%\Adk360\config.json, not at the kit's root.
    [switch]$User
)
$ErrorActionPreference = 'Stop'
$kit = Split-Path -Parent $PSScriptRoot
# A NuGet package's folder has .nupkg.metadata: the kit as Adk360.Sdk.
if ($User -or (Test-Path -LiteralPath (Join-Path $kit '.nupkg.metadata'))) {
    $file = Join-Path $env:LOCALAPPDATA 'Adk360\config.json'
    New-Item -ItemType Directory -Force (Split-Path -Parent $file) | Out-Null
} else {
    $file = Join-Path $kit 'config.json'
}
$config = [ordered]@{}
if (Test-Path -LiteralPath $file) {
    (Get-Content -LiteralPath $file -Raw | ConvertFrom-Json).PSObject.Properties | ForEach-Object { $config[$_.Name] = $_.Value }
}
foreach ($name in 'Runtime', 'Xsdk', 'WslDistro', 'Xenia', 'Xextool', 'Devkit', 'Python') {
    $value = Get-Variable -Name $name -ValueOnly
    if ($value) { $config[$name] = $value }
}
if (-not $config['Python']) {
    $found = Get-Command python, python3 -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($found) { $config['Python'] = $found.Source }
}
if (-not $config['Xsdk']) { $config['Xsdk'] = '~/xsdk' }
$config | ConvertTo-Json | Set-Content -LiteralPath $file -Encoding utf8

"settings in $file"
$what = [ordered]@{
    Runtime   = 'dotnet-runtime-xenon checkout (New-RuntimeProfile.ps1)'
    Xsdk      = 'xsdk in WSL (New-RuntimeProfile.ps1 links the host with it)'
    WslDistro = 'WSL distribution (New-RuntimeProfile.ps1)'
    Xenia     = 'xenia_edge.exe (Test-XboxApp.ps1)'
    Xextool   = 'xextool.exe (Run-OnDevkit.ps1)'
    Devkit    = 'devkit address (Run-OnDevkit.ps1)'
    Python    = 'python.exe (Run-OnDevkit.ps1)'
}
foreach ($name in $what.Keys) {
    $value = $config[$name]
    '{0,-10} {1}' -f $name, $(if ($value) { $value } else { "not set: $($what[$name])" })
}
