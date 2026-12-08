<#
.SYNOPSIS
Runs an app's package on a devkit (or a console with XBDM): converts its default.xex and title DLLs for the devkit's
kernel, sends the package to HDD:\Apps\<Name>, starts it and brings back its log.

.DESCRIPTION
The package's default.xex is unsigned: a devkit's kernel takes it once xextool has rewritten it (-r a -m d); an RGH
console runs it as it is. The same goes for its title DLLs (adkmedia.dll); the rest of the package goes as it is. The
console is rebooted before the files are sent (a running title holds them) and again to start the app
(tools\xbdm_run.py). The run ends when the app has ended (the host logs "exit: status") or after -Seconds; the log
(default.log), the debug output and the app's out folder are copied to -Out.

Uses Devkit, Xextool and Python from tools\Configure.ps1.

.EXAMPLE
.\tools\Run-OnDevkit.ps1 -Package samples\ui\HelloApp\bin\Release\xbox -Name HelloApp -Seconds 60
#>
param(
    [Parameter(Mandatory)][string]$Package,
    [Parameter(Mandatory)][string]$Name,
    [int]$Seconds = 300,
    [string]$Out = (Join-Path (Get-Location) "devkit-$Name")
)
$ErrorActionPreference = 'Stop'
$config = Join-Path $PSScriptRoot 'Config.ps1'
$devkit = & $config Devkit
$xextool = & $config Xextool
$python = & $config Python
$Package = (Resolve-Path $Package).Path
$staged = Join-Path ([IO.Path]::GetTempPath()) "adk360-devkit-$Name"
if (Test-Path $staged) { Remove-Item -Recurse -Force $staged }
New-Item -ItemType Directory $staged | Out-Null
Get-ChildItem $Package -Exclude out, *.log, default.xex | Copy-Item -Destination $staged -Recurse
& $xextool -r a -m d -o (Join-Path $staged 'default.xex') (Join-Path $Package 'default.xex') | Out-Null
if ($LASTEXITCODE) { throw 'xextool failed' }
# The devkit's kernel refuses every unconverted module, not only the title: a title DLL such as adkmedia.dll (a XEX,
# unlike the app's .NET assemblies) fails to load as it is, so it gets converted too.
Get-ChildItem $staged -Recurse -File -Filter *.dll | Where-Object {
    $stream = [IO.File]::OpenRead($_.FullName)
    try { $magic = [byte[]]::new(4); $null = $stream.Read($magic, 0, 4) } finally { $stream.Dispose() }
    [Text.Encoding]::ASCII.GetString($magic) -eq 'XEX2'
} | ForEach-Object {
    $converted = "$($_.FullName).devkit"
    & $xextool -r a -m d -o $converted $_.FullName | Out-Null
    if ($LASTEXITCODE) { throw "xextool failed on $($_.Name)" }
    Move-Item -Force $converted $_.FullName
}
& $python (Join-Path $PSScriptRoot 'xbdm_run.py') $devkit $staged "HDD:\Apps\$Name" $Out --timeout $Seconds
if ($LASTEXITCODE) { throw 'the devkit run failed' }
$log = Join-Path $Out 'default.log'
if (Test-Path $log) { Get-Content $log }
