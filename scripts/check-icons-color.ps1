# In-page icon colours (v0.16, Task 1 — rewritten from the v0.15
# glyph-based version: icons are now drawn Paths, so colours are
# checked on Path Fill, not on Text/Run Foreground). Catches
# regressions where a page icon slips back to a black/grey fill
# instead of its approved-design colour. The sidebar nav icons are
# EXCLUDED on purpose — they are baked SVG paths whose Foreground
# binding is owned by check-nav-ink.ps1; this script must never
# touch them.
#
# v0.18 (Item 8): fills are now BRUSH references ({DynamicResource
# AmberBrush} etc.), not literal hexes — the theme service recolours
# them. The LightBlue VALUES of those brushes are pinned to the old
# literals by check-appearance.ps1 Rule 2, so this script checks the
# brush NAME (the design intent) and check-appearance checks the
# value. Do NOT revert this script to literal hexes.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Eye buttons: 5x GeoEyeSlash + 7x GeoEye Paths (5 buttons +
#     export preview + IP panel) all Fill AmberBrush (blue) — the HTML
#     eye is the colourful emoji (design L109, L239).
#  2. Search icons: all three GeoSearch Paths (Dashboard, Manager,
#     Logs) Fill AmberBrush, never grey.
#  3. Refresh icons: all GeoRefresh Paths in MainWindow.xaml are
#     AmberBrush (7x: DashCrGenerate, CrGenerate, BulkSuggestNames,
#     BulkGenPass, BulkRegenRow, bulk Retry, bottom-row Refresh) and
#     zero white (v0.42: the 3 DOB regen icon-buttons became text
#     MiniButtons, the Browsers Refresh went light with an amber icon);
#     no grey refresh fill anywhere.
#  4. Card-title Path colours (design badges):
#       GeoPlus GreenLightBrush x2 (Create/Personal, green badge);
#       GeoDownload PurpleBrush x2 (Export, purple badge);
#       GeoInfo AmberBrush x2, GeoMenu AmberBrush x2, GeoPeople
#       AmberBrush x3 (v0.42: +1 Accounts card title "Your Outlook
#       Accounts", HTML parity), GeoDesktop AmberBrush x1 (Multi-Launch card
#       title — the second blue desktop was the Quick Access tile,
#       which v0.18 Item 3 recoloured green, see rule 4b),
#       GeoEnvelope AmberBrush x1, GeoGear AmberBrush x1.
#  4b. Quick Access tile monitor GeoDesktop is GreenLightBrush x1
#      (v0.18 Item 3: tiles colourful — globe blue, monitor green,
#      phone orange, background-play purple).
#  5. Built-in Browser toolbar: Back/Forward/Refresh/Home Paths
#     Fill AmberHoverBrush (v0.44 — AmberBrush is 2.31:1 on the Dark
#     CardBrush, AmberHoverBrush is 4.36:1; LightBlue/Green identical,
#     Amber 3.44:1 — all >= 3:1 for icons); address icon GeoLock
#     LabelTextBrush, CAPTCHA icon GeoShield PillOrangeFgBrush;
#     Min/Max/Close Paths Fill #FFE9CF (HTML .win-controls colour,
#     v0.43 — was White); NewTab GeoPlus AmberHoverBrush.
#  6. Tab close Path (BrowserWindow.xaml.cs) is RedBrush; toast
#     dismiss GeoClose is RedBrush, toast check GeoCheck is
#     GreenLightBrush; UpdateWindow GeoRefresh is White.
#  7. Sidebar untouched: zero BlueBrush/GreenLightBrush/PurpleBrush/
#     RedBrush inside the nav block (NavDashboard..NavSettings) —
#     v0.42: nav icons are fixed multi-colour hex fills, never theme
#     brushes, and never a Foreground binding (owned by
#     check-nav-ink.ps1 rules 2c/2d; this rule is the second pin).
# Negative test: run with -Negative to verify the script FAILS on
# the old patterns - a grey search icon, a grey eye fill, and a
# grey browser nav fill.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$bw = Get-Content -Raw (Join-Path $src 'Views/BrowserWindow.xaml')
$app = Get-Content -Raw (Join-Path $src 'App.xaml')
$bwCs = Get-Content -Raw (Join-Path $src 'Views/BrowserWindow.xaml.cs')
$toast = Get-Content -Raw (Join-Path $src 'Views/AppToast.xaml')
$upd = Get-Content -Raw (Join-Path $src 'Views/UpdateWindow.xaml')

