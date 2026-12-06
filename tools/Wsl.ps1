# Helpers for the tools that link in WSL (dot-source it).

# A Windows path as WSL sees it: C:\a\b -> /mnt/c/a/b.
function ConvertTo-WslPath([string]$Path) {
    $full = [IO.Path]::GetFullPath($Path)
    '/mnt/' + $full.Substring(0, 1).ToLower() + ($full.Substring(2) -replace '\\', '/')
}

# Runs a bash script in the WSL distribution (the default one when $Distro is empty); stops when it fails.
function Invoke-Wsl([string]$Distro, [string]$Script) {
    $distroArgs = if ($Distro) { @('-d', $Distro) } else { @() }
    wsl.exe @distroArgs --exec bash -c $Script
    if ($LASTEXITCODE) { throw "WSL: the script failed ($LASTEXITCODE): $Script" }
}
