# Validates the Firefox extension port (v0.06, part of the local-first gate).
# 1. extension/manifest.firefox.json parses as JSON, is MV3, its version
#    matches VERSION (app 0.06 -> extension 0.6.0), has
#    browser_specific_settings.gecko.id + strict_min_version, uses
#    background.scripts (Firefox MV3 event page — NOT a service worker),
#    and has NO Chrome-only "key" property.
# 2. Its content_scripts matches + host_permissions match the Chrome
#    manifest.json (no drift between the two ports).
# 3. installer/com.outlookaccountmanager.host.firefox.json parses,
#    type=stdio, name matches, allowed_extensions contains the gecko ID.
# Exit code 1 on any error, 0 when clean.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot)
)
$ErrorActionPreference = 'Stop'
$errors = @()

$version = (Get-Content (Join-Path $Root 'VERSION') -Raw).Trim()
$pv = [System.Version]$version
$extVersion = "$($pv.Major).$($pv.Minor).0"

function Read-Json([string]$path) {
  try { return Get-Content -Raw $path | ConvertFrom-Json }
  catch { $errors += "$path : not valid JSON: $($_.Exception.Message)"; return $null }
}

$chromeManifest = Read-Json (Join-Path $Root 'extension/manifest.json')
$ffManifest = Read-Json (Join-Path $Root 'extension/manifest.firefox.json')
$ffHost = Read-Json (Join-Path $Root 'installer/com.outlookaccountmanager.host.firefox.json')

if ($ffManifest -ne $null) {
  if ($ffManifest.manifest_version -ne 3) { $errors += "manifest.firefox.json : manifest_version must be 3, got '$($ffManifest.manifest_version)'" }
  if ($ffManifest.version -ne $extVersion) { $errors += "manifest.firefox.json : version must be $extVersion (VERSION $version), got '$($ffManifest.version)'" }
  if ($chromeManifest -ne $null -and $chromeManifest.version -ne $extVersion) { $errors += "manifest.json (Chrome) : version must be $extVersion (VERSION $version), got '$($chromeManifest.version)'" }
  $gecko = $ffManifest.browser_specific_settings.gecko
  if ($gecko -eq $null -or [string]::IsNullOrWhiteSpace($gecko.id)) { $errors += "manifest.firefox.json : browser_specific_settings.gecko.id is missing" }
  if ($gecko -ne $null -and [string]::IsNullOrWhiteSpace($gecko.strict_min_version)) { $errors += "manifest.firefox.json : browser_specific_settings.gecko.strict_min_version is missing" }
  if ($ffManifest.background -eq $null -or $ffManifest.background.scripts -eq $null -or $ffManifest.background.scripts.Count -eq 0) {
    $errors += "manifest.firefox.json : background.scripts is missing (Firefox MV3 uses an event page, not a service worker)"
  }
  if ($ffManifest.background -ne $null -and $ffManifest.background.service_worker -ne $null) {
    $errors += "manifest.firefox.json : service_worker is Chrome-only — Firefox uses background.scripts"
  }
  if ($null -ne $ffManifest.PSObject.Properties['key']) { $errors += "manifest.firefox.json : Chrome-only 'key' must not be present (the gecko.id is the stable ID)" }
  if ($chromeManifest -ne $null) {
    $ffMatches = ($ffManifest.content_scripts | ForEach-Object { $_.matches }) -join '|'
    $crMatches = ($chromeManifest.content_scripts | ForEach-Object { $_.matches }) -join '|'
    if ($ffMatches -ne $crMatches) { $errors += "manifest.firefox.json : content_scripts matches drifted from manifest.json (Chrome)" }
    $ffHosts = ($ffManifest.host_permissions | Sort-Object) -join '|'
    $crHosts = ($chromeManifest.host_permissions | Sort-Object) -join '|'
    if ($ffHosts -ne $crHosts) { $errors += "manifest.firefox.json : host_permissions drifted from manifest.json (Chrome)" }
  }
  $geckoId = if ($gecko -ne $null) { $gecko.id } else { "" }
}
else { $geckoId = "" }

if ($ffHost -ne $null) {
  if ($ffHost.name -ne 'com.outlookaccountmanager.host') { $errors += "host.firefox.json : name must be com.outlookaccountmanager.host, got '$($ffHost.name)'" }
  if ($ffHost.type -ne 'stdio') { $errors += "host.firefox.json : type must be stdio, got '$($ffHost.type)'" }
  if ($ffHost.allowed_extensions -eq $null -or @($ffHost.allowed_extensions).Count -eq 0) {
    $errors += "host.firefox.json : allowed_extensions is missing"
  }
  elseif ($geckoId -ne "" -and @($ffHost.allowed_extensions) -notcontains $geckoId) {
    $errors += "host.firefox.json : allowed_extensions must contain the gecko ID '$geckoId'"
  }
}

if ($errors.Count -gt 0) {
  Write-Host "Firefox check FAILED ($($errors.Count) error(s)):" -ForegroundColor Red
  $errors | ForEach-Object { Write-Host "  ERROR: $_" -ForegroundColor Red }
  exit 1
}
Write-Host "Firefox check passed: manifest.firefox.json v$extVersion, gecko id '$geckoId', host manifest OK."