if ($Negative) {
  # Old patterns: grey search, grey eye fill, grey nav fill.
  $mw = $mw -replace 'Data="\{StaticResource GeoSearch\}" Fill="\{DynamicResource AmberBrush\}"', 'Data="{StaticResource GeoSearch}" Fill="#64748B"'
  $mw = $mw -replace 'Data="\{StaticResource GeoEyeSlash\}" Fill="\{DynamicResource AmberBrush\}"', 'Data="{StaticResource GeoEyeSlash}" Fill="#64748B"'
  $bw = $bw -replace 'Data="\{StaticResource GeoHome\}" Fill="\{DynamicResource AmberHoverBrush\}"', 'Data="{StaticResource GeoHome}" Fill="#64748B"'
}

function Count-Fill([string]$text, [string]$geo, [string]$fill) {
  return ([regex]::Matches($text, [regex]::Escape("Data=`"{StaticResource $geo}`" Fill=`"$fill`""))).Count
}

# 1. Eye buttons blue.
if ((Count-Fill $mw 'GeoEyeSlash' '{DynamicResource AmberBrush}') -ne 5) { $errors += 'Expected 5 blue GeoEyeSlash paths, found ' + (Count-Fill $mw 'GeoEyeSlash' '{DynamicResource AmberBrush}') }
if ((Count-Fill $mw 'GeoEye' '{DynamicResource AmberBrush}') -ne 7) { $errors += 'Expected 7 blue GeoEye paths, found ' + (Count-Fill $mw 'GeoEye' '{DynamicResource AmberBrush}') }
# 2. Search icons blue x3, none grey (literal grey hex OR a grey brush).
if ((Count-Fill $mw 'GeoSearch' '{DynamicResource AmberBrush}') -ne 3) { $errors += 'Expected 3 blue search icons, found ' + (Count-Fill $mw 'GeoSearch' '{DynamicResource AmberBrush}') }
if ($mw -match 'GeoSearch" Fill="(#(64748B|5B6B84|33465E)|\{DynamicResource (MutedBrush|LabelTextBrush|TextBrush)\})"') { $errors += 'A grey search icon remains' }
# 3. Refresh icons blue x7 + zero white, none grey.
# (v0.16 Task 6: the 7th is the bulk Failed-row Retry button.)
# v0.42: was 9 blue + 1 white. The 3 DOB "Regenerate" icon-only
# buttons (Create / Bulk / Dashboard, GeoRefresh Width 40) became
# text MiniButtons ("Regenerate", HTML.mini-btn) — no icon any more;
# the Browsers Refresh button moved to the page-bottom row as a
# SecondaryButton with an AmberBrush icon (was PrimaryButton with a
# white icon). The 7 now: DashCrGenerate, CrGenerate,
# BulkSuggestNames, BulkGenPass, BulkRegenRow, bulk Retry,
# bottom-row RefreshBrowsersBtn.
if ((Count-Fill $mw 'GeoRefresh' '{DynamicResource AmberBrush}') -ne 7) { $errors += 'Expected 7 blue refresh icons in MainWindow, found ' + (Count-Fill $mw 'GeoRefresh' '{DynamicResource AmberBrush}') }
if ((Count-Fill $mw 'GeoRefresh' '#FFFFFF') -ne 0) { $errors += 'Expected 0 white refresh icons in MainWindow (v0.42: the Browsers Refresh button is a light SecondaryButton now), found ' + (Count-Fill $mw 'GeoRefresh' '#FFFFFF') }
if ($mw -match 'GeoRefresh" Fill="(#(64748B|5B6B84|33465E)|\{DynamicResource (MutedBrush|LabelTextBrush|TextBrush)\})"') { $errors += 'A grey refresh icon remains' }
# 4. Card-title Path colours. (v0.16 Task 2 note: GeoEnvelope is 1,
#    not 3 — the shipped design has exactly one envelope card title
#    (Cr_UserPass, username + password); the other card titles carry
#    their own correct icons (accounts/people, export/download, ...),
#    so 3 was a wrong expectation, not two missing icons.)
#    v0.18 Item 3: GeoDesktop is 1 here — the Quick Access tile
#    monitor went green (rule 4b), it no longer counts as a blue
#    card-title icon.
#    v0.42: GeoPeople is 3 — the Accounts card gained its HTML title
#    "Your Outlook Accounts" with a people icon (see rule 4 count).
$expect = @{
  'GeoPlus|{DynamicResource GreenLightBrush}' = 2; 'GeoDownload|{DynamicResource PurpleBrush}' = 2; 'GeoInfo|{DynamicResource AmberBrush}' = 2
  'GeoMenu|{DynamicResource AmberBrush}' = 2; 'GeoPeople|{DynamicResource AmberBrush}' = 3; 'GeoDesktop|{DynamicResource AmberBrush}' = 1
  'GeoEnvelope|{DynamicResource AmberBrush}' = 1; 'GeoGear|{DynamicResource AmberBrush}' = 1
}
foreach ($k in $expect.Keys) {
  $geo, $fill = $k -split '\|'
  $n = Count-Fill $mw $geo $fill
  if ($n -ne $expect[$k]) { $errors += "Expected $($expect[$k])x $geo $fill, found $n" }
}
# 4b. Quick Access tile monitor is green (v0.18 Item 3).
if ((Count-Fill $mw 'GeoDesktop' '{DynamicResource GreenLightBrush}') -ne 1) { $errors += 'Quick Access tile GeoDesktop is not GreenLightBrush' }
# 5. Browser toolbar colours.
foreach ($geo in 'GeoArrowLeft', 'GeoArrowRight', 'GeoHome', 'GeoRefresh') {
  if ((Count-Fill $bw $geo '{DynamicResource AmberHoverBrush}') -ne 1) { $errors += "Browser nav icon $geo is not AmberHoverBrush (v0.44 — AmberBrush is 2.31:1 in Dark)" }
}
if ((Count-Fill $bw 'GeoLock' '{DynamicResource LabelTextBrush}') -ne 1) { $errors += 'Address-bar icon is not GeoLock LabelTextBrush' }
if ((Count-Fill $bw 'GeoShield' '{DynamicResource PillOrangeFgBrush}') -ne 1) { $errors += 'CAPTCHA icon is not GeoShield PillOrangeFgBrush' }
foreach ($geo in 'GeoMinimize', 'GeoMaximize', 'GeoClose') {
  if ((Count-Fill $bw $geo '#FFE9CF') -ne 1) { $errors += "Title-bar icon $geo is not #FFE9CF (HTML .win-controls, v0.43)" }
}
if ((Count-Fill $bw 'GeoPlus' '{DynamicResource AmberHoverBrush}') -ne 1) { $errors += 'New-tab icon is not GeoPlus AmberHoverBrush' }
# 6. Tab close + toast dismiss red, toast check green, updater refresh white.
if ($bwCs -notmatch 'FindResource\("RedBrush"\)') { $errors += 'Tab close Path is not RedBrush' }
if ((Count-Fill $toast 'GeoClose' '{DynamicResource RedBrush}') -ne 1) { $errors += 'Toast dismiss GeoClose is not RedBrush' }
if ((Count-Fill $toast 'GeoCheck' '{DynamicResource GreenLightBrush}') -ne 1) { $errors += 'Toast check GeoCheck is not GreenLightBrush' }
if ((Count-Fill $upd 'GeoRefresh' 'White') -ne 1) { $errors += 'UpdateWindow GeoRefresh is not White' }
# 7. Sidebar untouched (v0.42: nav icons are fixed multi-colour hex
# fills — no theme brush, no Foreground binding — in the nav block).
$navStart = $mw.IndexOf('NavDashboard')
$navEnd = $mw.IndexOf('NavSettings')
if ($navStart -lt 0 -or $navEnd -lt $navStart) { $errors += 'Nav block not found — cannot prove the sidebar is untouched' }
else {
  $nav = $mw.Substring($navStart, ($navEnd - $navStart) + 2000)
  foreach ($b in 'BlueBrush', 'GreenLightBrush', 'PurpleBrush', 'RedBrush') {
    if ($nav -match [regex]::Escape($b)) { $errors += "Sidebar nav block contains $b — v0.42 nav icons use fixed multi-colour hex fills, never theme brushes" }
  }
  if ($nav -match 'Fill="\{Binding Foreground') { $errors += 'Sidebar nav block binds Foreground — v0.42 nav icons use fixed multi-colour hex fills only' }
}

if ($errors.Count -gt 0) {
  if ($Negative) {
    Write-Host "check-icons-color negative test OK (script correctly fails on the old patterns: $($errors.Count) error(s))."
    exit 0
  }
  Write-Host "check-icons-color: FAIL"
  foreach ($e in $errors) { Write-Host "  - $e" }
  exit 1
}
if ($Negative) { Write-Host 'check-icons-color NEGATIVE TEST FAILED: script passed on the old patterns'; exit 1 }
Write-Host "check-icons-color: PASS"
