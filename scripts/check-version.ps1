# Fails the build when any versioned file disagrees with VERSION (single source of truth).
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$version = (Get-Content (Join-Path $root 'VERSION') -Raw).Trim()
# Version scheme is Major.Minor (0.01, 0.02, ...) — two parts; the old
# x.y.z form is still accepted so the gate never blocks a valid version.
if ($version -notmatch '^\d+\.\d+(\.\d+)?$') { throw "VERSION is not a valid version (expected x.y or x.y.z): '$version'" }
# The 4-part Windows form (AssemblyVersion/FileVersion) is the display
# version padded with .0: 0.01 -> 0.1.0.0, 1.1.0 -> 1.1.0.0.
$pv = [System.Version]$version
$b = if ($pv.Build -lt 0) { 0 } else { $pv.Build }
$r = if ($pv.Revision -lt 0) { 0 } else { $pv.Revision }
$v4 = "$($pv.Major).$($pv.Minor).$b.$r"

$csproj = Get-Content (Join-Path $root 'src\OutlookAccountManager\OutlookAccountManager.csproj') -Raw
if ($csproj -notmatch "<Version>$([regex]::Escape($version))</Version>") { throw "csproj <Version> does not match VERSION ($version)" }
if ($csproj -notmatch "<AssemblyVersion>$([regex]::Escape($v4))</AssemblyVersion>") { throw "csproj <AssemblyVersion> does not match VERSION ($version -> $v4)" }
if ($csproj -notmatch "<FileVersion>$([regex]::Escape($v4))</FileVersion>") { throw "csproj <FileVersion> does not match VERSION ($version -> $v4)" }

$appVersion = Get-Content (Join-Path $root 'src\OutlookAccountManager\AppVersion.cs') -Raw
if ($appVersion -notmatch "Current = `"$([regex]::Escape($version))`"") { throw "AppVersion.Current does not match VERSION ($version)" }
if ($appVersion -notmatch "Display = `"v$([regex]::Escape($version))`"") { throw "AppVersion.Display does not match VERSION ($version) (expected `"v$version`")" }

$iss = Get-Content (Join-Path $root 'installer\OutlookAccountManager.iss') -Raw
if ($iss -notmatch "#define MyAppVersion `"$([regex]::Escape($version))`"") { throw "Installer AppVersion does not match VERSION ($version)" }

$ico = Join-Path $root 'src\OutlookAccountManager\Assets\app.ico'
$b64 = Join-Path $root 'src\OutlookAccountManager\Assets\app.ico.b64'
if (-not (Test-Path $ico) -and -not (Test-Path $b64)) { throw "App icon missing: $ico (or $b64)" }
Write-Host "Version check passed: $version (VERSION, csproj, AppVersion.cs, installer, icon all agree; 4-part form $v4)."
