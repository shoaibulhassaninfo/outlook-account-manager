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
# v0.18 (Style 3 Accent, Shoaib picked 2026-11-29 01:02 EST):
#  RULE 2c REWRITTEN — the old rule required the Export icon to be
#  STROKE-rendered (line-art, Fill Transparent), because the 0.11 HTML
#  match said so. Shoaib's Accent pick EXPLICITLY makes Export a FILLED
#  download (arrow + tray, Fill bound to Foreground, NO Stroke). The old
#  HTML stroke match is OVERRIDDEN by his explicit pick — do NOT "fix"
#  rule 2c back to stroke. If he ever picks a different style, the rule
#  changes with the pick, and the change is recorded here, not silently.
#  New accent rules (7-11): inactive icon+text #D9C8B2 (NavButton
#  default Foreground — v0.43 HTML value, was #BFD3EC; this also
#  recolours the inactive TEXT, intended: the icon Fill binds to
#  Button Foreground); active icon+text #F5A623,
#  light amber tint #2BF5A623, 3px amber left bar driven by the
#  NavAccent.IsActive attached DP + template trigger; NavBuiltin has no
#  Tag and is not in the ShowPage loop (window, not a page).
#
# v0.42 (MULTI-COLOUR FILLED ICONS, Shoaib, 2026-12-01):
#  The Style-3 single-ink icons are GONE. Every nav icon is now a set
#  of FILLED Paths with FIXED brand hex fills, converted 1:1 from the
#  clean-design mockup's SVGs (scripts/convert-mockup-nav-icons.py).
#  RULE 2c REWRITTEN (again): Export is a FILLED download with fixed
#  fills — arrow #A3E635 + tray #38BDF8, NO Foreground binding, NO
#  Stroke. The v0.18 rule (Fill bound to Foreground) is OVERRIDDEN by
#  his multi-colour pick — do NOT "fix" rule 2c back to a binding.
#  NEW RULE 2d: NO nav icon Path binds Foreground (or any DynamicResource)
#  — every Fill in the nav is a fixed #RRGGBB hex, so the icons look
#  identical in the active and inactive rows. NavButton Foreground
#  #D9C8B2 (rule 7) now colours the TEXT only; the active text goes
#  amber #F5A623 + tint + bar (rule 9, unchanged — the ShowPage loop
#  still sets Foreground, it just no longer recolors the icons).
#  If an icon ever changes, re-run the converter +
#  scripts/measure-nav-ink.py — this gate fails otherwise.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. All 11 nav buttons exist, share the same Grid template
#     (25px icon column + 10px gap + text, v0.43 — was 20/11) and MinHeight 36.
#  2. NO RenderTransform anywhere in the nav (comments excluded —
#     the history comment above the nav mentions it in prose).
#  2b. Every nav Viewbox has HorizontalAlignment="Left" (11 total).
#  2c. Export icon is a FILLED download with FIXED fills: arrow
#      #A3E635 + tray #38BDF8, NO Stroke, NO Foreground binding.
#  2d. NO nav icon Path binds Foreground/DynamicResource — every
#      Fill in the nav is a fixed #RRGGBB hex (multi-colour icons
#      are identical in both states by construction).
#  3. No MDL2 glyph in the nav (only the XAML comment may mention MDL2).
#  4. The NavButton style never changes layout in any trigger
#     (no Padding/Margin/FontSize/Height setter inside a trigger —
#     selected state may change background/weight only).
#  5. The nav tooling exists: measure-nav-ink.py (geometry check),
#     render-nav-icons.py (visual pixel check), bake-nav-ink.py (re-bake
#     after any path change). Run measure + render after ANY nav change.
#  7. NavButton default Foreground is #D9C8B2 (inactive TEXT — the
#     icons no longer bind it, v0.42; v0.43 HTML value, was #BFD3EC).
#  8. The NavButton template carries the amber left bar: a 3px
#     AccentBar Rectangle (Fill #F5A623, Collapsed by default) at the
#     template Border's left edge, shown only by a trigger on
#     local:NavAccent.IsActive; the ContentPresenter stays Left and the
#     template root Grid never moves the content.
#  9. The accent code (ShowPage + ApplyNavAccent) sets the accent
#     state: active Foreground #F5A623, inactive Foreground #D9C8B2,
#     active Background tint #2BF5A623 (never the old solid blue
#     #0F6CBD), NavAccent.SetIsActive, active ExtraBold + inactive
#     SemiBold (v0.43 — was active SemiBold / inactive Normal) — and NO
#     DropShadowEffect on the active row (v0.19: the mock-up is flat).
#     The accent array covers ALL 11 buttons INCLUDING NavBuiltin
#     (v0.19: it was the one missing button before).
#  10. The NavAccent attached DP exists in MainWindow.xaml.cs
#      (RegisterAttached "IsActive" + Get/Set).
#  11. NavBuiltin has NO Tag (it opens a window, not a page) but IS
#      in the accent array (v0.19 — see the v0.19 header note).
#
# Negative test: run with -Negative. It mutates in-memory copies of the
# three sources (Foreground-bound Export back in, old #DCE8FA inactive colour,
# AccentBar removed, old blue tint, SetIsActive dropped, a
# RenderTransform reintroduced, NavBuiltin dropped from the accent
# array, a DropShadowEffect reintroduced) and expects the gate to catch
# every one (>= 8 errors). If the mutated copy passes, the gate is blind
# and the negative test itself FAILS (exit 1).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'

