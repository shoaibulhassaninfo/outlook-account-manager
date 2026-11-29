# Pills design gate (v0.16 Task 2).
# Every pill in the app uses the HTML palette ONLY (audit "Tajweez"
# table), defined once in App.xaml as Pill*Bg/Pill*Fg colours +
# Pill*BgBrush/Pill*FgBrush, and code-behind uses Services/PillBrushes.
# The old Tailwind pill colours (#DCFCE7/#15803D, #DBEAFE/#1D4ED8,
# #FEE2E2/#B91C1C, #F1F5F9/#64748B, #FEF3C7) are banned from pills.
#
# Scope note: the ban applies to PILL surfaces only. The same hexes
# still legitimately appear elsewhere — legacy Tint keys in App.xaml
# (GreenTint/AmberTint/RedTint/OrangeTint feed stat discs and button
# hovers, not pills), icon Fills (GeoCheck/GeoTrash), and summary text
# colours. A blanket whole-file ban would false-positive on those, so
# this gate extracts each pill block by marker and checks THAT block.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Pill resources exist in App.xaml with the exact HTML values.
#  2. No banned Tailwind hex inside: StatusPillTemplate, the bulk row
#     pill, the browser row pill, the logs row pill, the QueueList
#     item template, ExtStatusPill, FillPill (BrowserWindow.xaml).
#  3. No Color.FromRgb inside UpdateExtensionStatus (MainWindow.xaml.cs)
#     or SetFillState (BrowserWindow.xaml.cs) — both use PillBrushes.
#  4. Dead TabItem pill style absent from App.xaml (R9).
#  5. Removed badges / flow strips / dead keys absent everywhere:
#     Add_Badge, Cr_Badge, Emu_Badge, Set_ThemeLight, Mgr_FilterReady,
#     Br_FlowTitle, Cr_FlowTitle, Cr_FlowIntro, Flow_Email, Flow_Next,
#     Flow_Name, Flow_Dob, Flow_Captcha, Multi_QueuedSuffix,
#     Multi_QueuedMaxSuffix (R1-R4, R6, R10 + orphaned queue suffixes).
#  6. Status columns are 120 (Dashboard / Manager / Export preview):
#     all three StatusPillTemplate columns Width="120", none Width="110".
#  7. MultiBadge is live-wired (R5): x:Name exists, UpdateMultiBadge
#     sets it from Multi_BadgeFmt, and it is called from
#     LaunchSelectedWindows.
#  8. QueueList is a templated pill list: ItemTemplate with Running /
#     Queued / Waiting states and the Multi_Status* keys in all 4
#     languages.
#  9. Logs R7: no Category binding left in the logs list (third
#     encoding of Level — the Path icon + pill are the two that stay).
# 10. Dashboard emulator tile carries a real .cs-badge pill
#     (CornerRadius 999 + PillOrangeBgBrush + amber border).
#     v0.18 Item 3: the badge is IN-FLOW below the subtitle now,
#     not an absolute corner badge — at 148px tile width the HTML
#     corner badge overlapped the phone icon. v0.18 Item 8: the
#     border is the NoteAmberBorderBrush (LightBlue #F5D48B, pinned
#     by check-appearance Rule 2), not a literal hex.
# 11. Multi-window ready bar is a neutral blue note (NoteBlueBgBrush),
#     not a green ready bar.
# 12. No "Ready" item left in the Manager filter (audit §3 decision:
#     the dead Ready option was REMOVED, not given a state).
# 13. Pill_Paused is the short text in all 4 languages
#     (Paused / Ruka hua / থেমে আছে / En pausa).
# 14. The 8 new pill keys exist in all 4 languages.
# Negative test: run with -Negative to verify the script FAILS on the
# old pattern (Tailwind hex back in StatusPillTemplate + a dead badge).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$app = Get-Content -Raw (Join-Path $src 'App.xaml')
$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$mwcs = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')
$bw = Get-Content -Raw (Join-Path $src 'Views/BrowserWindow.xaml')
$bwcs = Get-Content -Raw (Join-Path $src 'Views/BrowserWindow.xaml.cs')

