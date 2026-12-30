param(
    [Parameter(Mandatory = $true)][string]$Goos,
    [Parameter(Mandatory = $true)][string]$Goarch,
    [Parameter(Mandatory = $true)][string]$DestDir
)
$ErrorActionPreference = 'Stop'
if (-not [System.IO.Path]::IsPathRooted($DestDir)) {
    $DestDir = Join-Path (Split-Path $PSScriptRoot -Parent) $DestDir
}
node (Join-Path $PSScriptRoot 'build-desktop.mjs') $Goos $Goarch $DestDir
if ($LASTEXITCODE -ne 0) { throw "MyGo desktop build failed ($LASTEXITCODE)" }
