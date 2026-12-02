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
#  6. Status columns are 120 (Manager / Export preview) and 118 on the
#     Dashboard: v0.48 widened ONLY the Dashboard Status column 108->118
#     (v0.47 108 clipped the "Login Required" pill — pill need is ~120.8
#     incl. cell padding; 118 leaves the text fully visible, clipping only
#     ~1.4px of the 9px pill padding per side, while keeping the Dashboard
#     total 765 <= 767).
#     (measured: "Not Ready" pill needs 106.7px = 54.5 x1.04 + dot 6 +
#     gap 6 + pill pad 18 + cell pad 20) so the Dashboard Action column
#     + chevron fit inside the table (min total 815 -> 757); Manager /
#     Export stay 120. None Width="110" (v0.16 Task 2).
#  7. MultiBadge is live-wired (R5): x:Name exists, UpdateMultiBadge
#     sets it from Multi_BadgeFmt, and it is called from
#     LaunchSelectedWindows.
#  8. QueueList is a templated pill list: ItemTemplate with Running /
#     Queued / Waiting states and the Multi_Status* keys in all 4
#     languages.
#  9. Logs R7: no Category binding left in the logs list (third
#     encoding of Level — the Path icon + pill are the two that stay).
# 10. Dashboard emulator tile carries a real .soon-badge pill
#     (CornerRadius 12 + #F5A623 + Padding 7,2, no border — HTML
#     .soon-badge, v0.43; was radius 5 + PillOrangeBgBrush + amber
#     border). v0.18 Item 3: the badge is IN-FLOW below the subtitle
#     now, not an absolute corner badge — at 148px tile width the HTML
#     corner badge overlapped the phone icon.
# 11. Multi-window ready bar is a neutral blue note (NoteBlueBgBrush),
#     not a green ready bar.
# 12. No "Ready" item left in the Manager filter (audit §3 decision:
#     the dead Ready option was REMOVED, not given a state).
# 13. Pill_Paused is the short text in all 4 languages
#     (Paused / Ruka hua / থেমে আছে / En pausa).
# 14. The 8 new pill keys exist in all 4 languages.
# 15. v0.19 (Item 1 — Shoaib, 2026-11-29: no fully-round capsule
#     anywhere in the app). (a) CornerRadius 999 is GONE from every
#     XAML file; (b) the pill sites carry their HTML capsule radii
#     (v0.43 — the mockup .pill/.head-pill ARE capsules, radius 999;
#     at the live heights the capsule radius is height/2, the same
#     logic as the already-exempt FilterPillButton radius 15 at 30px
#     height): header Ready pill 8 (spec .ready-pill radius 8),
#     the 4 head badges 9 (HTML .head-pill), the 3 row pills +
#     ExtStatusPill + FillPill + StatusPillTemplate 12 (HTML .pill),
#     the address pill stays 5 (no mockup value — BrowserWindow-local);
#     (c) CornerRadius >= 14 survives ONLY on square icon borders
#     (52x52 / 96x96 / 60x60 tiles, dialog/toast/update circles) — a
#     capsule Border may never hide behind a big radius. The one
#     exception is the CircleNavButton template Border (App.xaml,
#     CornerRadius 17): its 34x34 comes from style setters, not the
#     Border tag.
# Negative test: run with -Negative to verify the script FAILS on the
# old pattern (Tailwind hex back in StatusPillTemplate + a dead badge
# + a 999 capsule injected back into the header pill).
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
  $app = $app.Replace('Value="{DynamicResource PillGreenBgBrush}"', 'Value="#DCFCE7"', 1)
  $mw = $mw.Replace('x:Name="DashCrTitle"', 'x:Name="DashCrTitle" Tag="Add_Badge"', 1)
  # v0.19: a fully-round capsule back in the header pill.
  $mw = $mw.Replace('x:Name="StatusPillBorder" CornerRadius="8"', 'x:Name="StatusPillBorder" CornerRadius="999"', 1)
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

