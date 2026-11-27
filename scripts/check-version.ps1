# Fails the build when any versioned file disagrees with VERSION (single source of truth).
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$version = (Get-Content (Join-Path $root 'VERSION') -Raw).Trim()
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "VERSION is not a valid x.y.z version: '$version'" }

$csproj = Get-Content (Join-Path $root 'src\OutlookAccountManager\OutlookAccountManager.csproj') -Raw
if ($csproj -notmatch "<Version>$([regex]::Escape($version))</Version>") { throw "csproj <Version> does not match VERSION ($version)" }

$appVersion = Get-Content (Join-Path $root 'src\OutlookAccountManager\AppVersion.cs') -Raw
if ($appVersion -notmatch "Current = `"$([regex]::Escape($version))`"") { throw "AppVersion.Current does not match VERSION ($version)" }

$iss = Get-Content (Join-Path $root 'installer\OutlookAccountManager.iss') -Raw
if ($iss -notmatch "#define MyAppVersion `"$([regex]::Escape($version))`"") { throw "Installer AppVersion does not match VERSION ($version)" }

$ico = Join-Path $root 'src\OutlookAccountManager\Assets\app.ico'
if (-not (Test-Path $ico)) { throw "App icon missing: $ico" }
Write-Host "Version check passed: $version (VERSION, csproj, AppVersion.cs, installer, icon all agree)."
