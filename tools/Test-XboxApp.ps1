<#
.SYNOPSIS
Runs an app's package in xenia-edge and prints the app's log (default.log, which the host writes beside default.xex).

.DESCRIPTION
xenia runs --unattended, with its window unless -Headless, and with writable code segments, which the runtime's JIT
needs. It's stopped after -Seconds, or when the app has ended (the host logs "exit: status"). Xenia is an emulator:
an app that runs there may still fail on the console, and its timings aren't the console's.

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
$xenia = & (Join-Path $PSScriptRoot 'Config.ps1') Xenia
$Package = (Resolve-Path $Package).Path
$xex = Join-Path $Package 'default.xex'
$log = Join-Path $Package 'default.log'
$xeniaLog = Join-Path $Package 'xenia.log'
Remove-Item $log, $xeniaLog -ErrorAction SilentlyContinue
$arguments = @('--unattended=true', "--disable_ui=$($Headless.IsPresent)".ToLower(), "--log_file=`"$xeniaLog`"",
    '--log_level=2', '--flush_log=true', '--allow_game_relative_writes=true', '--writable_code_segments=true', "`"$xex`"")
$process = Start-Process -FilePath $xenia -ArgumentList $arguments -PassThru
$end = (Get-Date).AddSeconds($Seconds)
while (-not $process.HasExited -and (Get-Date) -lt $end) {
    Start-Sleep -Seconds 2
    if ((Test-Path $log) -and (Select-String -Path $log -Pattern 'exit: status' -Quiet)) { break }
}
if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force }
if (Test-Path $log) { Get-Content $log } else { "no default.log: see $xeniaLog" }
