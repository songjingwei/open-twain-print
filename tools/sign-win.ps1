param(
    [Parameter(Mandatory = $true)]
    [string[]]$Path,
    [string]$PfxPath = $env:WINDOWS_CERT_PFX_PATH,
    [string]$PfxPassword = $env:WINDOWS_CERT_PASSWORD,
    [string]$Thumbprint = $env:WINDOWS_SIGN_THUMBPRINT,
    [string]$TimestampUrl = $(if ($env:WINDOWS_TIMESTAMP_URL) { $env:WINDOWS_TIMESTAMP_URL } else { "http://timestamp.digicert.com" })
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

function Find-SignTool {
    $cmd = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($cmd) {
        return $cmd.Source
    }

    $kits = Join-Path ${env:ProgramFiles(x86)} "Windows Kits\10\bin"
    if (Test-Path -LiteralPath $kits) {
        $found = Get-ChildItem -LiteralPath $kits -Recurse -Filter "signtool.exe" -ErrorAction SilentlyContinue |
            Where-Object { $_.DirectoryName -match '\\x64$' } |
            Sort-Object FullName -Descending |
            Select-Object -First 1
        if ($found) {
            return $found.FullName
        }
    }

    throw "signtool.exe not found. Install the Windows 10/11 SDK, or add signtool to PATH."
}

# Base64 PFX from CI secret (name only; never commit the blob).
$pfxSecretName = "WINDOWS_CERT_PFX" + "_BASE64"
$pfxBase64 = [Environment]::GetEnvironmentVariable($pfxSecretName)
$tempPfx = $null

if ([string]::IsNullOrWhiteSpace($PfxPath) -and -not [string]::IsNullOrWhiteSpace($pfxBase64)) {
    $tempPfx = Join-Path ([System.IO.Path]::GetTempPath()) ("otp-windows-" + [guid]::NewGuid().ToString("n") + ".pfx")
    [System.IO.File]::WriteAllBytes($tempPfx, [Convert]::FromBase64String($pfxBase64.Trim()))
    $PfxPath = $tempPfx
}

$hasPfx = -not [string]::IsNullOrWhiteSpace($PfxPath)
$hasThumb = -not [string]::IsNullOrWhiteSpace($Thumbprint)

if (-not $hasPfx -and -not $hasThumb) {
    Write-Warning ("No Windows Authenticode certificate configured (WINDOWS_CERT_PFX_PATH / {0} / WINDOWS_SIGN_THUMBPRINT). Leaving binaries unsigned." -f $pfxSecretName)
    exit 0
}

$signTool = Find-SignTool
$targets = [System.Collections.Generic.List[string]]::new()
foreach ($item in $Path) {
    if ([string]::IsNullOrWhiteSpace($item)) { continue }
    if (Test-Path -LiteralPath $item -PathType Leaf) {
        $targets.Add((Resolve-Path -LiteralPath $item).Path)
        continue
    }
    if (Test-Path -LiteralPath $item -PathType Container) {
        $root = (Resolve-Path -LiteralPath $item).Path
        foreach ($name in @("OpenTwainPrint.Agent.exe", "NAPS2.Worker.exe")) {
            $candidate = Join-Path $root $name
            if (Test-Path -LiteralPath $candidate -PathType Leaf) {
                $targets.Add($candidate)
            }
        }
        $desktop = Join-Path $root "desktop\OpenTwainPrint.Desktop.exe"
        if (Test-Path -LiteralPath $desktop -PathType Leaf) {
            $targets.Add($desktop)
        }
        continue
    }
    Write-Warning "Skip missing path: $item"
}

$unique = @($targets | Sort-Object -Unique)
if ($unique.Count -eq 0) {
    Write-Warning "Nothing to sign."
    exit 0
}

Write-Host "Signing $($unique.Count) file(s) with $signTool"

try {
    foreach ($file in $unique) {
        $signArgs = @(
            "sign",
            "/fd", "SHA256",
            "/td", "SHA256",
            "/tr", $TimestampUrl
        )
        if ($hasPfx) {
            $signArgs += @("/f", $PfxPath)
            if (-not [string]::IsNullOrWhiteSpace($PfxPassword)) {
                $signArgs += @("/p", $PfxPassword)
            }
        }
        else {
            $signArgs += @("/sha1", $Thumbprint)
        }
        $signArgs += $file

        & $signTool @signArgs
        if ($LASTEXITCODE -ne 0) {
            throw "signtool failed for $file with exit code $LASTEXITCODE"
        }
        Write-Host "Signed: $file"
    }
}
finally {
    if ($tempPfx -and (Test-Path -LiteralPath $tempPfx)) {
        Remove-Item -LiteralPath $tempPfx -Force -ErrorAction SilentlyContinue
    }
}
