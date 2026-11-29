# Live-extension version audit (v0.18, Item 2, part of the local-first gate).
# Catches a stale browser extension at build time instead of on the
# user's PC. The bug: a manually installed .xpi never auto-updates, so
# the browser could still run a stale 0.16 extension while the app
# shipped 0.17 — and the 0.17 DOB fix never reached the browser. The
# fix: background.js sends {"type":"hello","version":..,"browser":..}
# on connect; the host writes extension-version.json; the app polls it
# and shows the LIVE version (Browser Options page) + logs once when
# it is stale. Firefox also gets an update_url (best effort — Firefox
# only auto-updates SIGNED add-ons; a self-hosted unsigned .xpi may
# still need a manual reinstall, which the stale warning covers).
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. background.js identifies the live extension on connect: hello
#     with chrome.runtime.getManifest().version + browser kind
#     (Firefox vs Chromium).
#  2. Native host: "hello" case writes extension-version.json
#     (version + browser + timestamp); ping does not touch it.
#  3. Bridge: ExtensionVersionPath + TryPeekExtensionVersion that
#     READS the marker without deleting it (the version must stay
#     visible until a newer hello overwrites it).
#  4. MainWindow polls it on the 2-second resource timer
#     (PollExtensionVersion), updates ExtLiveVersionText (ok / stale
#     / unknown) and logs once per stale live version.
#  5. i18n: Br_ExtLiveVersion / Br_ExtLiveVersionOkFmt /
#     Br_ExtLiveVersionStaleFmt / Br_ExtLiveVersionUnknown exist in
#     all four Strings files.
#  6. Firefox update: manifest.firefox.json gecko.update_url points
#     at extension/firefox-update.json; its version == the Firefox
#     manifest version; its update_link names the 0.18 .xpi
#     (OutlookAccountManager-Firefox-<VERSION>.xpi).
#  7. Node test: test-extension-version.js (real host, hello writes /
#     overwrites the marker; ping + unknown type leave it alone).
# Negative test: run with -Negative to verify the script FAILS on the
# old pattern - no hello send, no marker.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$background = Get-Content -Raw (Join-Path $Root 'extension/background.js')
$nativeHost = Get-Content -Raw (Join-Path $Root 'src/NativeHost/OutlookAccountManager.NativeHost/Program.cs')
$bridge = Get-Content -Raw (Join-Path $src 'Services/NativeHostBridge.cs')
$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')
$mwXaml = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$ffManifest = Get-Content -Raw (Join-Path $Root 'extension/manifest.firefox.json') | ConvertFrom-Json
$ffUpdate = Get-Content -Raw (Join-Path $Root 'extension/firefox-update.json') | ConvertFrom-Json

if ($Negative) {
  # Simulate the pre-0.18 pattern: no hello, no marker.
  $background = $background.Replace("type: 'hello'", "type: 'helloX'")
  $nativeHost = $nativeHost.Replace('case "hello":', 'case "helloX":')
  $bridge = $bridge.Replace('TryPeekExtensionVersion', 'TryPeekExtensionVersionX')
  $mw = $mw.Replace('PollExtensionVersion();', '')
}

# 1. background.js hello on connect.
foreach ($marker in "type: 'hello'", 'chrome.runtime.getManifest().version', "'Firefox' : 'Chromium'") {
  if (-not $background.Contains($marker)) { $errors += "background.js: live-extension hello missing ($marker)" }
}

# 2. Native host hello case + marker path.
foreach ($marker in 'case "hello":', 'ExtensionVersionPath', 'extension-version.json') {
  if (-not $nativeHost.Contains($marker)) { $errors += "NativeHost: hello handling missing ($marker)" }
}

# 3. Bridge peek (read, never delete).
foreach ($marker in 'ExtensionVersionPath', 'TryPeekExtensionVersion') {
  if (-not $bridge.Contains($marker)) { $errors += "NativeHostBridge: live-version marker missing ($marker)" }
}
if ($bridge.Contains('TryPeekExtensionVersion') -and $bridge -match '(?s)TryPeekExtensionVersion\(\).*?File\.Delete') {
  $errors += 'NativeHostBridge: TryPeekExtensionVersion must NOT delete the marker (the version must stay visible)'
}

