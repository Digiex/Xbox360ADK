<#
.SYNOPSIS
Builds UpdaterCheck as two versions and stages the update the console test does: bin\staged is version 1.0.0's
package with version 2.0.0's unpacked in its _update folder, planner and all.

.DESCRIPTION
Run bin\staged on the console (tools\Run-OnDevkit.ps1 -Package tests\UpdaterCheck\bin\staged), or in xenia
(tools\Test-XboxApp.ps1), where no file can be renamed and every job fails at its first move. Version 1.0.0 puts 2.0.0
in place and starts again; the log, default.log beside default.xex, then has a line "UpdaterCheck: PASS ..." or
"UpdaterCheck: FAIL ..." for each thing checked, and updater\updater.log what updater.xex did.

.EXAMPLE
.\tests\UpdaterCheck\Stage.ps1
#>
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
dotnet build (Join-Path $here 'Planner\Planner.csproj') -c Release -nologo -v:q | Out-Null
if ($LASTEXITCODE) { throw 'building the planner failed' }
$staged = Join-Path $here 'bin\staged'
if (Test-Path $staged) { Remove-Item -Recurse -Force $staged }
foreach ($version in '1.0.0', '2.0.0') {
    dotnet build (Join-Path $here 'UpdaterCheck.csproj') -c Release "-p:Version=$version" -p:UpdaterCheckPlanner=true -nologo -v:q | Out-Null
    if ($LASTEXITCODE) { throw "building version $version failed" }
    $to = if ($version -eq '1.0.0') { $staged } else { Join-Path $staged '_update' }
    Copy-Item -Recurse (Join-Path $here 'bin\Release\xbox') $to
}
"staged in ${staged}: version 1.0.0, with 2.0.0 in _update"
