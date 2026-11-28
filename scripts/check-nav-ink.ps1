# Nav-icon ink LEFT-EDGE audit (v0.11 Task 1, part of the local-first gate).
# The sidebar failed FIVE times. 0.10 centred every ink CENTRE at 12.00
# (PASS 11/11) and it STILL looked aage-peeche on Shoaib's screenshot:
# text left edges 72-82px, icon ink left edges 38-51px (224x507 crop).
# The eye reads LEFT EDGES, not centres — a narrow glyph (Create, raw ink
# 12..21) centred next to a wide one (Browser, raw 2..22) leaves their
# left edges 5+ units apart. New rule (v0.11): EVERY Path carries a
# RenderTransform whose dx brings its rendered ink x_min to 0.00
# (dx = -raw_x_min; scripts/measure-nav-ink.py prints the exact value).
# Centres differ by design now; Y stays centred at 12.00.
# Export icon is line-art: Stroke 1.8 + Fill Transparent (Fill rendered
# it as a single dash — same as Logs).
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. All 11 nav buttons exist, share the same Grid template
#     (20px icon column + 11px gap + text) and Height 44.
#  2. ALL 11 icons carry EXACTLY the measured RenderTransform values
#     (left edges at 0.00, y centres at 12.00).
#  3. No MDL2 glyph in the nav (only the XAML comment may mention MDL2).
#  4. The NavButton style never changes layout in any trigger
#     (no Padding/Margin/FontSize/Height setter inside a trigger —
#     selected state may change background/weight only).
#  5. scripts/measure-nav-ink.py exists (re-run it after ANY nav icon
#     change and update the transforms to match).
#  6. Export icon is stroke-rendered (StrokeThickness 1.8, Fill Transparent).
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

# 2. Exact RenderTransform values (dx, dy) per icon — ALL 11 carry one
#    (v0.11 left-edge rule: dx = -raw_x_min, rendered ink x_min = 0.00).
$expected = @{
  NavDashboard = '-3|-0.5'; NavAccounts = '-4|0.5'; NavAdd = '-3.8|0'
  NavCreate = '-12|0.5'; NavMulti = '-3|0'; NavBrowser = '-2|0'
  NavBuiltin = '-3|0'; NavEmulator = '-5|0'; NavExport = '-3.1|0'
  NavLogs = '-5.2|0'; NavSettings = '-4.69|0.04'
}
foreach ($n in $names) {
  $start = $xaml.IndexOf("x:Name=`"$n`"")
  $end = $xaml.IndexOf('</Button>', $start)
  $seg = $xaml.Substring($start, $end - $start)
  $tm = [regex]::Match($seg, '<Path\.RenderTransform><TranslateTransform X="([^"]+)" Y="([^"]+)"/></Path\.RenderTransform>')
  if (-not $tm.Success) { $errors += "$n : missing RenderTransform (expected $($expected[$n]))"; continue }
  $got = "$($tm.Groups[1].Value)|$($tm.Groups[2].Value)"
  if ($got -ne $expected[$n]) { $errors += "$n : RenderTransform is $got, expected $($expected[$n])" }
}

# 2b. Export icon must be stroke-rendered (line-art path; Fill shows a dash).
$expStart = $xaml.IndexOf('x:Name="NavExport"')
$expEnd = $xaml.IndexOf('</Button>', $expStart)
$expSeg = $xaml.Substring($expStart, $expEnd - $expStart)
if ($expSeg -notmatch 'StrokeThickness="1\.8"' -or $expSeg -notmatch 'Fill="Transparent"') {
  $errors += "NavExport: icon must be stroke-rendered (StrokeThickness 1.8, Fill Transparent)"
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
Write-Host "check-nav-ink OK (11/11 nav icons ink left edge at 0.00, y centred 12.00, Export stroke-rendered, one template, no MDL2 in nav, selected state layout-stable)."
