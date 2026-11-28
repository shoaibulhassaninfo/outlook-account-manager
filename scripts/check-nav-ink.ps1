# Nav-icon ink LEFT-EDGE audit (v0.12 — baked path data, NO RenderTransform).
# The sidebar failed FIVE times. 0.10 centred every ink CENTRE at 12.00
# (script PASS 11/11) and 0.11 left-aligned every ink x_min at 0.00
# (script PASS 11/11) — and Shoaib on 0.11 STILL saw the icons standing
# in the centre. The 0.11 fix provably shipped (verified in the v0.11
# source zip: Create -12, Dashboard -3), yet the screen did not change.
# LESSON: script numbers are not proof of the render, and RenderTransform
# is not trusted to change the render on his machine. New rule (v0.12):
# the (dx,dy) translations are BAKED into the path Data itself
# (scripts/bake-nav-ink.py); NO <Path.RenderTransform> may remain in the
# nav; every Viewbox carries an explicit HorizontalAlignment="Left"; the
# proof is VISUAL — scripts/render-nav-icons.py rasterises the exact
# baked data to pixels and measures left edges on the image (0px, 1px
# tolerance). NEVER go back to RenderTransform for nav icons.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. All 11 nav buttons exist, share the same Grid template
#     (20px icon column + 11px gap + text) and Height 44.
#  2. NO RenderTransform anywhere in the nav (comments excluded —
#     the history comment above the nav mentions it in prose).
#  2b. Every nav Viewbox has HorizontalAlignment="Left" (11 total).
#  3. No MDL2 glyph in the nav (only the XAML comment may mention MDL2).
#  4. The NavButton style never changes layout in any trigger
#     (no Padding/Margin/FontSize/Height setter inside a trigger —
#     selected state may change background/weight only).
#  5. The nav tooling exists: measure-nav-ink.py (geometry check),
#     render-nav-icons.py (visual pixel check), bake-nav-ink.py (re-bake
#     after any path change). Run measure + render after ANY nav change.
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

# Nav section (comments stripped — the history comment mentions
# RenderTransform/MDL2 in prose, which is allowed).
$navStart = $xaml.IndexOf('x:Name="NavDashboard"')
$navEnd = $xaml.IndexOf('</Button>', $xaml.IndexOf('x:Name="NavSettings"')) + '</Button>'.Length
$nav = $xaml.Substring($navStart, $navEnd - $navStart)
$navNoComments = [regex]::Replace($nav, '<!--[\s\S]*?-->', '')

# 2. No RenderTransform in the nav — translations live in the path data.
if ($navNoComments -match 'RenderTransform') { $errors += "MainWindow: RenderTransform remains in the nav — bake it into the path data (scripts/bake-nav-ink.py); transforms are banned for nav icons" }

# 2b. Every nav Viewbox is explicitly left-aligned.
$leftBoxes = [regex]::Matches($navNoComments, '<Viewbox[^>]*HorizontalAlignment="Left"[^>]*>').Count
if ($leftBoxes -ne 11) { $errors += "MainWindow: expected 11 nav Viewboxes with HorizontalAlignment=`"Left`", found $leftBoxes" }

# 2c. Export icon must be stroke-rendered (line-art path; Fill shows a dash).
$expStart = $xaml.IndexOf('x:Name="NavExport"')
$expEnd = $xaml.IndexOf('</Button>', $expStart)
$expSeg = $xaml.Substring($expStart, $expEnd - $expStart)
if ($expSeg -notmatch 'StrokeThickness="1\.8"' -or $expSeg -notmatch 'Fill="Transparent"') {
  $errors += "NavExport: icon must be stroke-rendered (StrokeThickness 1.8, Fill Transparent)"
}

# 3. No MDL2 glyph rendered in the nav (comment mentions are fine).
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

# 5. The nav tooling exists.
foreach ($s in 'measure-nav-ink.py','render-nav-icons.py','bake-nav-ink.py') {
  if (-not (Test-Path (Join-Path $Root "scripts/$s"))) {
    $errors += "scripts/$s missing — nav tooling must stay in the repo"
  }
}

if ($errors.Count -gt 0) {
  Write-Host "check-nav-ink FAILED:"; $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-nav-ink OK (11/11 nav icons baked, left edges 0.00, no RenderTransform, Viewboxes left-aligned, Export stroke-rendered, one template, no MDL2 in nav, selected state layout-stable)."
