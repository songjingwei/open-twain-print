param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA "OpenTwainPrint\app"),
    [switch]$RemoveFiles,
    [switch]$RemoveData
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

# Removes the same HKCU Run entry used for GUI and -Headless; neither mode is a Windows service / Session 0.
$runKeyPath = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
$runValueName = "OpenTwainPrintAgent"

if (Test-Path -LiteralPath $runKeyPath) {
    $existing = Get-ItemProperty -Path $runKeyPath -Name $runValueName -ErrorAction SilentlyContinue
    if ($null -ne $existing) {
        Remove-ItemProperty -Path $runKeyPath -Name $runValueName
        Write-Host "Removed autostart entry: $runKeyPath\$runValueName"
    }
    else {
        Write-Host "Autostart entry not found (already removed)."
    }
}

$procs = @(Get-Process -Name "OpenTwainPrint.Agent" -ErrorAction SilentlyContinue)
if ($procs.Count -gt 0) {
    Write-Host "Stopping OpenTwainPrint.Agent process(es)..."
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
else {
    Write-Host "OpenTwainPrint.Agent is not running."
}

if ($RemoveFiles) {
    $resolvedInstall = [System.IO.Path]::GetFullPath($InstallDir)
    if (Test-Path -LiteralPath $resolvedInstall) {
        Write-Host "Removing application files: $resolvedInstall"
        Remove-Item -LiteralPath $resolvedInstall -Recurse -Force
    }
}

if ($RemoveData) {
    $dataDir = if (-not [string]::IsNullOrWhiteSpace($env:OTP_DATA_DIR)) {
        [System.IO.Path]::GetFullPath($env:OTP_DATA_DIR)
    }
    else {
        Join-Path $env:LOCALAPPDATA "OpenTwainPrint"
    }

    if (Test-Path -LiteralPath $dataDir) {
        Write-Host "Removing data directory: $dataDir"
        Remove-Item -LiteralPath $dataDir -Recurse -Force
    }
}

Write-Host "Uninstall complete."
