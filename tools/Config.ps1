<#
.SYNOPSIS
Gives one of the settings tools\Configure.ps1 saved in config.json at the ADK's root, for the other tools.

.DESCRIPTION
Stops with "run tools\Configure.ps1" when there's no config.json or the setting isn't in it, unless -Optional, which
gives '' instead.

Settings: Runtime (a dotnet-runtime-xenon checkout, built), Xsdk (the xsdk checkout, as a path in WSL), WslDistro,
Xenia (xenia_edge.exe), Xextool (xextool.exe, for a devkit), Devkit (a devkit's address), Python (python.exe).

.EXAMPLE
$runtime = & (Join-Path $PSScriptRoot 'Config.ps1') Runtime
#>
param(
    [Parameter(Mandatory)]
    [ValidateSet('Runtime', 'Xsdk', 'WslDistro', 'Xenia', 'Xextool', 'Devkit', 'Python')]
    [string]$Name,
    [switch]$Optional
)

$file = Join-Path (Split-Path -Parent $PSScriptRoot) 'config.json'
$value = $null
if (Test-Path -LiteralPath $file) {
    $value = (Get-Content -LiteralPath $file -Raw | ConvertFrom-Json).$Name
}
if ($value) {
    return $value
}
if ($Optional) {
    return ''
}
if (-not (Test-Path -LiteralPath $file)) {
    throw 'The ADK isn''t configured yet: run .\tools\Configure.ps1 first.'
}
throw "$Name isn't configured: run .\tools\Configure.ps1 -$Name <value>."