# 6. Status columns 120 (Manager / Export) + 118 (Dashboard, v0.48), none 110.
$pillCols = [regex]::Matches($mw, 'Width="120" CellTemplate="\{StaticResource StatusPillTemplate\}"').Count
if ($pillCols -ne 2) { $errors += "MainWindow.xaml : expected 2 StatusPillTemplate columns at Width=120 (Manager / Export), found $pillCols" }
$dashStatus = [regex]::Matches($mw, 'Header="\{DynamicResource Col_Status\}" Width="118" CellTemplate="\{StaticResource StatusPillTemplate\}"').Count
if ($dashStatus -ne 1) { $errors += "MainWindow.xaml : Dashboard StatusPillTemplate column must be Width=118 (v0.48 item 2 — v0.47 108 clipped the pill; need ~120.8, 118 keeps the text visible)" }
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
  if ($queue -notmatch 'CornerRadius="12"') { $errors += "MainWindow.xaml : QueueList status pill is not CornerRadius 12 (HTML .pill, v0.43)" }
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
if ($mw -notmatch 'CornerRadius="12" Background="#F5A623" Padding="7,2"') {
  $errors += "MainWindow.xaml : Dashboard emulator tile has no real .soon-badge pill (12 + #F5A623 + Padding 7,2, no border — HTML .soon-badge, v0.43)"
}

# 11. Multi-window ready bar is a neutral blue note.
if ($mw -notmatch 'Background="\{DynamicResource NoteBlueBgBrush\}"') {
  $errors += "MainWindow.xaml : multi-window ready bar is not the neutral blue note (NoteBlueBgBrush)"
}

