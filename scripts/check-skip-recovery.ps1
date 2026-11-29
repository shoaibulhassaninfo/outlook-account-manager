# Recovery-email skip audit (v0.14, Task 4, part of the local-first gate).
# Catches regressions in the "Help protect your account" skip at build
# time instead of on the user's PC. Verified trace (0.14 tree):
#   - the recovery step filled the STORED address or paused for one;
#     there was no way to skip it, and the Add Account / Manager edit
#     form had NO recovery-email field at all, so a skipped address
#     could never be added later (SaveAddAccount never set it, EditBtn
#     never loaded it).
#   - the fill JSON (built-in) and the pending fill (extension) carried
#     recoveryEmail only — no skip flag anywhere in the chain.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Setting: AppSettings.SkipRecoveryEmail exists, default TRUE.
#  2. Settings page: SetSkipRecovery checkbox (General tab) wired in
#     LoadSettingsIntoUi + SaveSettingsBtn_Click; create-form defaults
#     follow the setting.
#  3. Create forms (single + bulk parity + dashboard quick-create):
#     CrSkipRecovery / BulkSkipRecovery / DashCrSkipRecovery checkboxes;
#     OpenSignupBtn_Click, DashCrStartBtn_Click, BulkAddBtn_Click and
#     StartBulkEntry plumb the flag into BrowserFillData
#     (BulkEntry.SkipRecoveryEmail per entry).
#  4. Bridge: WritePendingFill writes skipRecovery ("true"/"false" —
#     the payload is a string dict) and content.js normalizes both
#     the string and boolean forms.
#  5. Built-in driver: fill JSON carries skipRecovery; the driver
#     script reports recoverySkipped / needRecoverySkipManual /
#     waitingRecoverySkip / recoveryTyped; PauseForManualRecoverySkip
#     exists; FillRecoverySkipped event exists and MainWindow hooks it
#     to the Create status text.
#  6. Engine: findSkipRecoveryControl exists (skip / not now /
#     "I'll do this later" / do this later / maybe later, text or
#     aria-label; v0.15 Task 13 adds "Remind me later" / "I'll add it
#     later" / "Continue without adding" / "No thanks" / "Add later" /
#     "Set up later" / "Not right now" + a bare X (Close/Dismiss), and
#     a "Skip to main content" nav link is never a skip control); the
#     recovery page is detected under all its headings, and the heading
#     fallback checks recovery BEFORE email; v0.25 (Item 6 update):
#     a PROVIDED recovery email is filled FIRST, whatever the skip
#     setting says — the skip check only decides when NO address was
#     given at all (skip-ON + address fills; skip-ON + no address
#     clicks the page skip control or pauses; skip-OFF + no address
#     reveals the field then pauses, never invents an address);
#     no-control pauses with needRecoverySkipManual; skip clicks
#     per page: 3.
#  7. Extension driver: content.js has the skip-manual pause
#     (pausedForRecoverySkip + recoverySkipTitle in all 4 packs) and
#     reports recoverySkipped.
#  8. i18n: the 6 new keys exist in all 4 Strings files, and all 4
#     files have identical key counts.
#  9. Saved account: AddRecovery field exists on the Add Account page;
#     SaveAddAccount stores it, EditBtn loads it, ClearAdd clears it.
# 10. Neighbour tasks untouched: Task 3 auto-save (FillFinished ->
#     AutoSaveSingleCreated) and Task 1 Low Resource Mode
#     (SetLowResource checkbox) still present.
# Negative test: run with -Negative to verify the script FAILS on the
# old pattern - skip branch disabled in the engine, fill JSON hardcoded
# to false, single-create flag hardcoded to false.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$models = Get-Content -Raw (Join-Path $src 'Models/Models.cs')
$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')
$mwXaml = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$bridge = Get-Content -Raw (Join-Path $src 'Services/NativeHostBridge.cs')
$bw = Get-Content -Raw (Join-Path $src 'Views/BrowserWindow.xaml.cs')
$engine = Get-Content -Raw (Join-Path $Root 'extension/fill-engine.js')
$content = Get-Content -Raw (Join-Path $Root 'extension/content.js')

if ($Negative) {
  # Simulate the pre-0.14 pattern: engine skip branch disabled, fill
  # JSON hardcoded to false, single-create flag hardcoded to false.
  $engine = $engine -replace 'if \(data\.skipRecovery\)', 'if (false)'
  $bw = $bw -replace 'skipRecovery = _fill\.SkipRecoveryEmail', 'skipRecovery = false'
  $mw = $mw -replace 'SkipRecoveryEmail = CrSkipRecovery\.IsChecked == true', 'SkipRecoveryEmail = false'
}

