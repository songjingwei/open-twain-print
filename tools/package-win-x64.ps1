param(
    [string]$OutputDir = "artifacts",
    [switch]$SkipFrontendBuild
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
Set-Location $repoRoot

if (-not [System.IO.Path]::IsPathRooted($OutputDir)) {
    $OutputDir = Join-Path $repoRoot $OutputDir
}
$OutputDir = [System.IO.Path]::GetFullPath($OutputDir)
$publishDir = Join-Path $OutputDir "win-x64\OpenTwainPrint"
$zipPath = Join-Path $OutputDir "OpenTwainPrint-win-x64.zip"

if (-not $SkipFrontendBuild) {
    Write-Host "Building frontend (pnpm build)..."
    pnpm build
    if ($LASTEXITCODE -ne 0) {
        throw "pnpm build failed with exit code $LASTEXITCODE"
    }
}
else {
    Write-Host "Skipping frontend build."
}

if (Test-Path -LiteralPath $publishDir) {
    Write-Host "Cleaning existing publish directory: $publishDir"
    Remove-Item -LiteralPath $publishDir -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $publishDir | Out-Null

Write-Host "Publishing OpenTwainPrint.Agent (net10.0, win-x64, self-contained)..."
dotnet publish (Join-Path $repoRoot "src\OpenTwainPrint.Agent") `
    -c Release `
    -f net10.0 `
    -r win-x64 `
    --self-contained `
    -o $publishDir

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish Agent failed with exit code $LASTEXITCODE"
}

$desktopDir = Join-Path $publishDir "desktop"
Write-Host "Publishing OpenTwainPrint.Desktop beside Agent ($desktopDir)..."
dotnet publish (Join-Path $repoRoot "src\OpenTwainPrint.Desktop") `
    -c Release `
    -f net10.0 `
    -r win-x64 `
    --self-contained `
    -o $desktopDir

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

$extraFiles = @(
    (Join-Path $repoRoot "THIRD-PARTY-NOTICES.md"),
    (Join-Path $repoRoot "tools\install-autostart.ps1"),
    (Join-Path $repoRoot "tools\uninstall-autostart.ps1")
)
foreach ($extra in $extraFiles) {
    if (-not (Test-Path -LiteralPath $extra -PathType Leaf)) {
        Write-Error "Missing packaging asset: $extra"
        exit 1
    }
    Copy-Item -LiteralPath $extra -Destination $publishDir -Force
}

$requiredFiles = @(
    (Join-Path $publishDir "OpenTwainPrint.Agent.exe"),
    (Join-Path $publishDir "desktop\OpenTwainPrint.Desktop.exe"),
    (Join-Path $publishDir "wwwroot\index.html"),
    (Join-Path $publishDir "NAPS2.Worker.exe"),
    (Join-Path $publishDir "THIRD-PARTY-NOTICES.md"),
    (Join-Path $publishDir "install-autostart.ps1"),
    (Join-Path $publishDir "uninstall-autostart.ps1")
)

foreach ($file in $requiredFiles) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) {
        Write-Error "Missing required file: $file"
        exit 1
    }
}

$pdfium = Get-ChildItem -LiteralPath $publishDir -Recurse -Filter "pdfium.dll" -File -ErrorAction SilentlyContinue |
    Select-Object -First 1

if (-not $pdfium) {
    Write-Error "Missing required file: pdfium.dll (searched recursively under $publishDir)"
    exit 1
}

Write-Host "Verified: OpenTwainPrint.Agent.exe, desktop/OpenTwainPrint.Desktop.exe, wwwroot/index.html, NAPS2.Worker.exe, $($pdfium.FullName)"

New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
Compress-Archive -Path (Join-Path $publishDir "*") -DestinationPath $zipPath -Force

$zip = Get-Item -LiteralPath $zipPath
Write-Host "Package: $($zip.FullName)"
Write-Host ("Size: {0:N2} MB ({1} bytes)" -f ($zip.Length / 1MB), $zip.Length)
