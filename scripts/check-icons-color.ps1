# In-page icon colours (v0.16, Task 1 — rewritten from the v0.15
# glyph-based version: icons are now drawn Paths, so colours are
# checked on Path Fill, not on Text/Run Foreground). Catches
# regressions where a page icon slips back to a black/grey fill
# instead of its approved-design colour. The sidebar nav icons are
# EXCLUDED on purpose — they are baked SVG paths whose Foreground
# binding is owned by check-nav-ink.ps1; this script must never
# touch them.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Eye buttons: 5x GeoEyeSlash + 7x GeoEye Paths (5 buttons +
#     export preview + IP panel) all Fill #0F6CBD (blue) — the HTML
#     eye is the colourful emoji (design L109, L239).
#  2. Search icons: all three GeoSearch Paths (Dashboard, Manager,
#     Logs) Fill #0F6CBD, never grey.
#  3. Refresh icons: all GeoRefresh Paths in MainWindow.xaml are
#     #0F6CBD (8x: 5 regen + 3 refresh buttons) except one white
#     on a primary button; no grey refresh fill anywhere.
#  4. Card-title Path colours (design badges):
#       GeoPlus #16A34A x2 (Create/Personal, green badge #E6F7EC);
#       GeoDownload #7C3AED x2 (Export, purple badge #F1EAFE);
#       GeoInfo #0F6CBD x2, GeoMenu #0F6CBD x2, GeoPeople #0F6CBD
#       x2, GeoDesktop #0F6CBD x2, GeoEnvelope #0F6CBD x1,
#       GeoGear #0F6CBD x1 (blue badge #EAF2FB).
#  5. Built-in Browser toolbar: Back/Forward/Refresh/Home Paths
#     Fill #0F6CBD; address icon GeoLock #33465E, CAPTCHA icon
#     GeoShield #B45309; Min/Max/Close Paths Fill White; NewTab
#     GeoPlus #0B57D0.
#  6. Tab close Path (BrowserWindow.xaml.cs) is RedBrush; toast
#     dismiss GeoClose is RedBrush, toast check GeoCheck is
#     #16A34A; UpdateWindow GeoRefresh is White.
#  7. Sidebar untouched: zero BlueBrush/GreenLightBrush/PurpleBrush/
#     RedBrush inside the nav block (NavDashboard..NavSettings) —
#     nav icons keep their Foreground binding.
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
  $mw = $mw -replace 'Data="\{StaticResource GeoSearch\}" Fill="#0F6CBD"', 'Data="{StaticResource GeoSearch}" Fill="#64748B"'
  $mw = $mw -replace 'Data="\{StaticResource GeoEyeSlash\}" Fill="#0F6CBD"', 'Data="{StaticResource GeoEyeSlash}" Fill="#64748B"'
  $bw = $bw -replace 'Data="\{StaticResource GeoHome\}" Fill="#0F6CBD"', 'Data="{StaticResource GeoHome}" Fill="#64748B"'
}

