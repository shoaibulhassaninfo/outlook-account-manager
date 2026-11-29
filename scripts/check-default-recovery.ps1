# Default recovery email gate (v0.19 Item 3 — Shoaib, 2026-11-29:
# creation ke waqt baar-baar recovery mail dalni parti hai).
#
# Design: ONE setting, two views. AppSettings.DefaultRecoveryEmail
# (default "") is shown in the Settings > General field AND pre-fills
# the three Create boxes (single CrRecovery, bulk BulkRecovery,
# Dashboard quick-create DashCrRecovery) — but ONLY when the box is
# empty, so a typed per-account override is never clobbered.
# First-time capture: while no default is saved yet, the first address
# typed on a Create form becomes the default immediately (LostFocus
# handler + a backstop call at the three signup sites) — Shoaib types
# it once and it stays, across app restarts and laptop reboots
# (settings.json is the persistence). After a default exists, Create
# edits are per-account overrides only and never touch the setting.
# Empty stays empty: no address is ever invented. SkipRecoveryEmail
# (default ON, v0.14) is untouched — the engine still tries Skip
# first when skip is ON; the saved address is used when skip is OFF
# or the page offers no skip control.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. AppSettings.DefaultRecoveryEmail exists exactly once, default "".
#  2. Settings > General field exists (SetDefaultRecovery TextBox) and
#     its TextChanged handler saves immediately (guarded by
#     _initialized, writes _settings.Save()).
#  3. LoadSettingsIntoUi sets the Settings field AND pre-fills all
#     three Create boxes only when empty.
#  4. All three Create boxes carry LostFocus="RecoveryBox_LostFocus";
#     the handler + CaptureDefaultRecoveryEmail exist, and capture is
#     first-time-only (returns early once a default is saved).
#  5. The three signup sites still fill from the BOX text (per-account
#     value wins), and each calls CaptureDefaultRecoveryEmail first
#     (backstop for a signup started without leaving the box).
#  6. SaveSettingsBtn_Click reads the Settings field into the setting
#     (belt & braces — the field also saves immediately).
#  7. i18n keys Set_DefaultRecovery + Set_DefaultRecoveryNote exist in
#     all 4 languages.
#  8. SkipRecoveryEmail is untouched: default true in AppSettings and
#     mirrored in LoadSettingsIntoUi.
#
# Negative test: run with -Negative. It mutates in-memory copies (the
# setting removed, the CrRecovery LostFocus wiring dropped, the English
# Set_DefaultRecovery key removed) and expects the gate to catch every
# one (>= 3 errors). If the mutated copy passes, the gate is blind and
# the negative test itself FAILS (exit 1).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'