if ($Negative) {
  # Simulate the pre-0.16 patterns: Tailwind green back in the status
  # pill template, and the dead Add badge back on the Dashboard.
  $app = $app.Replace('Value="{StaticResource PillGreenBgBrush}"', 'Value="#DCFCE7"', 1)
  $mw = $mw.Replace('x:Name="DashCrTitle"', 'x:Name="DashCrTitle" Tag="Add_Badge"', 1)
}

$banned = @('#DCFCE7', '#15803D', '#DBEAFE', '#1D4ED8', '#FEE2E2', '#B91C1C', '#F1F5F9', '#64748B', '#FEF3C7')

function Get-Block($text, $startMarker, $endMarker) {
  $s = $text.IndexOf($startMarker)
  if ($s -lt 0) { return $null }
  $e = $text.IndexOf($endMarker, $s)
  if ($e -lt 0) { return $null }
  return $text.Substring($s, $e - $s)
}

# 1. Pill resources, exact HTML values.
$expected = @{
  PillGreenBg = '#E6F7EC'; PillGreenFg = '#137333'
  PillBlueBg = '#E6F0FE'; PillBlueFg = '#0B57D0'
  PillOrangeBg = '#FEF3E2'; PillOrangeFg = '#B45309'
  PillGreyBg = '#EEF1F5'; PillGreyFg = '#5F6368'
  PillRedBg = '#FDECEC'; PillRedFg = '#B3261E'
  PillPurpleBg = '#F1EAFE'; PillPurpleFg = '#6D28D9'
}
foreach ($k in $expected.Keys) {
  if ($app -notmatch [regex]::Escape("<Color x:Key=`"$k`">$($expected[$k])</Color>")) {
    $errors += "App.xaml : Pill colour '$k' must be $($expected[$k]) (HTML palette, single source of truth)"
  }
  if ($app -notmatch [regex]::Escape("<SolidColorBrush x:Key=`"${k}Brush`"")) {
    $errors += "App.xaml : Pill brush '${k}Brush' missing"
  }
}

# 2. No banned Tailwind hex inside any pill block.
$pillBlocks = @{
  'StatusPillTemplate (App.xaml)' = (Get-Block $app '<DataTemplate x:Key="StatusPillTemplate">' '</DataTemplate>')
  'QueueList template (MainWindow.xaml)' = (Get-Block $mw 'x:Name="QueueList"' '</ListBox>')
  'ExtStatusPill (MainWindow.xaml)' = (Get-Block $mw 'x:Name="ExtStatusPill"' '</Border>')
  'FillPill (BrowserWindow.xaml)' = (Get-Block $bw 'x:Name="FillPill"' '</Border>')
}
# Bulk / browser / logs row pills: the DataTemplates that bind Status /
# Level with Pill brushes — slice each list's template region.
foreach ($lb in 'BulkQueueList', 'BrowserList', 'LogsList') {
  $start = $mw.IndexOf("x:Name=`"$lb`"")
  if ($start -ge 0) {
    $end = $mw.IndexOf('</ListBox>', $start)
    if ($end -gt $start) { $pillBlocks["$lb template (MainWindow.xaml)"] = $mw.Substring($start, $end - $start) }
  }
}
foreach ($name in $pillBlocks.Keys) {
  $block = $pillBlocks[$name]
  if ($null -eq $block) { $errors += "$name : pill block not found — cannot verify its colours"; continue }
  foreach ($h in $banned) {
    if ($block -match [regex]::Escape($h)) {
      $errors += "$name : banned Tailwind pill colour $h inside a pill — use the Pill*Brush resources (HTML palette)"
    }
  }
  if ($block -notmatch 'Pill\w+Brush') {
    $errors += "$name : no Pill*Brush reference — the pill must use the HTML-palette resources"
  }
}

# 3. No hardcoded Color.FromRgb in the two pill methods (slice each
# method from its signature to the next member at the same indent).
function Get-Method($text, $name) {
  $s = $text.IndexOf("void $name(")
  if ($s -lt 0) { return $null }
  $e = $text.IndexOf("`n    private ", $s + 10)
  if ($e -lt 0) { $e = $text.IndexOf("`n    public ", $s + 10) }
  if ($e -lt 0) { return $text.Substring($s) }
  return $text.Substring($s, $e - $s)
}
foreach ($pair in @(@{ File = $mwcs; Name = 'UpdateExtensionStatus'; Label = 'MainWindow.xaml.cs' }, @{ File = $bwcs; Name = 'SetFillState'; Label = 'BrowserWindow.xaml.cs' })) {
  $body = Get-Method $pair.File $pair.Name
  if ($null -eq $body) { $errors += "$($pair.Label) : method $($pair.Name) not found"; continue }
  if ($body -match 'Color\.FromRgb') {
    $errors += "$($pair.Label) : $($pair.Name) still hardcodes Color.FromRgb — pill colours must come from PillBrushes"
  }
  if ($body -notmatch 'PillBrushes') {
    $errors += "$($pair.Label) : $($pair.Name) does not use PillBrushes"
  }
}

# 4. Dead TabItem pill style absent.
if ($app -match '<Style TargetType="TabItem">') {
  $errors += "App.xaml : dead TabItem pill style present — removed in v0.16 Task 2 (R9)"
}

# 5. Removed badges / flow strips / dead keys absent everywhere.
$deadKeys = @('Add_Badge', 'Cr_Badge', 'Emu_Badge', 'Set_ThemeLight', 'Mgr_FilterReady',
  'Br_FlowTitle', 'Cr_FlowTitle', 'Cr_FlowIntro', 'Flow_Email', 'Flow_Next',
  'Flow_Name', 'Flow_Dob', 'Flow_Captcha', 'Multi_QueuedSuffix', 'Multi_QueuedMaxSuffix')
$allText = @{ 'MainWindow.xaml' = $mw; 'App.xaml' = $app; 'MainWindow.xaml.cs' = $mwcs; 'BrowserWindow.xaml' = $bw; 'BrowserWindow.xaml.cs' = $bwcs }
foreach ($f in $allText.Keys) {
  foreach ($k in $deadKeys) {
    if ($allText[$f] -match [regex]::Escape($k)) {
      $errors += "$f : removed key '$k' still referenced (v0.16 Task 2 REMOVE list)"
    }
  }
}
foreach ($lang in 'en', 'ur', 'bn', 'es') {
  $dict = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
  foreach ($k in $deadKeys) {
    if ($dict -match [regex]::Escape("x:Key=`"$k`"")) {
      $errors += "Strings.$lang.xaml : removed key '$k' still defined"
    }
  }
}

# 6. Status columns 120, none 110.
$pillCols = [regex]::Matches($mw, 'Width="120" CellTemplate="\{StaticResource StatusPillTemplate\}"').Count
if ($pillCols -ne 3) { $errors += "MainWindow.xaml : expected 3 StatusPillTemplate columns at Width=120 (Dashboard / Manager / Export), found $pillCols" }
if ($mw -match 'Width="110" CellTemplate="\{StaticResource StatusPillTemplate\}"') {
  $errors += "MainWindow.xaml : a StatusPillTemplate column is still Width=110 — must be 120 (v0.16 Task 2)"
}

# 7. MultiBadge live-wired (R5).
if ($mw -notmatch 'x:Name="MultiBadge"') { $errors += "MainWindow.xaml : MultiBadge element missing" }
if ($mwcs -notmatch 'MultiBadge\.Text = L\.T\("Multi_BadgeFmt"') { $errors += "MainWindow.xaml.cs : MultiBadge is not set from Multi_BadgeFmt — the badge must show the live waiting count (R5)" }
if ($mwcs -notmatch 'UpdateMultiBadge\(') { $errors += "MainWindow.xaml.cs : UpdateMultiBadge helper missing" }
if (([regex]::Matches($mwcs, 'UpdateMultiBadge\(')).Count -lt 3) {
  $errors += "MainWindow.xaml.cs : UpdateMultiBadge is never called from LaunchSelectedWindows (expected pre-loop + post-loop calls)"
}

# 8. QueueList templated pill list with the three states.
$queue = Get-Block $mw 'x:Name="QueueList"' '</ListBox>'
if ($null -eq $queue) { $errors += "MainWindow.xaml : QueueList not found" }
else {
  foreach ($s in 'Running', 'Waiting') {
    if ($queue -notmatch [regex]::Escape("Value=`"$s`"")) { $errors += "MainWindow.xaml : QueueList template has no '$s' state pill" }
  }
  if ($queue -notmatch 'CornerRadius="999"') { $errors += "MainWindow.xaml : QueueList status pill is not CornerRadius 999" }
}
foreach ($lang in 'en', 'ur', 'bn', 'es') {
  $dict = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
  foreach ($k in 'Multi_StatusRunning', 'Multi_StatusQueued', 'Multi_StatusWaiting') {
    if ($dict -notmatch [regex]::Escape("x:Key=`"$k`"")) { $errors += "Strings.$lang.xaml : key '$k' missing — QueueList pill text is keyed from it" }
  }
}
if ($mwcs -notmatch 'new MultiQueueRow') { $errors += "MainWindow.xaml.cs : no MultiQueueRow items built for QueueList" }

# 9. Logs R7: no Category binding left.
if ($mw -match 'Binding Category') {
  $errors += "MainWindow.xaml : Logs list still binds Category — the third encoding of Level was removed in v0.16 Task 2 (R7)"
}

# 10. Dashboard emulator tile .cs-badge pill (in-flow below the
#     subtitle since v0.18 Item 3 — the HTML corner badge overlapped
#     the phone icon at 148px; border is NoteAmberBorderBrush since
#     v0.18 Item 8, LightBlue #F5D48B).
if ($mw -notmatch 'CornerRadius="999" Background="\{StaticResource PillOrangeBgBrush\}" BorderBrush="(\{StaticResource NoteAmberBorderBrush\}|#F5D48B)"') {
  $errors += "MainWindow.xaml : Dashboard emulator tile has no real .cs-badge pill (999 + PillOrangeBgBrush + amber border)"
}

# 11. Multi-window ready bar is a neutral blue note.
if ($mw -notmatch 'Background="\{StaticResource NoteBlueBgBrush\}"') {
  $errors += "MainWindow.xaml : multi-window ready bar is not the neutral blue note (NoteBlueBgBrush)"
}

# 12. No "Ready" item in the Manager filter.
$filter = Get-Block $mw 'x:Name="FilterCombo"' '</ComboBox>'
if ($null -eq $filter) { $errors += "MainWindow.xaml : FilterCombo not found" }
elseif ($filter -match 'Mgr_FilterReady') {
  $errors += "MainWindow.xaml : Manager filter still offers 'Ready' — the dead option was removed in v0.16 Task 2 (audit §3)"
}

# 13. Pill_Paused short in all 4 languages.
$pausedShort = @{ en = 'Paused'; ur = 'Ruka hua'; bn = 'থেমে আছে'; es = 'En pausa' }
foreach ($lang in 'en', 'ur', 'bn', 'es') {
  $dict = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
  if ($dict -notmatch [regex]::Escape("<system:String x:Key=`"Pill_Paused`">$($pausedShort[$lang])</system:String>")) {
    $errors += "Strings.$lang.xaml : Pill_Paused must be the short '$($pausedShort[$lang])' — the long text made the header pill jump width"
  }
}

# 14. The 8 new pill keys in all 4 languages.
$newKeys = @('Verify_PressHold', 'Verify_Taken', 'Br_Partial', 'Br_BuiltinHint',
  'Multi_StatusRunning', 'Multi_StatusQueued', 'Multi_StatusWaiting', 'Msg_TestLoginDismiss')
foreach ($lang in 'en', 'ur', 'bn', 'es') {
  $dict = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
  foreach ($k in $newKeys) {
    if ($dict -notmatch [regex]::Escape("x:Key=`"$k`"")) { $errors += "Strings.$lang.xaml : new key '$k' missing" }
  }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-pills NEGATIVE TEST FAILED: script passed on the old (Tailwind + dead badge) pattern'; exit 1 }
  Write-Host "check-pills negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}

if ($errors.Count -gt 0) {
  Write-Host "check-pills FAILED:"; $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-pills OK (HTML pill palette exact in App.xaml, no Tailwind hex in any pill block, PillBrushes in code-behind, dead TabItem/badges/flow keys gone, status columns 120, MultiBadge live, QueueList pill rows, Logs Category gone, CS badge + blue multi note present, Ready filter gone, Pill_Paused short + 8 new keys in all 4 languages)."