# 4. MainWindow poll + UI + stale log.
foreach ($marker in 'private void PollExtensionVersion()', 'PollExtensionVersion();', 'TryPeekExtensionVersion()', 'ExtLiveVersionText', 'Br_ExtLiveVersionStaleFmt') {
  if (-not $mw.Contains($marker)) { $errors += "MainWindow: live-version poll missing ($marker)" }
}
if (-not $mwXaml.Contains('x:Name="ExtLiveVersionText"')) { $errors += 'MainWindow.xaml: ExtLiveVersionText row missing (Browser Options page)' }
if (-not $mw.Contains('_lastLiveExtVersion')) { $errors += 'MainWindow: stale-version log is not deduplicated (would log every 2s)' }

# 5. i18n keys in all four languages.
foreach ($lang in 'en', 'ur', 'bn', 'es') {
  $strings = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
  foreach ($key in 'Br_ExtLiveVersion', 'Br_ExtLiveVersionOkFmt', 'Br_ExtLiveVersionStaleFmt', 'Br_ExtLiveVersionUnknown') {
    if (-not $strings.Contains("x:Key=`"$key`"")) { $errors += "Strings.$lang.xaml: $key missing" }
  }
}

# 6. Firefox update_url + update file consistency.
$version = (Get-Content (Join-Path $Root 'VERSION') -Raw).Trim()
$gecko = $ffManifest.browser_specific_settings.gecko
if ($null -eq $gecko -or [string]::IsNullOrWhiteSpace($gecko.update_url)) { $errors += 'manifest.firefox.json: gecko.update_url missing' }
elseif ($gecko.update_url -notlike '*firefox-update.json') { $errors += "manifest.firefox.json: gecko.update_url does not point at firefox-update.json ($($gecko.update_url))" }
$addon = $ffUpdate.addons.'outlook-am@shoaibazeez.com'
if ($null -eq $addon -or $null -eq $addon.updates -or $addon.updates.Count -eq 0) { $errors += 'extension/firefox-update.json: no update entry for outlook-am@shoaibazeez.com' }
else {
  $u = $addon.updates[0]
  $ffVersion = "$($version).0"
  if ($u.version -ne $ffVersion) { $errors += "extension/firefox-update.json: version $($u.version) != Firefox manifest version $ffVersion" }
  if ($u.update_link -notlike "*OutlookAccountManager-Firefox-$version.xpi") { $errors += "extension/firefox-update.json: update_link does not name the $version .xpi ($($u.update_link))" }
}

# 7. Node test (skipped in negative mode — the static replacements
#    above are in-memory only, the files on disk are unchanged).
if (-not $Negative) {
  $test = Join-Path $Root 'scripts/test-extension-version.js'
  if (-not (Test-Path $test)) { $errors += 'scripts/test-extension-version.js missing' }
  else {
    $hostDll = Join-Path $Root 'src/NativeHost/OutlookAccountManager.NativeHost/bin/Release/net8.0/OutlookAccountManager.NativeHost.dll'
    if (-not (Test-Path $hostDll)) {
      & dotnet build (Join-Path $Root 'src/NativeHost/OutlookAccountManager.NativeHost/OutlookAccountManager.NativeHost.csproj') -c Release --nologo -v q
      if ($LASTEXITCODE -ne 0) { $errors += 'dotnet build of the native host FAILED (extension-version test needs the built host)' }
    }
    if (Test-Path $hostDll) {
      & node $test
      if ($LASTEXITCODE -ne 0) { $errors += 'node scripts/test-extension-version.js FAILED (see output above)' }
    }
  }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-extension-version NEGATIVE TEST FAILED: script passed on the old (pre-0.18) pattern'; exit 1 }
  Write-Host "check-extension-version negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-extension-version FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-extension-version OK (hello on connect; host writes extension-version.json; bridge peeks without deleting; MainWindow polls + shows live version + logs stale once; i18n x4; Firefox update_url + update file consistent; test-extension-version.js green).'
