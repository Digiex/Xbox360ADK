<#
.SYNOPSIS
Gives one of the settings tools\Configure.ps1 saved, for the other tools.

.DESCRIPTION
Reads config.json at the ADK's root, then config.json in the user's folder for the kit (%LOCALAPPDATA%\Adk360 on
Windows, ~/.local/share/Adk360 on Linux: where Configure.ps1 saves for the kit as NuGet packages, or with -User): the first that has the setting gives it. Stops with "run tools\Configure.ps1"
when neither has it, unless -Optional, which gives '' instead.

Settings: Runtime (a dotnet-runtime-xenon checkout, built), Xsdk (the xsdk checkout, as a path in WSL), WslDistro,
Xenia (xenia_edge.exe), Devkit (a devkit's address).

.EXAMPLE
$runtime = & (Join-Path $PSScriptRoot 'Config.ps1') Runtime
#>
param(
    [Parameter(Mandatory)]
    [ValidateSet('Runtime', 'Xsdk', 'WslDistro', 'Xenia', 'Devkit')]
    [string]$Name,
    [switch]$Optional
)

$files = @((Join-Path (Split-Path -Parent $PSScriptRoot) 'config.json'))
$files += Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) (Join-Path 'Adk360' 'config.json')
$any = $false
foreach ($file in $files) {
    if (-not (Test-Path -LiteralPath $file)) { continue }
    $any = $true
    $value = (Get-Content -LiteralPath $file -Raw | ConvertFrom-Json).$Name
    if ($value) {
        return $value
    }
}
if ($Optional) {
    return ''
}
if (-not $any) {
    throw 'The ADK isn''t configured yet: run .\tools\Configure.ps1 first.'
}
throw "$Name isn't configured: run .\tools\Configure.ps1 -$Name <value>."