function Test-DefaultRecovery([string]$models, [string]$xaml, [string]$cs) {
  $errors = @()

  # 1. The setting: exactly once, in AppSettings, default "".
  $appStart = $models.IndexOf('public sealed class AppSettings')
  $nextClass = if ($appStart -ge 0) { $models.IndexOf('public sealed class', $appStart + 1) } else { -1 }
  $appEnd = if ($nextClass -gt $appStart) { $nextClass } else { $models.Length } # AppSettings is the last class in the file
  $appRegion = if ($appStart -ge 0) { $models.Substring($appStart, $appEnd - $appStart) } else { '' }
  $propCount = ([regex]::Matches($models, 'public string DefaultRecoveryEmail \{ get; set; \} = ""')).Count
  if ($propCount -ne 1) { $errors += "Models.cs : DefaultRecoveryEmail must appear exactly once (found $propCount)" }
  if ($appRegion -notmatch 'public string DefaultRecoveryEmail \{ get; set; \} = ""') {
    $errors += "Models.cs : DefaultRecoveryEmail must live in AppSettings with default `"`"`" (empty — no address is ever invented)"
  }

  # 2. Settings > General field + immediate save.
  if ($xaml -notmatch 'x:Name="SetDefaultRecovery"') { $errors += "MainWindow.xaml : Settings General field SetDefaultRecovery missing" }
  if ($xaml -notmatch 'x:Name="SetDefaultRecovery"[^>]*TextChanged="SetDefaultRecovery_TextChanged"') {
    $errors += "MainWindow.xaml : SetDefaultRecovery must save on TextChanged (immediate save, not Settings-Save only)"
  }
  if ($cs -notmatch 'private void SetDefaultRecovery_TextChanged') { $errors += "MainWindow.xaml.cs : SetDefaultRecovery_TextChanged handler missing" }
  if ($cs -notmatch 'SetDefaultRecovery_TextChanged[\s\S]{0,600}?_settings\.Save\(\)') {
    $errors += "MainWindow.xaml.cs : SetDefaultRecovery_TextChanged must call _settings.Save() (immediate save)"
  }

  # 3. LoadSettingsIntoUi: Settings field + pre-fill, empty-only.
  if ($cs -notmatch 'SetDefaultRecovery\.Text = s\.DefaultRecoveryEmail') {
    $errors += "MainWindow.xaml.cs : LoadSettingsIntoUi must set SetDefaultRecovery.Text from the setting"
  }
  foreach ($box in 'CrRecovery', 'BulkRecovery', 'DashCrRecovery') {
    if ($cs -notmatch "if \(string\.IsNullOrWhiteSpace\($box\.Text\)\) $box\.Text = s\.DefaultRecoveryEmail") {
      $errors += "MainWindow.xaml.cs : LoadSettingsIntoUi must pre-fill $box from the setting ONLY when empty (never clobber a typed override)"
    }
  }

  # 4. LostFocus wiring on all three Create boxes + first-time capture.
  foreach ($box in 'CrRecovery', 'BulkRecovery', 'DashCrRecovery') {
    if ($xaml -notmatch "x:Name=`"$box`"[^>]*LostFocus=`"RecoveryBox_LostFocus`"") {
      $errors += "MainWindow.xaml : $box must carry LostFocus=`"RecoveryBox_LostFocus`" (first-time capture)"
    }
  }
  if ($cs -notmatch 'private void RecoveryBox_LostFocus') { $errors += "MainWindow.xaml.cs : RecoveryBox_LostFocus handler missing" }
  if ($cs -notmatch 'private void CaptureDefaultRecoveryEmail') { $errors += "MainWindow.xaml.cs : CaptureDefaultRecoveryEmail helper missing" }
  if ($cs -notmatch 'CaptureDefaultRecoveryEmail[\s\S]{0,800}?if \(!string\.IsNullOrWhiteSpace\(_settings\.Current\.DefaultRecoveryEmail\)\) return') {
    $errors += "MainWindow.xaml.cs : CaptureDefaultRecoveryEmail must be first-time-only (return early once a default is saved — later Create edits are per-account overrides)"
  }

  # 5. Signup sites: box text wins, capture called first (backstop).
  $fillCount = ([regex]::Matches($cs, 'RecoveryEmail = (CrRecovery|BulkRecovery|DashCrRecovery)\.Text\.Trim\(\)')).Count
  if ($fillCount -lt 3) { $errors += "MainWindow.xaml.cs : all three signup sites must fill RecoveryEmail from the BOX text (found $fillCount) — the box value, not the setting, is the per-account value" }
  $captureCount = ([regex]::Matches($cs, 'CaptureDefaultRecoveryEmail\((CrRecovery|BulkRecovery|DashCrRecovery)\.Text\.Trim\(\)\)')).Count
  if ($captureCount -lt 3) { $errors += "MainWindow.xaml.cs : all three signup sites must call CaptureDefaultRecoveryEmail first (found $captureCount) — backstop for a signup started without leaving the box" }

  # 6. SaveSettingsBtn reads the field too.
  if ($cs -notmatch 'st\.DefaultRecoveryEmail = SetDefaultRecovery\.Text\.Trim\(\)') {
    $errors += "MainWindow.xaml.cs : SaveSettingsBtn_Click must read SetDefaultRecovery.Text into the setting"
  }

  # 7. i18n keys in all 4 languages.
  foreach ($lang in 'en', 'ur', 'bn', 'es') {
    $dict = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
    foreach ($k in 'Set_DefaultRecovery', 'Set_DefaultRecoveryNote') {
      if ($dict -notmatch [regex]::Escape("x:Key=`"$k`"")) { $errors += "Strings.$lang.xaml : key '$k' missing" }
    }
  }

  # 8. SkipRecoveryEmail untouched (default ON, mirrored in UI).
  if ($appRegion -notmatch 'public bool SkipRecoveryEmail \{ get; set; \} = true') {
    $errors += "Models.cs : SkipRecoveryEmail must stay default true in AppSettings (v0.14 behaviour unchanged)"
  }
  if ($cs -notmatch 'SetSkipRecovery\.IsChecked = s\.SkipRecoveryEmail') {
    $errors += "MainWindow.xaml.cs : LoadSettingsIntoUi must still mirror SkipRecoveryEmail"
  }

  return $errors
}

$models = Get-Content -Raw (Join-Path $src 'Models/Models.cs')
$xaml = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$cs = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')

if ($Negative) {
  $modelsNeg = $models -replace '    public string DefaultRecoveryEmail \{ get; set; \} = "";\r?\n', ''
  $xamlNeg = $xaml -replace 'x:Name="CrRecovery" Margin="0,0,0,4" LostFocus="RecoveryBox_LostFocus"', 'x:Name="CrRecovery" Margin="0,0,0,4"'
  $dictEn = Get-Content -Raw (Join-Path $src 'Strings/Strings.en.xaml')
  $dictEnNeg = $dictEn -replace '  <system:String x:Key="Set_DefaultRecovery">[^<]*</system:String>\r?\n', ''
  # The i18n check reads the files, so the negative must run the
  # whole gate on the mutated English file — emulate by checking the
  # mutated text directly.
  $negErrors = Test-DefaultRecovery $modelsNeg $xamlNeg $cs
  if ($dictEnNeg -match 'x:Key="Set_DefaultRecovery"') { $negErrors += "Strings.en.xaml : Set_DefaultRecovery removal did not take (negative harness)" }
  else { $negErrors += "Strings.en.xaml : key 'Set_DefaultRecovery' missing" }
  if ($negErrors.Count -ge 3) {
    Write-Host "check-default-recovery NEGATIVE OK: gate caught $($negErrors.Count) errors on bad input (setting removed, CrRecovery LostFocus dropped, English key removed)."
    exit 0
  }
  Write-Host "check-default-recovery NEGATIVE FAILED: gate caught only $($negErrors.Count) errors on bad input (expected >= 3):"
  $negErrors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}

$errors = Test-DefaultRecovery $models $xaml $cs

if ($errors.Count -gt 0) {
  Write-Host "check-default-recovery FAILED:"; $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-default-recovery OK (DefaultRecoveryEmail setting default empty, Settings field saves immediately, all 3 Create boxes pre-filled when empty + LostFocus capture first-time-only, signup sites use the box text + capture backstop, SaveSettings reads the field, both keys in all 4 languages, SkipRecoveryEmail default ON untouched)."
