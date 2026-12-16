# SofTer-Pro - installer for Revit 2021
# Usage (from this folder):
#   powershell -ExecutionPolicy Bypass -File .\Install-SheetOut.ps1            # install
#   powershell -ExecutionPolicy Bypass -File .\Install-SheetOut.ps1 -Uninstall # remove
param(
    [string]$RevitVersion = "2021",
    [switch]$Uninstall
)
$ErrorActionPreference = 'Stop'

$addinRoot = Join-Path $env:APPDATA "Autodesk\Revit\Addins\$RevitVersion"
$target    = Join-Path $addinRoot "SheetOut"
$manifest  = Join-Path $addinRoot "SofTerPro.addin"

if ($Uninstall) {
    if (Test-Path $manifest) { Remove-Item $manifest -Force }
    if (Test-Path $target)   { Remove-Item $target -Recurse -Force }
    Write-Host "SheetOut removed from Revit $RevitVersion." -ForegroundColor Green
    return
}

$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$bin  = Join-Path $here "SheetOut\bin\x64\Release"
$dll  = Join-Path $bin "SofTerPro.dll"

if (-not (Test-Path $dll)) {
    throw "SofTerPro.dll not found in $bin. Build the project first (see README.md)."
}

if (Get-Process Revit -ErrorAction SilentlyContinue) {
    Write-Warning "Revit is running. Close it before installing, otherwise the DLL may be locked."
}

New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item $dll $target -Force
$pdb = Join-Path $bin "SofTerPro.pdb"
if (Test-Path $pdb) { Copy-Item $pdb $target -Force }
Copy-Item (Join-Path $here "SheetOut\SofTerPro.addin") $manifest -Force

Write-Host "SheetOut installed for Revit $RevitVersion:" -ForegroundColor Green
Write-Host "  $manifest"
Write-Host "  $target\SofTerPro.dll"
Write-Host "Start Revit and look for the 'KCD' tab > Export > SheetOut."