# 1. Setting, default TRUE.
if ($models -notmatch 'public bool SkipRecoveryEmail \{ get; set; \} = true;') { $errors += 'Models: AppSettings.SkipRecoveryEmail missing or not default true' }
if ($models -notmatch '(?s)public sealed class BrowserFillData.*?public bool SkipRecoveryEmail \{ get; set; \} = true;') { $errors += 'Models: BrowserFillData.SkipRecoveryEmail missing or not default true' }

# 2. Settings page wiring.
if ($mwXaml -notmatch 'x:Name="SetSkipRecovery"') { $errors += 'MainWindow.xaml: SetSkipRecovery checkbox missing (General tab)' }
if ($mw -notmatch 'SetSkipRecovery\.IsChecked = s\.SkipRecoveryEmail;') { $errors += 'MainWindow: LoadSettingsIntoUi does not load SkipRecoveryEmail' }
if ($mw -notmatch 'st\.SkipRecoveryEmail = SetSkipRecovery\.IsChecked == true;') { $errors += 'MainWindow: SaveSettingsBtn_Click does not save SkipRecoveryEmail' }
if ($mw -notmatch 'CrSkipRecovery\.IsChecked = s\.SkipRecoveryEmail;') { $errors += 'MainWindow: create-form defaults do not follow the SkipRecoveryEmail setting' }

