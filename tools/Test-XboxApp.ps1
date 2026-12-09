<#
.SYNOPSIS
Runs an app's package in xenia-edge and prints the app's log (default.log, which the host writes beside default.xex).

.DESCRIPTION
adk360 run (msbuild\Adk360.Build\Xenia.cs), which dotnet run also starts: xenia runs --unattended, with its window
unless -Headless, and with writable code segments, which the runtime's JIT needs. It's stopped after -Seconds, or
when the app has ended (the host logs "exit: status"). Xenia is an emulator: an app that runs there may still fail
on the console, and its timings aren't the console's.

Uses Xenia from tools\Configure.ps1.

.EXAMPLE
.\tools\Test-XboxApp.ps1 -Package samples\ui\HelloApp\bin\Release\xbox -Seconds 60
#>
param(
    [Parameter(Mandatory)][string]$Package,
    [int]$Seconds = 120,
    [switch]$Headless
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Tool.ps1')
$options = @('--seconds', $Seconds)
if ($Headless) { $options += '--headless' }
Invoke-Adk360 run $Package @options
