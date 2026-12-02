# Button parity gate (v0.42 — HTML -> LIVE, Shoaib's order: "buttons
# ki style bilkul HTML jaisi ho — shape, radius, gradient, padding,
# font, hover"). This gate checks the USAGE side in MainWindow.xaml
# (check-clean-design.ps1 Rule 12 pins the style DEFINITIONS in
# App.xaml): every button family is actually used where the HTML
# puts it, and no page button bypasses the gradient styles with a
# flat fill of its own.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. All 5 eye buttons are MiniButtons with a "Show"/"Hide" label
#     (AddEyeBtn, CrEyeBtn, BulkEyeBtn, DashCrEyeBtn, IpEyeBtn) —
#     the HTML .mini-btn eye, not the old icon-only EyeButton.
#  2. All 4 DOB "Regenerate" buttons are MiniButtons with the
#     Cr_DobRegen label (Create, Bulk, Dashboard, Add? — Create +
#     Bulk + Dashboard carry one each; the 4th is the Bulk DOB regen).
#  3. FilterPillButton is used for the Accounts pills (4x:
#     MgrPillAll/Active/Login/NotReady) and the Logs pills (7 level
#     + 4 date = 11x).
#  4. SegButton is used for the Bulk concurrency cells (4x:
#     BulkSeg2/3/4/5).
#  5. No button in MainWindow.xaml sets a flat Background of its
#     own (Background="{DynamicResource AmberBrush/GreenBrush/
#     PurpleBrush}") — brand buttons go through Primary/Green/
#     PurpleButton (gradients); flat overrides would break parity.
#  6. The Dashboard bottom row carries the HTML labels: "Create
#     Account" (Dash_CreateAccount) + "Export Accounts"
#     (Dash_ExpAccounts) + "Open Logs" (Dash_OpenLogs).
#  7. The Logs page has no filter ComboBoxes left (LogFilterCombo /
#     LogDateCombo) and the Accounts page has no FilterCombo — the
#     pills replaced them; the code-behind reads the pill fields.
#
# Negative test: run with -Negative. It mutates an in-memory copy
# (an eye button back to EyeButton, a pill back to a ComboBox) and
# expects the gate to catch both (>= 2 errors).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')

