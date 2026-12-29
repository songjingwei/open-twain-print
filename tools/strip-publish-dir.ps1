param(
    [Parameter(Mandatory = $true)]
    [string]$Path
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

if (-not (Test-Path -LiteralPath $Path -PathType Container)) {
    throw "Publish directory not found: $Path"
}

$removed = 0
$bytes = [long]0

function Remove-Published([string]$Filter, [switch]$Recurse) {
    $items = Get-ChildItem -LiteralPath $Path -Filter $Filter -File -Recurse:$Recurse -ErrorAction SilentlyContinue
    foreach ($item in $items) {
        $script:bytes += $item.Length
        $script:removed++
        Remove-Item -LiteralPath $item.FullName -Force
    }
}

Remove-Published "*.pdb" -Recurse
Remove-Published "*.mdb" -Recurse
Remove-Published "createdump.exe" -Recurse
Remove-Published "createdump" -Recurse
Remove-Published "mscordaccore.dll" -Recurse
Remove-Published "mscordaccore_*.dll" -Recurse
Remove-Published "mscordbi.dll" -Recurse
Remove-Published "Microsoft.DiaSymReader.Native*.dll" -Recurse
Remove-Published "*.staticwebassets.endpoints.json" -Recurse
Remove-Published "web.config"

$wwwroot = Join-Path $Path "wwwroot"
if (Test-Path -LiteralPath $wwwroot -PathType Container) {
    Get-ChildItem -LiteralPath $wwwroot -Recurse -File -ErrorAction SilentlyContinue |
        Where-Object {
            $_.Name.EndsWith(".map", [StringComparison]::OrdinalIgnoreCase) -or
            $_.Name.EndsWith(".map.gz", [StringComparison]::OrdinalIgnoreCase) -or
            $_.Name.EndsWith(".map.br", [StringComparison]::OrdinalIgnoreCase) -or
            $_.Name.EndsWith(".js.gz", [StringComparison]::OrdinalIgnoreCase) -or
            $_.Name.EndsWith(".js.br", [StringComparison]::OrdinalIgnoreCase) -or
            $_.Name.EndsWith(".mjs.gz", [StringComparison]::OrdinalIgnoreCase) -or
            $_.Name.EndsWith(".mjs.br", [StringComparison]::OrdinalIgnoreCase) -or
            $_.Name.EndsWith(".css.gz", [StringComparison]::OrdinalIgnoreCase) -or
            $_.Name.EndsWith(".css.br", [StringComparison]::OrdinalIgnoreCase) -or
            $_.Name.EndsWith(".html.gz", [StringComparison]::OrdinalIgnoreCase) -or
            $_.Name.EndsWith(".html.br", [StringComparison]::OrdinalIgnoreCase)
        } |
        ForEach-Object {
            $script:bytes += $_.Length
            $script:removed++
            Remove-Item -LiteralPath $_.FullName -Force
        }
}

Get-ChildItem -LiteralPath $Path -Filter "*.xml" -File -Recurse -ErrorAction SilentlyContinue |
    Where-Object {
        $dll = [System.IO.Path]::ChangeExtension($_.FullName, ".dll")
        Test-Path -LiteralPath $dll -PathType Leaf
    } |
    ForEach-Object {
        $script:bytes += $_.Length
        $script:removed++
        Remove-Item -LiteralPath $_.FullName -Force
    }

Write-Host ("Stripped {0} files ({1:N2} MB) from {2}" -f $removed, ($bytes / 1MB), $Path)
