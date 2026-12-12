<#
.SYNOPSIS
Runs an app's package on a devkit (or a console with XBDM): sends it to HDD:\DEVKIT\<Name>, starts it and brings back
its log.

.DESCRIPTION
adk360 devkit (msbuild\Adk360.Build\Xbdm.cs). The package goes as it is: its default.xex, .ni.dll images and title
DLLs, unencrypted and unsigned, load on the RGLoader devkit unconverted, as on an RGH console. The console is
rebooted before the files are sent (a running title holds them) and again to start the app. The run ends when the
app has ended (the host logs "exit: status") or after -Seconds; the log (default.log), the debug output and the
app's out folder are copied to -Out.

Uses Devkit from tools\Configure.ps1.

.EXAMPLE
.\tools\Run-OnDevkit.ps1 -Package samples\ui\HelloApp\bin\Release\xbox -Name HelloApp -Seconds 60
#>
param(
    [Parameter(Mandatory)][string]$Package,
    [Parameter(Mandatory)][string]$Name,
    [int]$Seconds = 300,
    # The console folder the app's folder goes in: HDD:\DEVKIT, where a devkit keeps its titles, by default.
    [string]$Folder = 'HDD:\DEVKIT',
    [string]$Out = (Join-Path (Get-Location) "devkit-$Name")
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Tool.ps1')
Invoke-Adk360 devkit $Package --name $Name --folder $Folder --seconds $Seconds --out $Out
$log = Join-Path $Out 'default.log'
if (Test-Path $log) { Get-Content $log }