function Test-ButtonsParity([string]$xaml) {
  $errs = @()

  # 1. Eye buttons: MiniButton + Show/Hide label.
  foreach ($n in 'AddEyeBtn', 'CrEyeBtn', 'BulkEyeBtn', 'DashCrEyeBtn', 'IpEyeBtn') {
    $el = [regex]::Match($xaml, "(?s)<Button x:Name=`"$n`"[^>]*>.*?</Button>").Value
    if ($el -eq '') { $errs += "MainWindow.xaml: eye button $n missing" }
    else {
      if ($el -notmatch 'Style="\{StaticResource MiniButton\}"') { $errs += "MainWindow.xaml: eye button $n is not a MiniButton (HTML .mini-btn eye, v0.42)" }
      if ($el -notmatch 'Text="\{DynamicResource F_Show\}"') { $errs += "MainWindow.xaml: eye button $n has no Show/Hide label (F_Show/F_Hide, v0.42)" }
    }
  }

  # 2. DOB Regenerate MiniButtons (Create + Bulk + Dashboard).
  $regen = [regex]::Matches($xaml, 'Text="\{DynamicResource Cr_DobRegen\}"').Count
  if ($regen -ne 3) { $errs += "MainWindow.xaml: expected 3 DOB Regenerate MiniButtons (Create + Bulk + Dashboard), found $regen" }
  foreach ($m in [regex]::Matches($xaml, '(?s)<Button[^>]*>.*?<TextBlock Text="\{DynamicResource Cr_DobRegen\}"[^>]*/>.*?</Button>')) {
    if ($m.Value -notmatch 'Style="\{StaticResource MiniButton\}"') { $errs += 'MainWindow.xaml: a DOB Regenerate button is not a MiniButton (HTML .mini-btn, v0.42)' }
  }

  # 3. FilterPillButton usage: 4 Accounts pills + 11 Logs pills.
  foreach ($n in 'MgrPillAll', 'MgrPillActive', 'MgrPillLogin', 'MgrPillNotReady',
              'LogPillAll', 'LogPillInfo', 'LogPillSuccess', 'LogPillWarning', 'LogPillError', 'LogPillCreate', 'LogPillExports',
              'LogDatePillAll', 'LogDatePillToday', 'LogDatePillYesterday', 'LogDatePillWeek') {
    $el = [regex]::Match($xaml, "<Button x:Name=`"$n`"[^>]*>").Value
    if ($el -eq '') { $errs += "MainWindow.xaml: pill button $n missing" }
    elseif ($el -notmatch 'Style="\{StaticResource FilterPillButton\}"') { $errs += "MainWindow.xaml: pill button $n is not a FilterPillButton (HTML .fpill, v0.42)" }
  }

  # 4. SegButton usage: BulkSeg2..5.
  foreach ($n in 'BulkSeg2', 'BulkSeg3', 'BulkSeg4', 'BulkSeg5') {
    $el = [regex]::Match($xaml, "<Button x:Name=`"$n`"[^>]*>").Value
    if ($el -eq '') { $errs += "MainWindow.xaml: seg button $n missing" }
    elseif ($el -notmatch 'Style="\{StaticResource SegButton\}"') { $errs += "MainWindow.xaml: seg button $n is not a SegButton (HTML .seg cell, v0.42)" }
  }

  # 5. No flat Background override on any Button.
  # v0.42 (gate fix): SettingsTabButton is EXEMPT — the active
  # Settings subtab pill carries a flat SidebarBrush fill + #FFF4E2
  # text by design (v0.43 — was AmberBrush + white; the selected-tab
  # state; the other 4 pills have no fill). Brand ACTION buttons must
  # still go through Primary/Green/PurpleButton (gradients).
  foreach ($m in [regex]::Matches($xaml, '<Button[^>]*Background="\{DynamicResource (AmberBrush|GreenBrush|PurpleBrush)\}"[^>]*>')) {
    if ($m.Value -match 'Style="\{StaticResource SettingsTabButton\}"') { continue }
    $errs += "MainWindow.xaml: a button sets a flat Background $($m.Groups[1].Value) directly — brand buttons must go through Primary/Green/PurpleButton (gradients, v0.42)"
  }

  # 6. Dashboard bottom-row labels.
  foreach ($k in 'Dash_CreateAccount', 'Dash_ExpAccounts', 'Dash_OpenLogs') {
    if ($xaml -notmatch [regex]::Escape("Text=`"{DynamicResource $k}`"")) { $errs += "MainWindow.xaml: Dashboard is missing the '$k' button label (v0.42 HTML parity)" }
  }

  # 7. The replaced combos are gone.
  foreach ($n in 'LogFilterCombo', 'LogDateCombo', 'FilterCombo', 'BulkConcurrencyCombo') {
    if ($xaml -match [regex]::Escape("x:Name=`"$n`"")) { $errs += "MainWindow.xaml: $n still exists — it was replaced by pills/seg in v0.42" }
  }
  return $errs
}

if ($Negative) {
  # (a) an eye button back to the old icon-only EyeButton.
  $mwNeg = $mw -replace 'x:Name="AddEyeBtn"[^>]*Style="\{StaticResource MiniButton\}"', 'x:Name="AddEyeBtn" Style="{StaticResource EyeButton}"'
  # (b) a pill back to a combo: reintroduce the Logs filter combo.
  $mwNeg = $mwNeg -replace '(<Button x:Name="LogPillAll")', '<ComboBox x:Name="LogFilterCombo" Width="150"/>$1'
  $negErrors = Test-ButtonsParity $mwNeg
  if ($negErrors.Count -ge 2) {
    Write-Host "check-buttons-parity NEGATIVE OK: gate caught $($negErrors.Count) errors on bad input (eye button back to EyeButton, Logs filter combo reintroduced)."
    exit 0
  }
  Write-Host "check-buttons-parity NEGATIVE FAILED: gate caught only $($negErrors.Count) errors on bad input (expected >= 2):"
  $negErrors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}

$errors = Test-ButtonsParity $mw

if ($errors.Count -gt 0) {
  Write-Host "check-buttons-parity FAILED:"
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-buttons-parity OK (5 eye MiniButtons with Show/Hide labels + 3 DOB Regenerate MiniButtons + 15 FilterPillButtons + 4 SegButtons + no flat Background overrides + Dashboard bottom labels + replaced combos gone)."
