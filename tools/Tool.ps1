# The kit's tool (msbuild\Adk360.Build: adk360 run, devkit, aot, configure), for the scripts here (dot-source it):
# Invoke-Adk360 runs it, building it first in a clone.

function Get-Adk360Tool {
    $packaged = Join-Path $PSScriptRoot 'build\Adk360.Build.dll'
    if (Test-Path $packaged) { return $packaged }
    $kit = Split-Path -Parent $PSScriptRoot
    $built = Join-Path $kit 'msbuild\Adk360.Build\bin\Release\net10.0\Adk360.Build.dll'
    $sources = @(Get-ChildItem (Join-Path $kit 'msbuild\Adk360.Build') -Filter *.cs) +
        @(Get-ChildItem (Join-Path $kit 'library\Adk360.NativeImages') -Filter *.cs)
    if (-not (Test-Path $built) -or ($sources | Where-Object { $_.LastWriteTimeUtc -gt (Get-Item $built).LastWriteTimeUtc })) {
        & { $ErrorActionPreference = 'Continue'; dotnet build (Join-Path $kit 'msbuild\Adk360.Build\Adk360.Build.csproj') -c Release -nologo -v:q } | Out-Null
        if ($LASTEXITCODE) { throw 'building msbuild\Adk360.Build failed' }
    }
    $built
}

# Runs the tool with these arguments, its output passed on; stops when it fails.
function Invoke-Adk360 {
    $tool = Get-Adk360Tool
    # The arguments by name: inside the script block, $args would be the block's own (none).
    $arguments = $args
    & { $ErrorActionPreference = 'Continue'; dotnet $tool @arguments }
    if ($LASTEXITCODE) { throw "adk360 $($args[0]) failed" }
}