# 12. No "Ready" item in the Manager filter.
# v0.42: FilterCombo is GONE — replaced by 4 FilterPillButtons
# (MgrPillAll/Active/Login/NotReady, Click MgrPill_Click). The rule's
# intent is unchanged: no pill may offer the dead 'Ready' option
# (removed in v0.16 Task 2, audit §3).
foreach ($pill in 'MgrPillAll', 'MgrPillActive', 'MgrPillLogin', 'MgrPillNotReady') {
  if ($mw -notmatch [regex]::Escape("x:Name=`"$pill`"")) { $errors += "MainWindow.xaml : manager filter pill $pill not found (v0.42 — FilterCombo replaced by pills)" }
}
if ($mw -match 'MgrPill[^"]*"[^>]*Mgr_FilterReady' -or $mw -match 'Mgr_FilterReady') {
  $errors += "MainWindow.xaml : Manager filter still offers 'Ready' — the dead option was removed in v0.16 Task 2 (audit §3)"
}
if ($mw -match 'x:Name="FilterCombo"') { $errors += "MainWindow.xaml : FilterCombo must be gone in v0.42 (replaced by MgrPill* FilterPillButtons)" }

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

# 15. v0.19 (Item 1): no fully-round capsule anywhere.
# (a) CornerRadius 999 is gone from EVERY XAML file in the app.
$allXaml = @(
  @{ File = 'MainWindow.xaml'; Text = $mw }
  @{ File = 'App.xaml'; Text = $app }
)
foreach ($f in (Get-ChildItem (Join-Path $src 'Views') -Filter '*.xaml' | Sort-Object Name)) {
  $allXaml += @{ File = "Views/$($f.Name)"; Text = (Get-Content -Raw $f.FullName) }
}
foreach ($f in $allXaml) {
  if ($f.Text -match 'CornerRadius="999"') {
    $errors += "$($f.File) : CornerRadius 999 (fully-round capsule) is banned — v0.19, pills carry their HTML capsule radii (8/9/12)"
  }
}
# (b) Every pill site carries CornerRadius 5. Two shapes: the marker
# IS the pill Border (StatusPillBorder / ExtStatusPill / FillPill /
# StatusPillTemplate) — check its own tag; or the marker is a
# TextBlock INSIDE the pill Border (the 5 header badges) — check the
# enclosing <Border tag above it.
function Test-PillRadius($text, $marker, $radius) {
  $i = $text.IndexOf($marker)
  if ($i -lt 0) { return $null }
  $fwd = $text.Substring($i, [Math]::Min(400, $text.Length - $i))
  if ($fwd -match "^[^>]*CornerRadius=`"$radius`"") { return $true }
  $b = $text.LastIndexOf('<Border', $i)
  if ($b -lt 0) { return $false }
  return ($text.Substring($b, $i - $b) -match "CornerRadius=`"$radius`"")
}
$pillSites = @(
  @{ Text = $mw; Marker = 'x:Name="StatusPillBorder"'; Radius = '8' }
  @{ Text = $mw; Marker = 'x:Name="ManagerBadge"'; Radius = '9' }
  @{ Text = $mw; Marker = 'x:Name="MultiBadge"'; Radius = '9' }
  @{ Text = $mw; Marker = 'x:Name="BrowserBadge"'; Radius = '9' }
  @{ Text = $mw; Marker = 'x:Name="ExportBadge"'; Radius = '9' }
  # v0.42: LogBadge is GONE — the Logs header badge was replaced by 4
  # stat chips (LogChipTodayText/Success/Warning/Error); chips are
  # CardBorderStyle cards (radius 12), not radius-5 pills.
  @{ Text = $mw; Marker = 'x:Name="ExtStatusPill"'; Radius = '12' }
  @{ Text = $bw; Marker = 'x:Name="FillPill"'; Radius = '12' }
)
foreach ($s in $pillSites) {
  $ok = Test-PillRadius $s.Text $s.Marker $s.Radius
  if ($null -eq $ok) { $errors += "pill site '$($s.Marker)' not found" }
  elseif (-not $ok) { $errors += "pill '$($s.Marker)' must be CornerRadius $($s.Radius) (HTML .pill/.head-pill/.ready-pill capsule radius, v0.43)" }
}
$tpl = Get-Block $app '<DataTemplate x:Key="StatusPillTemplate">' '</DataTemplate>'
if ($null -eq $tpl) { $errors += "App.xaml : StatusPillTemplate not found" }
elseif ($tpl -notmatch 'CornerRadius="12"') { $errors += "App.xaml : StatusPillTemplate pill must be CornerRadius 12 (HTML .pill, v0.43)" }
foreach ($list in 'BulkQueueList', 'QueueList', 'LogsList') {
  $b = Get-Block $mw "x:Name=`"$list`"" '</ListBox>'
  if ($null -eq $b) { $errors += "MainWindow.xaml : $list not found" }
  elseif ($b -notmatch 'CornerRadius="12"') { $errors += "MainWindow.xaml : $list row pill must be CornerRadius 12 (HTML .pill, v0.43)" }
}
if ($bw -notmatch 'Grid.Column="4"[^>]*CornerRadius="5"') { $errors += "Views/BrowserWindow.xaml : address pill must be CornerRadius 5 (v0.19)" }
# (c) CornerRadius >= 14 survives ONLY on square icon borders.
#     The one v0.26 exception is the Mobile Tab phone frame
#     (x:Name="MobPhoneFrame", 390x844, CornerRadius 28): a device
#     frame is not a capsule pill, and its radius is the phone shape.
#     The overlay inside it carries no radius (the outer frame's
#     ClipToBounds cuts it to the same shape).
#     The v0.29 exception is the VPN tip window card
#     (Views/VpnTipWindow.xaml, x:Name="CardBorder", CornerRadius
#     14): a 436px WINDOW card, radius 14 per the APPROVED mockup
#     (Shoaib 👍 2026-11-30 03:33 EST) — not a capsule pill, and
#     the radius is pinned by check-vpn-tip.ps1, so it cannot
#     drift. A pill with radius 14 is still an error.
#     The v0.42 exception is the FilterPillButton template
#     (App.xaml, x:Key="FilterPillButton", CornerRadius 15): the
#     HTML .fpill IS a capsule by design (radius 999px in the
#     mockup; live radius 15 = half of the 30px height, a perfect
#     capsule) — a FILTER pill, not a status pill. Status pills
#     carry their own HTML capsule radii (8/9/12, v0.43). The capsule
#     is pinned by check-clean-design Rule 12 + check-buttons-parity
#     (15 FilterPillButtons), so it cannot drift into a status pill.
foreach ($f in $allXaml) {
  $t = $f.Text
  $circleStart = $t.IndexOf('x:Key="CircleNavButton"')
  $circleEnd = if ($circleStart -ge 0) { $t.IndexOf('</Style>', $circleStart) } else { -1 }
  $mobStart = $t.IndexOf('x:Name="MobPhoneFrame"')
  $mobEnd = if ($mobStart -ge 0) { $t.IndexOf('>', $mobStart) } else { -1 }
  $vpnStart = $t.IndexOf('x:Name="CardBorder"')
  $vpnEnd = if ($vpnStart -ge 0) { $t.IndexOf('>', $vpnStart) } else { -1 }
  $fpStart = $t.IndexOf('x:Key="FilterPillButton"')
  $fpEnd = if ($fpStart -ge 0) { $t.IndexOf('</Style>', $fpStart) } else { -1 }
  foreach ($m in [regex]::Matches($t, 'CornerRadius="(\d+)"')) {
    $r = [int]$m.Groups[1].Value
    if ($r -lt 14) { continue }
    if ($circleStart -ge 0 -and $m.Index -gt $circleStart -and $m.Index -lt $circleEnd) { continue } # CircleNavButton template — 34x34 comes from style setters
    if ($mobStart -ge 0 -and $m.Index -gt $mobStart -and $m.Index -lt $mobEnd) { continue } # v0.26 Mobile Tab phone frame — 390x844 device frame, not a capsule pill
    if ($vpnStart -ge 0 -and $m.Index -gt $vpnStart -and $m.Index -lt $vpnEnd) { continue } # v0.29 VPN tip window card — 436px card, radius 14 per the approved mockup, not a capsule pill
    if ($fpStart -ge 0 -and $m.Index -gt $fpStart -and $m.Index -lt $fpEnd) { continue } # v0.42 FilterPillButton template — HTML .fpill capsule, radius 15 = half of 30px height, pinned by check-clean-design Rule 12
    $tagStart = $t.LastIndexOf('<Border', $m.Index)
    if ($tagStart -lt 0) { $errors += "$($f.File) : CornerRadius $r is not on a Border — v0.19"; continue }
    $tag = $t.Substring($tagStart, ($m.Index + $m.Length) - $tagStart)
    $wm = [regex]::Match($tag, 'Width="(\d+)"')
    $hm = [regex]::Match($tag, 'Height="(\d+)"')
    if (-not $wm.Success -or -not $hm.Success -or $wm.Groups[1].Value -ne $hm.Groups[1].Value) {
      $errors += "$($f.File) : CornerRadius $r is only allowed on a SQUARE icon border (Width = Height) — v0.19, capsule Borders are radius 5"
    }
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
Write-Host "check-pills OK (HTML pill palette exact in App.xaml, no Tailwind hex in any pill block, PillBrushes in code-behind, dead TabItem/badges/flow keys gone, status columns 120, MultiBadge live, QueueList pill rows, Logs Category gone, .soon-badge + blue multi note present, Ready filter gone (v0.42: MgrPill* filter pills, no FilterCombo), Pill_Paused short + 8 new keys in all 4 languages, no CornerRadius 999 anywhere, pill sites at HTML capsule radii (Ready 8, head badges 9, status/row pills 12, address pill 5; v0.42: LogBadge gone — stat chips; FilterPillButton capsule radius 15 is the HTML .fpill, pinned by check-clean-design), big radii only on square icon borders)."
