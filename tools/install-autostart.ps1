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

$vbsPath = Join-Path $targetDir "start-agent.vbs"
if (-not (Test-Path -LiteralPath $vbsPath -PathType Leaf)) {
    $bundledVbs = Join-Path $resolvedSource "start-agent.vbs"
    if (Test-Path -LiteralPath $bundledVbs -PathType Leaf) {
        Copy-Item -LiteralPath $bundledVbs -Destination $vbsPath -Force
    }
    else {
        throw "Missing start-agent.vbs (expected next to OpenTwainPrint.Agent.exe)."
    }
}

$envLines = @()
if (-not [string]::IsNullOrWhiteSpace($DataDir)) {
    $envLines += ("OTP_DATA_DIR=" + [System.IO.Path]::GetFullPath($DataDir))
}
if ($RetentionDays -ne $null) {
    $envLines += "OTP_RETENTION_DAYS=$RetentionDays"
}
$envPath = Join-Path $targetDir "otp-user.env"
if ($envLines.Count -gt 0) {
    Set-Content -LiteralPath $envPath -Value ($envLines -join "`r`n") -Encoding ASCII
}
elseif (Test-Path -LiteralPath $envPath) {
    Remove-Item -LiteralPath $envPath -Force
}

New-Item -Path $runKeyPath -Force | Out-Null
$wscript = Join-Path $env:SystemRoot "System32\wscript.exe"
$runCommand = if ($Headless) {
    "`"$wscript`" //B //nologo `"$vbsPath`" headless"
}
else {
    "`"$wscript`" //B //nologo `"$vbsPath`""
}
Set-ItemProperty -Path $runKeyPath -Name $runValueName -Value $runCommand

Write-Host "Registered user-login autostart: $runKeyPath\$runValueName"

if (-not $NoStart) {
    Write-Host "Starting OpenTwainPrint.Agent..."
    if ($Headless) {
        & $wscript //B //nologo $vbsPath headless
    }
    else {
        & $wscript //B //nologo $vbsPath
    }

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