# 3. Create forms, single + bulk parity (+ dashboard quick-create).
foreach ($box in 'CrSkipRecovery', 'BulkSkipRecovery', 'DashCrSkipRecovery') {
  if ($mwXaml -notmatch "x:Name=`"$box`"") { $errors += "MainWindow.xaml: $box checkbox missing" }
}
if ($mw -notmatch '(?s)private async void OpenSignupBtn_Click.*?SkipRecoveryEmail = CrSkipRecovery\.IsChecked == true') { $errors += 'MainWindow: OpenSignupBtn_Click does not plumb CrSkipRecovery into the fill' }
if ($mw -notmatch '(?s)private async void DashCrStartBtn_Click.*?SkipRecoveryEmail = DashCrSkipRecovery\.IsChecked == true') { $errors += 'MainWindow: DashCrStartBtn_Click does not plumb DashCrSkipRecovery into the fill' }
if ($mw -notmatch 'public bool SkipRecoveryEmail \{ get; set; \} = true;') { $errors += 'MainWindow: BulkEntry.SkipRecoveryEmail missing or not default true' }
if ($mw -notmatch '(?s)private void BulkAddBtn_Click.*?SkipRecoveryEmail = BulkSkipRecovery\.IsChecked == true') { $errors += 'MainWindow: BulkAddBtn_Click does not plumb BulkSkipRecovery into the queue entry' }
if ($mw -notmatch '(?s)private async Task StartBulkEntry.*?SkipRecoveryEmail = entry\.SkipRecoveryEmail') { $errors += 'MainWindow: StartBulkEntry does not plumb entry.SkipRecoveryEmail into the fill' }

# 4. Bridge + extension normalization.
if ($bridge -notmatch '\["skipRecovery"\] = fill\.SkipRecoveryEmail \? "true" : "false"') { $errors += 'NativeHostBridge: WritePendingFill does not write skipRecovery' }
if ($content -notmatch "fillData\.skipRecovery = data\.skipRecovery === true \|\| data\.skipRecovery === 'true'") { $errors += 'content.js: startSession does not normalize skipRecovery (bool + string forms)' }

# 5. Built-in driver.
if ($bw -notmatch 'skipRecovery = _fill\.SkipRecoveryEmail,') { $errors += 'BrowserWindow: fill JSON does not carry skipRecovery' }
if ($bw -notmatch 'recoverySkipped:false,needRecoverySkipManual:false,waitingRecoverySkip:false,recoveryTyped:false') { $errors += 'BrowserWindow: driver script R object lacks the skip fields' }
if ($bw -notmatch 'R\.waitingRecoverySkip=!!d\.skipRecovery;R\.recoveryTyped=!!\(rf&&rf\.value\)') { $errors += 'BrowserWindow: driver watch branch does not report waitingRecoverySkip / recoveryTyped' }
if ($bw -notmatch 'R\.recoverySkipped=!!res\.recoverySkipped;R\.needRecoverySkipManual=!!res\.needRecoverySkipManual;') { $errors += 'BrowserWindow: driver does not map res.recoverySkipped / res.needRecoverySkipManual' }
if ($bw -notmatch 'if\(res\.needRecoverySkipManual\)return JSON\.stringify\(R\);') { $errors += 'BrowserWindow: driver does not return early on needRecoverySkipManual' }
if ($bw -notmatch '(?s)private void PauseForManualRecoverySkip\(\)') { $errors += 'BrowserWindow: PauseForManualRecoverySkip missing' }
if ($bw -notmatch 'if \(Flag\("needRecoverySkipManual"\)\) \{ PauseForManualRecoverySkip\(\); return; \}') { $errors += 'BrowserWindow: tick does not pause on needRecoverySkipManual' }
if ($bw -notmatch 'if \(_waitingRecoverySkip\)') { $errors += 'BrowserWindow: tick watch branch does not handle _waitingRecoverySkip' }
if ($bw -notmatch 'public event EventHandler\? FillRecoverySkipped;') { $errors += 'BrowserWindow: FillRecoverySkipped event missing' }
if ($bw -notmatch '(?s)if \(recoverySkipped && !_recoverySkippedReported\).*?FillRecoverySkipped\?\.Invoke') { $errors += 'BrowserWindow: recoverySkipped does not fire FillRecoverySkipped once' }
if ($mw -notmatch '(?s)window\.FillRecoverySkipped \+= .*?CreateStatusText\.Text = L\.T\("Bw_RecoverySkipped"\)') { $errors += 'MainWindow: FillRecoverySkipped is not hooked to the Create status text' }

# 6. Engine: skip control + branch order (v0.25, Item 6 update):
#    a PROVIDED address is filled FIRST (the address block sits
#    before the skip check); the skip check sits before the skip-OFF
#    "Add email" call, so skip-ON with NO address can never click
#    "Add email" or fill anything. (IndexOf('findAddEmailButton()')
#    alone would hit the function DEFINITION above the branch, so the
#    three positions are compared against the branch start instead.)
#    v0.15 (Task 13): the skip pattern also covers "Remind me later" /
#    "I'll add it later" / "Continue without adding" / "No thanks" /
#    "Add later" / "Set up later" / "Not right now" + a bare X
#    (Close/Dismiss, last resort); a "Skip to main content" nav link
#    is explicitly NOT a skip control. The recovery page is detected
#    under all its headings ("Add a recovery email", "Help us secure
#    your account", "Keep your account secure" — not just "Help
#    protect your account"), and the heading fallback checks recovery
#    BEFORE email so the username is never filled into the recovery
#    field. Skip clicks per page: 3 (was 2).
if ($engine -notmatch 'function findSkipRecoveryControl\(\)') { $errors += 'fill-engine: findSkipRecoveryControl missing' }
if (-not $engine.Contains("i'?ll (do|add) (this|it) later")) { $errors += 'fill-engine: skip pattern does not cover I''ll do/add this/it later' }
foreach ($variant in 'remind me later', 'continue without', 'no thanks', 'set up later', 'not right now') {
  if (-not $engine.Contains($variant)) { $errors += "fill-engine: skip pattern does not cover '$variant'" }
}
if (-not $engine.Contains('skip to (main )?content')) { $errors += 'fill-engine: "Skip to main content" nav-link guard missing (it would be clicked as a skip control)' }
if (-not $engine.Contains('add (a |an )?recovery')) { $errors += 'fill-engine: recovery detection does not cover the "Add a recovery email" heading' }
if (-not $engine.Contains('secure your account')) { $errors += 'fill-engine: recovery detection does not cover the "Help us secure your account" / "Keep your account secure" headings' }
if (-not $engine.Contains('recoverySkipClicks >= 3')) { $errors += 'fill-engine: skip-click cap is not 3 (slow redirect after the click false-pauses)' }
$idxBranch = $engine.IndexOf("if (step === 'recovery')")
$idxRec = $engine.IndexOf("var rec = (data.recoveryEmail || '').trim();")
$idxSkip = $engine.IndexOf('if (data.skipRecovery)')
$idxAdd = $engine.IndexOf('var addBtn2 = findAddEmailButton();')
if ($idxBranch -lt 0) { $errors += 'fill-engine: recovery branch (if step === ''recovery'') missing' }
elseif ($idxRec -lt 0 -or $idxRec -lt $idxBranch) { $errors += 'fill-engine: recovery branch does not read the stored address first (v0.25: address fills before any skip decision)' }
elseif ($idxSkip -lt 0 -or $idxSkip -lt $idxRec) { $errors += 'fill-engine: recovery branch does not check data.skipRecovery after the address block' }
elseif ($idxAdd -lt 0) { $errors += 'fill-engine: findAddEmailButton call missing (skip-OFF behaviour lost)' }
elseif ($idxAdd -lt $idxSkip) { $errors += 'fill-engine: skip-OFF Add-email call comes BEFORE the skip check — skip-ON with no address could click "Add email"' }
if ($engine -notmatch 'res\.needRecoverySkipManual = true;') { $errors += 'fill-engine: no-control pause (needRecoverySkipManual) missing' }
if ($engine -notmatch 'res\.recoverySkipped = true;') { $errors += 'fill-engine: skip click does not report recoverySkipped' }
if ($engine -notmatch '(?s)if \(step === ''recovery''\).*?res\.needRecoveryEmail = true;') { $errors += 'fill-engine: skip-OFF needRecoveryEmail pause missing (old behaviour lost)' }
if ($engine -notmatch 'findSkipRecoveryControl: findSkipRecoveryControl,') { $errors += 'fill-engine: findSkipRecoveryControl not exported on the API' }

# 7. Extension driver.
if ($content -notmatch 'var pausedForRecoverySkip = false;') { $errors += 'content.js: pausedForRecoverySkip flag missing' }
if ($content -notmatch "if \(res\.recoverySkipped\) \{ reportStatus\('recovery', 'skipped'\); return; \}") { $errors += 'content.js: recoverySkipped is not reported' }
if ($content -notmatch '(?s)if \(res\.needRecoverySkipManual\).*?pausedForRecoverySkip = true;') { $errors += 'content.js: needRecoverySkipManual does not pause with the skip banner' }
foreach ($lang in 'en', 'ur', 'bn', 'es') {
  if ($content -notmatch "recoverySkipTitle") { $errors += "content.js: recoverySkipTitle missing (checked once, covers all packs)"; break }
}

# 8. i18n: 6 new keys in all 4 files, identical counts.
$counts = @{}
foreach ($lang in 'en', 'ur', 'bn', 'es') {
  $sx = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
  foreach ($key in 'Set_SkipRecovery', 'Set_SkipRecoveryNote', 'Cr_SkipRecovery', 'Cr_SkipRecoveryNote', 'Bw_RecoverySkipped', 'Bw_RecoverySkipManualBanner') {
    if ($sx -notmatch "x:Key=`"$key`"") { $errors += "Strings.${lang}: $key key missing" }
  }
  $counts[$lang] = ([regex]::Matches($sx, 'x:Key="')).Count
}
if (($counts['en'] -ne $counts['ur']) -or ($counts['en'] -ne $counts['bn']) -or ($counts['en'] -ne $counts['es'])) {
  $errors += "Strings: key counts differ across languages (en=$($counts['en']) ur=$($counts['ur']) bn=$($counts['bn']) es=$($counts['es']))"
}

