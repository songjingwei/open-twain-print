param(
    [string]$OutputDir = "artifacts",
    [switch]$SkipFrontendBuild,
    [switch]$SkipInstaller,
    [string]$AppVersion = ""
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

$version = Resolve-PackagedVersion
$publishProps = @("-p:Version=$version", "-p:InformationalVersion=$version")

Write-Host "Publishing OpenTwainPrint.Agent (net10.0, win-x64, self-contained, version $version)..."
dotnet publish (Join-Path $repoRoot "src\OpenTwainPrint.Agent") `
    -c Release `
    -f net10.0 `
    -r win-x64 `
    --self-contained `
    -o $publishDir `
    @publishProps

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
    -o $desktopDir `
    @publishProps

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

$extraFiles = @(
    (Join-Path $repoRoot "LICENSE"),
    (Join-Path $repoRoot "NOTICE"),
    (Join-Path $repoRoot "THIRD-PARTY-NOTICES.md"),
    (Join-Path $repoRoot "tools\install-autostart.ps1"),
    (Join-Path $repoRoot "tools\uninstall-autostart.ps1"),
    (Join-Path $repoRoot "tools\start-agent.vbs")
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
    (Join-Path $publishDir "LICENSE"),
    (Join-Path $publishDir "NOTICE"),
    (Join-Path $publishDir "THIRD-PARTY-NOTICES.md"),
    (Join-Path $publishDir "install-autostart.ps1"),
    (Join-Path $publishDir "uninstall-autostart.ps1"),
    (Join-Path $publishDir "start-agent.vbs")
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

$stripScript = Join-Path $repoRoot "tools\strip-publish-dir.ps1"
Write-Host "Stripping debug symbols, dump helpers, and console source maps from publish dir..."
& $stripScript -Path $publishDir

Write-Host "Verified: OpenTwainPrint.Agent.exe, desktop/OpenTwainPrint.Desktop.exe, wwwroot/index.html, NAPS2.Worker.exe, $($pdfium.FullName)"

$signScript = Join-Path $repoRoot "tools\sign-win.ps1"
Write-Host "Authenticode (optional; skips when no Windows cert is configured)..."
& $signScript -Path @($publishDir)
if ($LASTEXITCODE -ne 0) {
    throw "sign-win.ps1 failed with exit code $LASTEXITCODE"
}

New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
Compress-Archive -Path (Join-Path $publishDir "*") -DestinationPath $zipPath -Force

$zip = Get-Item -LiteralPath $zipPath
Write-Host "Package: $($zip.FullName)"
Write-Host ("Size: {0:N2} MB ({1} bytes)" -f ($zip.Length / 1MB), $zip.Length)

$headlessPublishDir = Join-Path $OutputDir "win-x64-headless\OpenTwainPrint"
$headlessZipPath = Join-Path $OutputDir "OpenTwainPrint-win-x64-headless.zip"
if (Test-Path -LiteralPath $headlessPublishDir) {
    Remove-Item -LiteralPath $headlessPublishDir -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $headlessPublishDir | Out-Null
Write-Host "Copying Agent payload without desktop/ for headless package..."
Copy-Item -Path (Join-Path $publishDir "*") -Destination $headlessPublishDir -Recurse -Force
$headlessDesktop = Join-Path $headlessPublishDir "desktop"
if (Test-Path -LiteralPath $headlessDesktop) {
    Remove-Item -LiteralPath $headlessDesktop -Recurse -Force
}
if (Test-Path -LiteralPath $headlessDesktop) {
    throw "Headless payload still contains desktop/"
}
Compress-Archive -Path (Join-Path $headlessPublishDir "*") -DestinationPath $headlessZipPath -Force
$headlessZip = Get-Item -LiteralPath $headlessZipPath
Write-Host "Package: $($headlessZip.FullName)"
Write-Host ("Size: {0:N2} MB ({1} bytes)" -f ($headlessZip.Length / 1MB), $headlessZip.Length)

if ($SkipInstaller) {
    Write-Host "Skipping Inno Setup installer (-SkipInstaller)."
    return
}

function Find-ISCC {
    $cmd = Get-Command iscc.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $candidates = @(
        (Join-Path ${env:ProgramFiles(x86)} "Inno Setup 6\ISCC.exe"),
        (Join-Path $env:ProgramFiles "Inno Setup 6\ISCC.exe"),
        (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe")
    )
    foreach ($c in $candidates) {
        if ($c -and (Test-Path -LiteralPath $c -PathType Leaf)) { return $c }
    }
    return $null
}

function Resolve-PackagedVersion {
    if (-not [string]::IsNullOrWhiteSpace($AppVersion)) { return $AppVersion.TrimStart("v") }
    if (-not [string]::IsNullOrWhiteSpace($env:OTP_APP_VERSION)) { return $env:OTP_APP_VERSION.TrimStart("v") }
    try {
        $tag = & git -C $repoRoot describe --tags --abbrev=0 2>$null
        if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($tag)) {
            return ([string]$tag).Trim().TrimStart("v")
        }
    }
    catch {
        # no git / no tags
    }
    return "0.0.0"
}

$iscc = Find-ISCC
if (-not $iscc) {
    $msg = "ISCC.exe not found (install Inno Setup 6). Zip was built; setup.exe was skipped."
    if ($env:OTP_REQUIRE_INSTALLER -eq "1") {
        throw $msg
    }
    Write-Warning $msg
    return
}

$iss = Join-Path $repoRoot "tools\win-installer.iss"

function Invoke-ISCC([string]$Source, [string]$BaseName, [string[]]$Defines) {
    $setupPath = Join-Path $OutputDir "$BaseName.exe"
    Write-Host "Compiling $BaseName.exe with $iscc (version $version)..."
    $args = @("/DMyAppVersion=$version", "/DSourceDir=$Source", "/DOutputDir=$OutputDir") + $Defines + @($iss)
    & $iscc @args
    if ($LASTEXITCODE -ne 0) {
        throw "ISCC failed with exit code $LASTEXITCODE ($BaseName)"
    }
    if (-not (Test-Path -LiteralPath $setupPath -PathType Leaf)) {
        throw "Installer was not produced: $setupPath"
    }
    & $signScript -Path @($setupPath)
    if ($LASTEXITCODE -ne 0) {
        throw "sign-win.ps1 failed for installer with exit code $LASTEXITCODE ($BaseName)"
    }
    $setup = Get-Item -LiteralPath $setupPath
    Write-Host "Installer: $($setup.FullName)"
    Write-Host ("Size: {0:N2} MB ({1} bytes)" -f ($setup.Length / 1MB), $setup.Length)
}

Invoke-ISCC -Source $publishDir -BaseName "OpenTwainPrint-win-x64-setup" -Defines @()
Invoke-ISCC -Source $headlessPublishDir -BaseName "OpenTwainPrint-win-x64-headless-setup" -Defines @("/DHeadlessFlavor=1")