function Count-Fill([string]$text, [string]$geo, [string]$fill) {
  return ([regex]::Matches($text, [regex]::Escape("Data=`"{StaticResource $geo}`" Fill=`"$fill`""))).Count
}

# 1. Eye buttons blue.
if ((Count-Fill $mw 'GeoEyeSlash' '#0F6CBD') -ne 5) { $errors += 'Expected 5 blue GeoEyeSlash paths, found ' + (Count-Fill $mw 'GeoEyeSlash' '#0F6CBD') }
if ((Count-Fill $mw 'GeoEye' '#0F6CBD') -ne 7) { $errors += 'Expected 7 blue GeoEye paths, found ' + (Count-Fill $mw 'GeoEye' '#0F6CBD') }
# 2. Search icons blue x3, none grey.
if ((Count-Fill $mw 'GeoSearch' '#0F6CBD') -ne 3) { $errors += 'Expected 3 blue search icons, found ' + (Count-Fill $mw 'GeoSearch' '#0F6CBD') }
if ($mw -match 'GeoSearch" Fill="#(64748B|5B6B84|33465E)"') { $errors += 'A grey search icon remains' }
# 3. Refresh icons blue x9 + one white, none grey.
# (v0.16 Task 6: the 9th is the bulk Failed-row Retry button.)
if ((Count-Fill $mw 'GeoRefresh' '#0F6CBD') -ne 9) { $errors += 'Expected 9 blue refresh icons in MainWindow, found ' + (Count-Fill $mw 'GeoRefresh' '#0F6CBD') }
if ((Count-Fill $mw 'GeoRefresh' '#FFFFFF') -ne 1) { $errors += 'Expected 1 white refresh icon in MainWindow, found ' + (Count-Fill $mw 'GeoRefresh' '#FFFFFF') }
if ($mw -match 'GeoRefresh" Fill="#(64748B|5B6B84|33465E)"') { $errors += 'A grey refresh icon remains' }
# 4. Card-title Path colours. (v0.16 Task 2 note: GeoEnvelope is 1,
#    not 3 — the shipped design has exactly one envelope card title
#    (Cr_UserPass, username + password); the other card titles carry
#    their own correct icons (accounts/people, export/download, ...),
#    so 3 was a wrong expectation, not two missing icons.)
$expect = @{
  'GeoPlus|#16A34A' = 2; 'GeoDownload|#7C3AED' = 2; 'GeoInfo|#0F6CBD' = 2
  'GeoMenu|#0F6CBD' = 2; 'GeoPeople|#0F6CBD' = 2; 'GeoDesktop|#0F6CBD' = 2
  'GeoEnvelope|#0F6CBD' = 1; 'GeoGear|#0F6CBD' = 1
}
foreach ($k in $expect.Keys) {
  $geo, $fill = $k -split '\|'
  $n = Count-Fill $mw $geo $fill
  if ($n -ne $expect[$k]) { $errors += "Expected $($expect[$k])x $geo $fill, found $n" }
}
# 5. Browser toolbar colours.
foreach ($geo in 'GeoArrowLeft', 'GeoArrowRight', 'GeoHome', 'GeoRefresh') {
  if ((Count-Fill $bw $geo '#0F6CBD') -ne 1) { $errors += "Browser nav icon $geo is not blue" }
}
if ((Count-Fill $bw 'GeoLock' '#33465E') -ne 1) { $errors += 'Address-bar icon is not GeoLock #33465E' }
if ((Count-Fill $bw 'GeoShield' '#B45309') -ne 1) { $errors += 'CAPTCHA icon is not GeoShield #B45309' }
foreach ($geo in 'GeoMinimize', 'GeoMaximize', 'GeoClose') {
  if ((Count-Fill $bw $geo 'White') -ne 1) { $errors += "Title-bar icon $geo is not White" }
}
if ((Count-Fill $bw 'GeoPlus' '#0B57D0') -ne 1) { $errors += 'New-tab icon is not GeoPlus #0B57D0' }
# 6. Tab close + toast dismiss red, toast check green, updater refresh white.
if ($bwCs -notmatch 'FindResource\("RedBrush"\)') { $errors += 'Tab close Path is not RedBrush' }
if ((Count-Fill $toast 'GeoClose' '{StaticResource RedBrush}') -ne 1) { $errors += 'Toast dismiss GeoClose is not RedBrush' }
if ((Count-Fill $toast 'GeoCheck' '#16A34A') -ne 1) { $errors += 'Toast check GeoCheck is not #16A34A' }
if ((Count-Fill $upd 'GeoRefresh' 'White') -ne 1) { $errors += 'UpdateWindow GeoRefresh is not White' }
# 7. Sidebar untouched.
$navStart = $mw.IndexOf('NavDashboard')
$navEnd = $mw.IndexOf('NavSettings')
if ($navStart -lt 0 -or $navEnd -lt $navStart) { $errors += 'Nav block not found — cannot prove the sidebar is untouched' }
else {
  $nav = $mw.Substring($navStart, ($navEnd - $navStart) + 2000)
  foreach ($b in 'BlueBrush', 'GreenLightBrush', 'PurpleBrush', 'RedBrush') {
    if ($nav -match [regex]::Escape($b)) { $errors += "Sidebar nav block contains $b — nav icons must keep their Foreground binding" }
  }
}

if ($errors.Count -gt 0) {
  Write-Host "check-icons-color: FAIL"
  foreach ($e in $errors) { Write-Host "  - $e" }
  exit 1
}
Write-Host "check-icons-color: PASS"
