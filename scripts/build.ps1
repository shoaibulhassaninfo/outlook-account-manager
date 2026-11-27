# Builds the app on Windows. Run from the repo root: powershell -ExecutionPolicy Bypass -File scripts\build.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
.\scripts\check-version.ps1
dotnet publish src\OutlookAccountManager\OutlookAccountManager.csproj -c Release -o src\OutlookAccountManager\bin\Release\net8.0-windows\publish --self-contained false
$exe = 'src\OutlookAccountManager\bin\Release\net8.0-windows\publish\OutlookAccountManager.exe'
if (-not (Test-Path $exe)) { throw "Build failed: exe not found at $exe" }
$info = (Get-Item $exe).VersionInfo
if ([string]::IsNullOrEmpty($info.FileVersion)) { throw "Build failed: exe has no version info" }
Write-Host "Build OK: $exe ($($info.FileVersion))"
Get-FileHash $exe -Algorithm SHA256 | Format-List
