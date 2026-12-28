param(
    [string]$SourceDir = "",
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA "OpenTwainPrint\app"),
    [switch]$InPlace,
    [switch]$NoStart,
    [string]$DataDir = "",
    [Nullable[int]]$RetentionDays = $null,
    # Headless is still a current-user login-session process (HKCU Run), not a Windows service / Session 0.
    [switch]$Headless
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$runKeyPath = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
$runValueName = "OpenTwainPrintAgent"

function Resolve-SourceDirectory {
    param([string]$Requested)

    if (-not [string]::IsNullOrWhiteSpace($Requested)) {
        return (Resolve-Path -LiteralPath $Requested).Path
    }

    if (Test-Path -LiteralPath (Join-Path $PSScriptRoot "OpenTwainPrint.Agent.exe") -PathType Leaf) {
        return $PSScriptRoot
    }

    $repoPublish = Join-Path $PSScriptRoot "..\artifacts\win-x64\OpenTwainPrint"
    if (Test-Path -LiteralPath (Join-Path $repoPublish "OpenTwainPrint.Agent.exe") -PathType Leaf) {
        return (Resolve-Path -LiteralPath $repoPublish).Path
    }

    throw "Cannot locate OpenTwainPrint.Agent.exe. Run from the extracted package directory or pass -SourceDir."
}

function Stop-RunningAgent {
    $procs = @(Get-Process -Name "OpenTwainPrint.Agent" -ErrorAction SilentlyContinue)
    if ($procs.Count -eq 0) {
        return
    }
    Write-Host "Stopping running OpenTwainPrint.Agent process(es)..."
    foreach ($proc in $procs) {
        try {
            $proc.Kill()
            $proc.WaitForExit(5000) | Out-Null
        }
        catch {
            Write-Warning "Failed to stop PID $($proc.Id): $_"
        }
    }
}

$resolvedSource = Resolve-SourceDirectory -Requested $SourceDir
$targetDir = if ($InPlace) { $resolvedSource } else { [System.IO.Path]::GetFullPath($InstallDir) }

if ($RetentionDays -ne $null -and $RetentionDays -lt 0) {
    throw "RetentionDays must be >= 0."
}

Stop-RunningAgent

if ($targetDir -ne $resolvedSource) {
    Write-Host "Installing OpenTwainPrint to: $targetDir"
    New-Item -ItemType Directory -Force -Path $targetDir | Out-Null
    Copy-Item -Path (Join-Path $resolvedSource "*") -Destination $targetDir -Recurse -Force
}
else {
    Write-Host "Registering OpenTwainPrint in place: $targetDir"
}

$exePath = Join-Path $targetDir "OpenTwainPrint.Agent.exe"
if (-not (Test-Path -LiteralPath $exePath -PathType Leaf)) {
    throw "Missing executable after install: $exePath"
}

# Generate a lightweight launcher script so startup runs in the user session without a console window.
$launcherLines = @(
    '$ErrorActionPreference = "Stop"',
    'if (Get-Process -Name "OpenTwainPrint.Agent" -ErrorAction SilentlyContinue) { exit 0 }'
)

if (-not [string]::IsNullOrWhiteSpace($DataDir)) {
    $escapedDataDir = ([System.IO.Path]::GetFullPath($DataDir)).Replace("'", "''")
    $launcherLines += "`$env:OTP_DATA_DIR = '$escapedDataDir'"
}
if ($RetentionDays -ne $null) {
    $launcherLines += "`$env:OTP_RETENTION_DAYS = '$RetentionDays'"
}
if ($Headless) {
    $launcherLines += "`$env:OTP_HEADLESS = '1'"
}

$escapedExe = $exePath.Replace("'", "''")
$escapedDir = $targetDir.Replace("'", "''")
$launcherLines += "Start-Process -FilePath '$escapedExe' -WorkingDirectory '$escapedDir' -WindowStyle Hidden"

$launcherPath = Join-Path $targetDir "start-agent.ps1"
Set-Content -LiteralPath $launcherPath -Value ($launcherLines -join "`r`n") -Encoding UTF8

New-Item -Path $runKeyPath -Force | Out-Null
$runCommand = "powershell.exe -NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$launcherPath`""
Set-ItemProperty -Path $runKeyPath -Name $runValueName -Value $runCommand

Write-Host "Registered user-login autostart: $runKeyPath\$runValueName"

if (-not $NoStart) {
    Write-Host "Starting OpenTwainPrint.Agent..."
    & powershell.exe -NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -File $launcherPath

    $healthy = $false
    for ($i = 0; $i -lt 20; $i++) {
        Start-Sleep -Milliseconds 300
        try {
            $resp = Invoke-RestMethod -Uri "http://127.0.0.1:19876/api/v1/health" -TimeoutSec 2
            if ($resp) {
                $healthy = $true
                break
            }
        }
        catch {
            # Wait for startup
        }
    }

    if ($healthy) {
        Write-Host "OpenTwainPrint.Agent is running at http://127.0.0.1:19876/"
    }
    else {
        Write-Warning "Agent process was launched, but health check did not respond within 6s. Check if port 19876 is occupied or HTTPS is configured."
    }
}
