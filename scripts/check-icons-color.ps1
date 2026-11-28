# In-page icon colours (v0.15, Task 5, part of the local-first gate).
# Catches regressions where a page icon slips back to a black/grey
# line glyph instead of its approved-design colour. The sidebar nav
# icons are EXCLUDED on purpose — they are baked SVG paths whose
# Foreground binding is owned by check-nav-ink.ps1; this script must
# never touch them.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Eye buttons: the EyeButton style (App.xaml, one place for all
#     five eye buttons) has Foreground BlueBrush (#0F6CBD) — the
#     HTML eye is the colourful 👁 emoji (design L109, L239).
#  2. Search icons: all three ⌕ glyphs (Dashboard, Manager, Logs)
#     are BlueBrush, never MutedBrush.
#  3. Regenerate icons: all five icon-only ↻ buttons (3x DOB regen,
#     dashboard generate, bulk row regen) carry an explicit blue
#     Foreground — a bare SecondaryButton renders dark text.
#  4. Card-title glyphs carry their design colour:
#       ＋ Create/Personal = GreenLightBrush (HTML L234/L344, green
#         badge #E6F7EC); ▦ Bulk + ⬇ Export = PurpleBrush (HTML
#         L382/L569, purple badge #F1EAFE); ✉ UserPass, 🗔 Launch,
#         ☰ Queue, ⚙ Defaults, ⓘ Log = BlueBrush (HTML L359/L429/
#         L446/L473/L252, blue badge #EAF2FB).
#  5. Built-in Browser toolbar: Back/Forward/Refresh/Home glyphs are
#     BlueBrush (HTML .bnew + is #0B57D0, design L132); the address
#     icon is the 🔒 emoji and the CAPTCHA icon the 🛡 emoji (HTML
#     L523/L526) — no grey MDL2 E72E/EA18 glyphs remain in-page.
#  6. Tab close glyph (BrowserWindow.xaml.cs) is RedBrush, like the
#     HTML .btab .x hover colour (design L131); toast dismiss ✕
#     (AppToast.xaml) is RedBrush too.
#  7. Sidebar untouched: zero BlueBrush/GreenLightBrush/PurpleBrush/
#     RedBrush inside the nav block (NavDashboard..NavSettings) —
#     nav icons keep their Foreground binding.
# Negative test: run with -Negative to verify the script FAILS on the
# old patterns - a grey search icon, a grey eye style, and a grey
# browser nav glyph.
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

if ($Negative) {
  # Old patterns: grey search, grey eye style, grey nav glyph.
  $mw = $mw -replace 'Text="⌕" Foreground="\{StaticResource BlueBrush\}"', 'Text="⌕" Foreground="{StaticResource MutedBrush}"'
  $app = $app -replace '(?s)(EyeButton.*?Foreground" Value=")\{StaticResource BlueBrush\}', '$1{StaticResource MutedBrush}'
  $bw = $bw -replace 'Foreground="\{StaticResource BlueBrush\}"/></Button>', 'Foreground="{StaticResource LabelTextBrush}"/></Button>'
}

# 1. EyeButton style is blue.
if ($app -notmatch '(?s)EyeButton.*?Foreground" Value="\{StaticResource BlueBrush\}"') {
  $errors += 'EyeButton style Foreground is not BlueBrush (all 5 eye buttons render grey)'
}
# 2. Search icons blue x3, none grey.
$blueSearch = ([regex]::Matches($mw, 'Text="⌕" Foreground="\{StaticResource BlueBrush\}"')).Count
if ($blueSearch -ne 3) { $errors += "Expected 3 blue search icons, found $blueSearch" }
if ($mw -match 'Text="⌕" Foreground="\{StaticResource MutedBrush\}"') {
  $errors += 'A grey (MutedBrush) search icon remains'
}
# 3. All five icon-only regen buttons are blue.
$blueRegen = ([regex]::Matches($mw, 'Content="↻"[^>]*Foreground="\{StaticResource BlueBrush\}"')).Count
if ($blueRegen -ne 5) { $errors += "Expected 5 blue regen icons, found $blueRegen" }
# 4. Card-title glyph colours.
$expect = @{
  '＋' = 'GreenLightBrush'; '▦' = 'PurpleBrush'; '⬇' = 'PurpleBrush'
  '✉' = 'BlueBrush'; '🗔' = 'BlueBrush'; '☰' = 'BlueBrush'
  '⚙' = 'BlueBrush'; 'ⓘ' = 'BlueBrush'
}
foreach ($g in $expect.Keys) {
  $want = $expect[$g]
  if ($mw -notmatch [regex]::Escape("<Run Text=`"$g  `" Foreground=`"{StaticResource $want}`"")) {
    $errors += "Card-title glyph '$g' is not $want"
  }
}
# 5. Browser toolbar blue x4 + emoji lock/shield, no grey MDL2 glyphs.
$blueNav = ([regex]::Matches($bw, 'Foreground="\{StaticResource BlueBrush\}"/></Button>')).Count
if ($blueNav -ne 4) { $errors += "Expected 4 blue browser nav glyphs, found $blueNav" }
if ($bw -notmatch 'Text="🔒" FontFamily="Segoe UI Emoji"') { $errors += 'Address-bar icon is not the 🔒 emoji' }
if ($bw -notmatch 'Text="🛡" FontFamily="Segoe UI Emoji"') { $errors += 'CAPTCHA icon is not the 🛡 emoji' }
if ($bw -match '&#xE72E;|&#xEA18;') { $errors += 'A grey MDL2 address/CAPTCHA glyph remains in BrowserWindow.xaml' }
# 6. Tab close + toast dismiss red.
if ($bwCs -notmatch 'FindResource\("RedBrush"\)') { $errors += 'Tab close glyph is not RedBrush' }
if ($toast -notmatch 'Text="✕"[^>]*Foreground="\{StaticResource RedBrush\}"') { $errors += 'Toast dismiss ✕ is not RedBrush' }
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
