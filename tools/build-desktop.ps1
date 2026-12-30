param(
    [Parameter(Mandatory = $true)][string]$Goos,
    [Parameter(Mandatory = $true)][string]$Goarch,
    [Parameter(Mandatory = $true)][string]$DestDir
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$src = Join-Path $repoRoot "src\desktop"
if (-not [System.IO.Path]::IsPathRooted($DestDir)) {
    $DestDir = Join-Path $repoRoot $DestDir
}
$DestDir = [System.IO.Path]::GetFullPath($DestDir)
New-Item -ItemType Directory -Force -Path $DestDir | Out-Null
$bin = if ($Goos -eq "windows") { "OpenTwainPrint.Desktop.exe" } else { "OpenTwainPrint.Desktop" }
$out = Join-Path $DestDir $bin
$linkerFlags = if ($Goos -eq "windows") { "-s -w -H=windowsgui" } else { "-s -w" }

Write-Host "Building desktop shell ($Goos/$Goarch) -> $out"
$env:CGO_ENABLED = "0"
$env:GOOS = $Goos
$env:GOARCH = $Goarch
Push-Location $src
try {
    go build -trimpath "-ldflags=$linkerFlags" -o $out .
    if ($LASTEXITCODE -ne 0) {
        throw "go build desktop failed with exit code $LASTEXITCODE"
    }
}
finally {
    Pop-Location
    Remove-Item Env:GOOS -ErrorAction SilentlyContinue
    Remove-Item Env:GOARCH -ErrorAction SilentlyContinue
    Remove-Item Env:CGO_ENABLED -ErrorAction SilentlyContinue
}
