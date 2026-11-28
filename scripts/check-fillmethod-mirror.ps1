# External-fill-method mirror (v0.15, Task 7, part of the local-first gate).
# The "External browser fill method" dropdown (Extension / CDP) lives on
# the Browser Options page AND in Settings -> Browser tab. Both combos
# drive the SAME setting — AppSettings.ExternalFillMethod, the single
# source of truth. No second setting, no duplicate state.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Mirror UI: SetExternalFillMethodCombo exists in MainWindow.xaml
#     INSIDE SettingsTabBrowser, with Extension (default selected)
#     and CDP items, plus the Br_ExternalFillMethod label + note
#     (the same i18n keys the Browser Options page already uses —
#     no new keys).
#  2. Load: LoadSettingsIntoUi sets the mirror from
#     s.ExternalFillMethod (same call as the other Settings Browser
#     mirrors, e.g. SetDefaultBrowser).
#  3. Save: SaveSettingsBtn_Click writes
#     st.ExternalFillMethod = ComboText(SetExternalFillMethodCombo)
#     and still calls LoadBrowserOptions() afterwards, so the Browser
#     Options combo picks the new value up.
#  4. Reverse sync: BrowserSaveBtn_Click still calls
#     LoadSettingsIntoUi() after saving, so a change made on the
#     Browser Options page shows in the Settings mirror.
#  5. Single source of truth: exactly ONE ExternalFillMethod property
#     in Models.cs (default "Extension"); no second fill-method
#     property anywhere in the settings model.
#  6. i18n: Br_ExternalFillMethod + Br_ExternalFillMethodNote exist in
#     all four Strings files (reused keys — this task adds zero keys).
# Negative test: run with -Negative to verify the script FAILS when
# the mirror combo is missing from the Settings Browser tab.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$cs = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')
$models = Get-Content -Raw (Join-Path $src 'Models/Models.cs')

if ($Negative) {
  # Old pattern: no mirror combo in the Settings Browser tab.
  $mw = $mw -replace 'x:Name="SetExternalFillMethodCombo"', 'x:Name="SetExternalFillMethodCombo_REMOVED"'
}

# 1. Mirror UI inside SettingsTabBrowser.
if ($mw -notmatch 'x:Name="SetExternalFillMethodCombo"') {
  $errors += 'SetExternalFillMethodCombo missing from MainWindow.xaml'
}
else {
  $tabStart = $mw.IndexOf('x:Name="SettingsTabBrowser"')
  $tabEnd = $mw.IndexOf('x:Name="SettingsTabEmulator"')
  $comboAt = $mw.IndexOf('x:Name="SetExternalFillMethodCombo"')
  if ($tabStart -lt 0 -or $comboAt -lt $tabStart -or $comboAt -gt $tabEnd) {
    $errors += 'SetExternalFillMethodCombo is not inside SettingsTabBrowser'
  }
  $comboBlock = $mw.Substring([Math]::Max(0, $comboAt - 400), 800)
  if ($comboBlock -notmatch 'Content="Extension" IsSelected="True"') { $errors += 'Mirror combo has no default-selected Extension item' }
  if ($comboBlock -notmatch 'Content="CDP"') { $errors += 'Mirror combo has no CDP item' }
  if ($mw -notmatch 'Br_ExternalFillMethod\}" Style="\{StaticResource FieldLabel\}"/>') { $errors += 'Mirror label (Br_ExternalFillMethod) missing' }
}
# 2. Load.
if ($cs -notmatch 'SetComboByContent\(SetExternalFillMethodCombo, s\.ExternalFillMethod\)') {
  $errors += 'LoadSettingsIntoUi does not load SetExternalFillMethodCombo from s.ExternalFillMethod'
}
# 3. Save + forward sync.
if ($cs -notmatch 'st\.ExternalFillMethod = ComboText\(SetExternalFillMethodCombo\)') {
  $errors += 'SaveSettingsBtn_Click does not save SetExternalFillMethodCombo into st.ExternalFillMethod'
}
$saveAt = $cs.IndexOf('st.ExternalFillMethod = ComboText(SetExternalFillMethodCombo)')
if ($saveAt -ge 0) {
  $after = $cs.Substring($saveAt, [Math]::Min(3000, $cs.Length - $saveAt))
  if ($after -notmatch 'LoadBrowserOptions\(\)') { $errors += 'SaveSettingsBtn_Click no longer calls LoadBrowserOptions() — Browser Options combo would go stale' }
}
# 4. Reverse sync.
$browserSave = $cs.IndexOf('private void BrowserSaveBtn_Click')
if ($browserSave -lt 0) { $errors += 'BrowserSaveBtn_Click not found' }
else {
  $body = $cs.Substring($browserSave, [Math]::Min(1200, $cs.Length - $browserSave))
  if ($body -notmatch 'LoadSettingsIntoUi\(\)') { $errors += 'BrowserSaveBtn_Click no longer calls LoadSettingsIntoUi() — Settings mirror would go stale' }
}
# 5. Single source of truth.
$props = ([regex]::Matches($models, 'public string \w*FillMethod\w* \{')).Count
if ($props -ne 1) { $errors += "Expected exactly 1 FillMethod property in Models.cs, found $props" }
if ($models -notmatch 'public string ExternalFillMethod \{ get; set; \} = "Extension";') {
  $errors += 'AppSettings.ExternalFillMethod default is not "Extension"'
}
# 6. i18n keys reused, present in all four languages.
foreach ($lang in 'en', 'ur', 'bn', 'es') {
  $dict = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
  foreach ($k in 'Br_ExternalFillMethod', 'Br_ExternalFillMethodNote') {
    if ($dict -notmatch [regex]::Escape("x:Key=`"$k`"")) { $errors += "Strings.$lang.xaml is missing $k" }
  }
}

if ($errors.Count -gt 0) {
  Write-Host "check-fillmethod-mirror: FAIL"
  foreach ($e in $errors) { Write-Host "  - $e" }
  exit 1
}
Write-Host "check-fillmethod-mirror: PASS"
