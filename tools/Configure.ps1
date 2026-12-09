<#
.SYNOPSIS
Saves the ADK's settings, for the other tools: where the runtime and xsdk are, and the emulator and devkit apps run on.

.DESCRIPTION
adk360 configure (msbuild\Adk360.Build\Settings.cs). config.json is at the kit's root (not in git) in a clone or a
release; for the kit as NuGet packages, and with -User, it's config.json in the user's folder for the kit
(%LOCALAPPDATA%\Adk360 on Windows, ~/.local/share/Adk360 on Linux), which tools\Config.ps1 reads after the kit's own.
Each parameter given is saved; the others keep what config.json had. Then it says which settings are set, which are
missing and what each is for.

Needed to make a runtime profile (tools\New-RuntimeProfile.ps1): Runtime, and Xsdk and WslDistro to link the host.
Needed to run apps: Xenia for the emulator (tools\Test-XboxApp.ps1, dotnet run); Devkit for a devkit or an XBDM
console (tools\Run-OnDevkit.ps1).

.EXAMPLE
.\tools\Configure.ps1 -Runtime C:\src\dotnet-runtime-xenon -Xsdk ~/xsdk -WslDistro Ubuntu-24.04

.EXAMPLE
.\tools\Configure.ps1 -Devkit 192.168.1.50 -Xenia C:\xenia\xenia_edge.exe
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
    # A devkit's (or an XBDM console's) address.
    [string]$Devkit,
    # Save in the user's folder, not at the kit's root.
    [switch]$User
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Tool.ps1')
$options = @()
if ($User) { $options += '--user' }
foreach ($pair in @(('Runtime', '--runtime'), ('Xsdk', '--xsdk'), ('WslDistro', '--wsl-distro'), ('Xenia', '--xenia'), ('Devkit', '--devkit'))) {
    $value = Get-Variable -Name $pair[0] -ValueOnly
    if ($value) { $options += $pair[1], $value }
}
Invoke-Adk360 configure @options