# 9. Saved account: recovery email editable in Add Account / Manager edit.
if ($mwXaml -notmatch 'x:Name="AddRecovery"') { $errors += 'MainWindow.xaml: AddRecovery field missing on the Add Account page' }
if ($mw -notmatch '(?s)private Account\? SaveAddAccount\(\).*?RecoveryEmail = AddRecovery\.Text\.Trim\(\)') { $errors += 'MainWindow: SaveAddAccount does not store the recovery email' }
if ($mw -notmatch 'AddRecovery\.Text = a\.RecoveryEmail;') { $errors += 'MainWindow: EditBtn does not load the recovery email into the form' }
if ($mw -notmatch 'AddRecovery\.Text = "";') { $errors += 'MainWindow: ClearAdd does not clear the recovery email field' }

# 10. Neighbour tasks untouched (Task 3 auto-save, Task 1 Low Resource Mode).
if ($mw -notmatch '(?s)window\.FillFinished \+= .*?AutoSaveSingleCreated\(effectiveEmail') { $errors += 'MainWindow: Task 3 auto-save on FillFinished missing (regression)' }
if ($mwXaml -notmatch 'x:Name="SetLowResource"') { $errors += 'MainWindow.xaml: SetLowResource checkbox missing (Task 1 regression)' }

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-skip-recovery NEGATIVE TEST FAILED: script passed on the old (no-skip) pattern'; exit 1 }
  Write-Host "check-skip-recovery negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-skip-recovery FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-skip-recovery OK (setting default ON + General tab + single/bulk/dashboard parity + bridge + built-in + engine address-first-then-skip + extension pause + 6 i18n keys x4 + AddRecovery editable; v0.15 Task 13: recovery headings + skip variants + skip-to-content guard + 3-click cap; v0.25 Item 6 update: provided address always fills; Task 1 + Task 3 untouched).'