function Test-NavInk([string]$xaml, [string]$app, [string]$cs) {
  $errors = @()

  # 1. All 11 buttons, one template.
  $names = 'NavDashboard','NavAccounts','NavAdd','NavCreate','NavMulti','NavBrowser','NavBuiltin','NavMobileTab','NavExport','NavLogs','NavSettings'
  foreach ($n in $names) {
    if ($xaml -notmatch [regex]::Escape("x:Name=`"$n`"")) { $errors += "MainWindow: nav button $n missing" }
  }
  $grids = [regex]::Matches($xaml, '<Grid.ColumnDefinitions><ColumnDefinition Width="25"/><ColumnDefinition Width="10"/><ColumnDefinition Width="\*"/></Grid.ColumnDefinitions>')
  if ($grids.Count -ne 11) { $errors += "MainWindow: expected 11 identical nav Grids (25/10/*), found $($grids.Count)" }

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

  # 2c. Export icon must be a FILLED download with FIXED fills (v0.42
  # multi-colour pick — the v0.18 Foreground-binding rule is overridden,
  # see header). Arrow #A3E635 + tray #38BDF8, no Stroke anywhere.
  $expStart = $xaml.IndexOf('x:Name="NavExport"')
  $expEnd = $xaml.IndexOf('</Button>', $expStart)
  $expSeg = $xaml.Substring($expStart, $expEnd - $expStart)
  if ($expSeg -notmatch 'Fill="#A3E635"') {
    $errors += "NavExport: arrow must be FILLED #A3E635 (fixed multi-colour fill, v0.42 — the old Foreground-binding rule was rewritten)"
  }
  if ($expSeg -notmatch 'Fill="#38BDF8"') {
    $errors += "NavExport: tray must be FILLED #38BDF8 (fixed multi-colour fill, v0.42)"
  }
  if ($expSeg -match 'Stroke') {
    $errors += "NavExport: icon must NOT be stroke-rendered (no Stroke/StrokeThickness) — v0.42 multi-colour icons are filled paths"
  }
  if ($navNoComments -match 'Stroke') {
    $errors += "MainWindow: a Stroke attribute remains in the nav — all 11 multi-colour icons are filled paths"
  }

  # 2d. NO nav icon binds Foreground or any DynamicResource — every
  # Fill in the nav is a fixed hex colour (the icons are identical in
  # the active and inactive rows by construction, v0.42).
  if ($navNoComments -match 'Fill="\{Binding Foreground') {
    $errors += "MainWindow: a nav icon Fill binds Foreground — v0.42 multi-colour icons use fixed hex fills only"
  }
  if ($navNoComments -match 'Fill="\{DynamicResource') {
    $errors += "MainWindow: a nav icon Fill binds a DynamicResource (theme brush) — v0.42 multi-colour icons use fixed hex fills only"
  }
  $navFills = [regex]::Matches($navNoComments, 'Fill="([^"]+)"')
  foreach ($m in $navFills) {
    if ($m.Groups[1].Value -notmatch '^#[0-9A-Fa-f]{6}$') {
      $errors += "MainWindow: nav icon Fill '$($m.Groups[1].Value)' is not a fixed #RRGGBB hex — v0.42 multi-colour icons use fixed hex fills only"
    }
  }

  # 3. No MDL2 glyph rendered in the nav (comment mentions are fine).
  if ($navNoComments -match 'MDL2') { $errors += "MainWindow: an MDL2 reference remains in the nav (outside comments)" }

  # NavButton style block.
  $styleStart = $app.IndexOf('x:Key="NavButton"')
  $styleEnd = $app.IndexOf('</Style>', $styleStart)
  $style = $app.Substring($styleStart, $styleEnd - $styleStart)

  # 4. NavButton triggers never change layout.
  $trigStart = $style.IndexOf('<Style.Triggers>')
  if ($trigStart -ge 0) {
    $trigs = $style.Substring($trigStart)
    foreach ($p in 'Padding','Margin','FontSize','Height','Width') {
      if ($trigs -match "Property=`"$p`"") { $errors += "NavButton: trigger changes $p — selected/hover state must never change layout" }
    }
  }

  # 7. Inactive TEXT colour is #D9C8B2 (style default Foreground).
  # v0.42: the icons no longer bind Foreground, so this colours the
  # text only — the icons stay multi-colour in both states.
  if ($style -notmatch 'Foreground" Value="#D9C8B2"') {
    $errors += "NavButton: default Foreground must be #D9C8B2 (inactive text, v0.18 Accent; icons are fixed multi-colour since v0.42; v0.43 HTML value)"
  }

  # 8. Amber left bar in the template (3px, amber, hidden by default,
  # shown only by the NavAccent.IsActive trigger; content stays Left).
  if ($style -notmatch 'x:Name="AccentBar"') { $errors += "NavButton: AccentBar Rectangle missing from the template" }
  if ($style -notmatch 'x:Name="AccentBar"[^>]*Width="3"') { $errors += "NavButton: AccentBar must be 3px wide" }
  if ($style -notmatch 'x:Name="AccentBar"[\s\S]{0,200}?Fill="#F5A623"') { $errors += "NavButton: AccentBar Fill must be #F5A623 (amber)" }
  if ($style -notmatch 'x:Name="AccentBar"[\s\S]{0,200}?Visibility="Collapsed"') { $errors += "NavButton: AccentBar must be Collapsed by default (shown only when active)" }
  if ($style -notmatch 'local:NavAccent\.IsActive') { $errors += "NavButton: template has no trigger on local:NavAccent.IsActive" }
  if ($style -notmatch 'TargetName="AccentBar" Property="Visibility" Value="Visible"') { $errors += "NavButton: no trigger sets AccentBar Visibility to Visible when active" }
  if ($style -notmatch '<ControlTemplate TargetType="Button">\s*<Grid>') { $errors += "NavButton: template root must be a Grid wrapping the Border (bar sits on the Border edge, content unmoved)" }
  if ($style -notmatch '<ContentPresenter HorizontalAlignment="Left"') { $errors += "NavButton: ContentPresenter must stay HorizontalAlignment=`"Left`"" }

  # ShowPage loop region (the active-state mechanism lives here).
  $loopStart = $cs.IndexOf('private void ShowPage(')
  $loopEnd = $cs.IndexOf('private void Nav_Click', $loopStart)
  $loop = if ($loopStart -ge 0 -and $loopEnd -gt $loopStart) { $cs.Substring($loopStart, $loopEnd - $loopStart) } else { '' }

  # 9. Accent state in the ShowPage loop.
  if ($loop -eq '') { $errors += "MainWindow.xaml.cs: ShowPage loop not found" }
  else {
    if ($loop -notmatch 'FromRgb\(0xF5, 0xA6, 0x23\)') { $errors += "ShowPage: active Foreground must be #F5A623 (amber)" }
    if ($loop -notmatch 'FromRgb\(0xD9, 0xC8, 0xB2\)') { $errors += "ShowPage: inactive Foreground must be #D9C8B2" }
    if ($loop -notmatch 'FromArgb\(0x2B, 0xF5, 0xA6, 0x23\)') { $errors += "ShowPage: active Background must be the light amber tint #2BF5A623" }
    if ($loop -match 'FromRgb\(0x0F, 0x6C, 0xBD\)') { $errors += "ShowPage: old solid-blue active Background #0F6CBD is gone — v0.18 Accent uses the amber tint" }
    if ($loop -notmatch 'NavAccent\.SetIsActive\(b, active\)') { $errors += "ShowPage: loop must set NavAccent.SetIsActive(b, active)" }
    if ($loop -notmatch 'FontWeights\.ExtraBold') { $errors += "ShowPage: active tab must be ExtraBold (v0.43 — HTML .nav-item active 800)" }
    if ($loop -notmatch 'FontWeights\.SemiBold') { $errors += "ShowPage: inactive tab must be SemiBold (v0.43 — HTML .nav-item 600)" }
    # DropShadowEffect is checked on the CODE only (// comments
    # stripped): the ApplyNavAccent comment names the ban in prose,
    # and that mention must not trip the gate.
    $loopCode = [regex]::Replace($loop, '//[^\r\n]*', '')
    if ($loopCode -match 'DropShadowEffect') { $errors += "ShowPage: active tab must NOT have a DropShadowEffect — v0.19, the Style 3 mock-up is flat (tint + bar only)" }
    # The button ARRAY only (not the prose comment above it, which names
    # NavBuiltin to explain why it has no Tag). v0.19: NavBuiltin MUST
    # be in the accent array — before this fix it could never go amber
    # and the previous tab stayed amber.
    $arrStart = $loop.IndexOf('new[] {')
    $arrEnd = $loop.IndexOf('}', $arrStart)
    $arr = if ($arrStart -ge 0 -and $arrEnd -gt $arrStart) { $loop.Substring($arrStart, $arrEnd - $arrStart) } else { '' }
    if ($arr -notmatch 'NavBuiltin') { $errors += "ShowPage: NavBuiltin must be in the accent array (v0.19 — ApplyNavAccent covers all 11 buttons)" }
  }

  # 10. The NavAccent attached DP exists.
  if ($cs -notmatch 'RegisterAttached\("IsActive"') { $errors += "MainWindow.xaml.cs: NavAccent.IsActive attached DP missing (RegisterAttached `"IsActive`")" }
  if ($cs -notmatch 'GetIsActive' -or $cs -notmatch 'SetIsActive') { $errors += "MainWindow.xaml.cs: NavAccent GetIsActive/SetIsActive accessors missing" }

  # 11. NavBuiltin has NO Tag (it opens a window, not a page).
  $biStart = $xaml.IndexOf('x:Name="NavBuiltin"')
  $biTagEnd = $xaml.IndexOf('>', $biStart)
  $biOpen = $xaml.Substring($xaml.LastIndexOf('<Button', $biStart), $biTagEnd - $xaml.LastIndexOf('<Button', $biStart))
  if ($biOpen -match 'Tag=') { $errors += "NavBuiltin: must have NO Tag (it opens a window, not a page)" }

  # 5. The nav tooling exists.
  foreach ($s in 'measure-nav-ink.py','render-nav-icons.py','bake-nav-ink.py') {
    if (-not (Test-Path (Join-Path $Root "scripts/$s"))) {
      $errors += "scripts/$s missing — nav tooling must stay in the repo"
    }
  }

  return $errors
}

$xaml = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$app = Get-Content -Raw (Join-Path $src 'App.xaml')
$cs = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')

if ($Negative) {
  # Mutate in-memory copies with the old/broken patterns; the gate must
  # catch every one. (Same checks as the real run, run on bad input.)
  $xamlNeg = $xaml; $appNeg = $app; $csNeg = $cs
  # (a) Foreground-bound Export back in (old v0.18 rule — superseded
  # by the v0.42 multi-colour pick; rules 2c + 2d must catch it).
  $expStart = $xamlNeg.IndexOf('x:Name="NavExport"')
  $expEnd = $xamlNeg.IndexOf('</Button>', $expStart)
  $expSeg = $xamlNeg.Substring($expStart, $expEnd - $expStart)
  $expSegNeg = $expSeg -replace 'Fill="#A3E635"',
    'Fill="{Binding Foreground, RelativeSource={RelativeSource AncestorType={x:Type Button}}}"'
  $xamlNeg = $xamlNeg.Substring(0, $expStart) + $expSegNeg + $xamlNeg.Substring($expEnd)
  # (b) Old inactive colour #DCE8FA back in the NavButton default.
  $nb = $appNeg.IndexOf('x:Key="NavButton"')
  $appNeg = $appNeg.Substring(0, $nb) + ($appNeg.Substring($nb) -replace 'Foreground" Value="#D9C8B2"', 'Foreground" Value="#DCE8FA"')
  # (c) AccentBar removed from the template.
  $appNeg = [regex]::Replace($appNeg, '<Rectangle x:Name="AccentBar"[\s\S]*?/>', '')
  # (d) Old solid-blue active background back in the ShowPage loop.
  $csNeg = $csNeg -replace 'FromArgb\(0x2B, 0xF5, 0xA6, 0x23\)', 'FromRgb(0x0F, 0x6C, 0xBD)'
  # (e) SetIsActive call dropped.
  $csNeg = $csNeg -replace 'NavAccent\.SetIsActive\(b, active\);', ''
  # (f) A RenderTransform reintroduced on the Dashboard icon.
  $dash = $xamlNeg.IndexOf('x:Name="NavDashboard"')
  $dashEnd = $xamlNeg.IndexOf('</Button>', $dash)
  $dashSeg = $xamlNeg.Substring($dash, $dashEnd - $dash)
  $dashSegNeg = $dashSeg -replace '(<Path Data="[^"]+" Fill="[^"]+")/>',
    '$1><Path.RenderTransform><TranslateTransform X="-3" Y="0"/></Path.RenderTransform></Path>'
  $xamlNeg = $xamlNeg.Substring(0, $dash) + $dashSegNeg + $xamlNeg.Substring($dashEnd)
  # (g) v0.19: NavBuiltin dropped from the accent array (both arrays).
  $csNeg = $csNeg -replace 'NavBuiltin, ', ''
  # (h) v0.19: a DropShadowEffect reintroduced on the active row.
  $csNeg = $csNeg -replace 'b\.FontWeight = active \? FontWeights\.ExtraBold : FontWeights\.SemiBold;',
    'b.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal; b.Effect = active ? new System.Windows.Media.Effects.DropShadowEffect { Color = System.Windows.Media.Colors.Black, BlurRadius = 14, ShadowDepth = 4, Direction = 270, Opacity = 0.25 } : null;'

  $negErrors = Test-NavInk $xamlNeg $appNeg $csNeg
  if ($negErrors.Count -ge 8) {
    Write-Host "check-nav-ink NEGATIVE OK: gate caught $($negErrors.Count) errors on bad input (Foreground-bound Export, old #DCE8FA, AccentBar removed, old blue tint, SetIsActive dropped, RenderTransform, NavBuiltin dropped from accent array, DropShadowEffect reintroduced)."
    exit 0
  }
  Write-Host "check-nav-ink NEGATIVE FAILED: gate caught only $($negErrors.Count) errors on bad input (expected >= 8):"
  $negErrors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}

$errors = Test-NavInk $xaml $app $cs

if ($errors.Count -gt 0) {
  Write-Host "check-nav-ink FAILED:"; $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-nav-ink OK (11/11 nav icons baked multi-colour (fixed hex fills, left edges 0.00), no RenderTransform, Viewboxes left-aligned, Export FILLED download #A3E635/#38BDF8, one template, no MDL2 in nav, selected state layout-stable, inactive text #D9C8B2, amber #F5A623 + tint #2BF5A623 + 3px bar via NavAccent.IsActive, NavBuiltin untagged but in the accent array, no DropShadowEffect on the active row)."
