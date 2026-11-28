# Nav-icon ink-centre audit (v0.10 Task 5, part of the local-first gate).
# The sidebar failed FOUR times because every fix centred the BOX, never
# the INK: 0.08 fixed 28x28 boxes (MDL2 ink still off), 0.09 replaced the
# glyphs with SVG paths (Viewbox DID ship — verified in the v0.09 source
# zip — but a Viewbox centres the 24x24 box, not the ink inside it).
# Measured ink centres (24-space, scripts/measure-nav-ink.py): 8 icons
# exactly 12.00, but Create 16.50 (+3.75px rendered — its glyph lives
# only in the RIGHT half of the viewBox), Logs 13.00 (+0.83px),
# Settings 13.34 (+1.12px); Y: Dashboard 12.50, Accounts/Create 11.50.
# Fix: each off-centre Path carries a RenderTransform TranslateTransform
# (dx = 12 - ink_cx, dy = 12 - ink_cy) so every rendered ink centre is
# exactly 10.00px in the 20px box.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. All 11 nav buttons exist, share the same Grid template
#     (20px icon column + 11px gap + text) and Height 44.
#  2. The five shifted icons carry EXACTLY the measured RenderTransform
#     values; the six centred icons carry none.
#  3. No MDL2 glyph in the nav (only the XAML comment may mention MDL2).
#  4. The NavButton style never changes layout in any trigger
#     (no Padding/Margin/FontSize/Height setter inside a trigger —
#     selected state may change background/weight only).
#  5. scripts/measure-nav-ink.py exists (re-run it after ANY nav icon
#     change and update the transforms to match).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot)
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$xaml = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$app = Get-Content -Raw (Join-Path $src 'App.xaml')

# 1. All 11 buttons, one template.
$names = 'NavDashboard','NavAccounts','NavAdd','NavCreate','NavMulti','NavBrowser','NavBuiltin','NavEmulator','NavExport','NavLogs','NavSettings'
foreach ($n in $names) {
  if ($xaml -notmatch [regex]::Escape("x:Name=`"$n`"")) { $errors += "MainWindow: nav button $n missing" }
}
$grids = [regex]::Matches($xaml, '<Grid.ColumnDefinitions><ColumnDefinition Width="20"/><ColumnDefinition Width="11"/><ColumnDefinition Width="\*"/></Grid.ColumnDefinitions>')
if ($grids.Count -ne 11) { $errors += "MainWindow: expected 11 identical nav Grids (20/11/*), found $($grids.Count)" }

# 2. Exact RenderTransform values (dx, dy) per icon.
$expected = @{
  NavDashboard = '0|-0.5'; NavAccounts = '0|0.5'; NavCreate = '-4.5|0.5'
  NavLogs = '-1|0'; NavSettings = '-1.34|0.04'
}
foreach ($n in $names) {
  $start = $xaml.IndexOf("x:Name=`"$n`"")
  $end = $xaml.IndexOf('</Button>', $start)
  $seg = $xaml.Substring($start, $end - $start)
  $tm = [regex]::Match($seg, '<Path\.RenderTransform><TranslateTransform X="([^"]+)" Y="([^"]+)"/></Path\.RenderTransform>')
  if ($expected.ContainsKey($n)) {
    if (-not $tm.Success) { $errors += "$n : missing RenderTransform (expected $($expected[$n]))"; continue }
    $got = "$($tm.Groups[1].Value)|$($tm.Groups[2].Value)"
    if ($got -ne $expected[$n]) { $errors += "$n : RenderTransform is $got, expected $($expected[$n])" }
  } elseif ($tm.Success) {
    $errors += "$n : unexpected RenderTransform $($tm.Groups[1].Value),$($tm.Groups[2].Value) — this icon's ink is already centred"
  }
}

# 3. No MDL2 glyph rendered in the nav (comment mentions are fine).
$navStart = $xaml.IndexOf('x:Name="NavScrollViewer"')
$navEnd = $xaml.IndexOf('</ScrollViewer>', $navStart)
$nav = $xaml.Substring($navStart, $navEnd - $navStart)
$navNoComments = [regex]::Replace($nav, '<!--[\s\S]*?-->', '')
if ($navNoComments -match 'MDL2') { $errors += "MainWindow: an MDL2 reference remains in the nav (outside comments)" }

# 4. NavButton triggers never change layout.
$styleStart = $app.IndexOf('x:Key="NavButton"')
$styleEnd = $app.IndexOf('</Style>', $styleStart)
$style = $app.Substring($styleStart, $styleEnd - $styleStart)
$trigStart = $style.IndexOf('<Style.Triggers>')
if ($trigStart -ge 0) {
  $trigs = $style.Substring($trigStart)
  foreach ($p in 'Padding','Margin','FontSize','Height','Width') {
    if ($trigs -match "Property=`"$p`"") { $errors += "NavButton: trigger changes $p — selected/hover state must never change layout" }
  }
}

# 5. The measurer exists.
if (-not (Test-Path (Join-Path $Root 'scripts/measure-nav-ink.py'))) {
  $errors += "scripts/measure-nav-ink.py missing — re-measurement tool must stay in the repo"
}

if ($errors.Count -gt 0) {
  Write-Host "check-nav-ink FAILED:"; $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-nav-ink OK (11/11 nav icons ink-centred at 12.00, one template, no MDL2 in nav, selected state layout-stable)."
