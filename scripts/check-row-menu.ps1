# Row browser menu gate (v0.49 item 2 — Shoaib, 2026-12-02 08:44 EST:
# the chevron ▾ menu was a plain default popup; it must match the clean
# design, exactly like the rest of the tool).
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. ContextMenu style (implicit, App.xaml): Background {DynamicResource
#     CardBrush}, BorderBrush {DynamicResource BorderBrush}, BorderThickness
#     1, FontFamily {DynamicResource AppFontFamily}, FontSize 13, Padding 6,
#     template Border CornerRadius 12 + ItemsPresenter + the mockup .btn
#     shadow (ShadowDepth 2 / BlurRadius 6 / Direction 270 / Opacity 0.14).
#  2. MenuItem style (implicit, App.xaml): FontFamily AppFontFamily,
#     FontSize 13, MinHeight 36, Padding 12,8; template shows the logo
#     (ContentSource Icon) + name (ContentSource Header); hover Border
#     CornerRadius 6, IsHighlighted -> {DynamicResource OpenBtnHoverBrush};
#     Icon == null collapses the logo host (text-only row).
#  3. Code-behind (MainWindow.xaml.cs): exactly ONE `new ContextMenu()`;
#     Placement = PlacementMode.Bottom; PlacementTarget = btn; IsOpen;
#     each item gets its REAL logo via BrowserLogoService.GetLogo(code);
#     Built-in first, then DetectInstalled(); Mgr delegates to Dash.
#  4. The measured JS test (scripts/test-v049-row-menu.js) exits 0.
#  5. Hover contrast: TextBrush on OpenBtnHoverBrush >= 4.5:1 in all 4
#     themes (computed from the ThemeService palettes).
#
# Negative test: run with -Negative to verify the script FAILS on the old
# patterns (no menu styles, no Placement, no logos — the default popup).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$app = Get-Content -Raw (Join-Path $src 'App.xaml')
$cs = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')
$tsPath = Join-Path $src 'Services/ThemeService.cs'

if ($Negative) {
  # Strip BOTH menu styles (the default popup returns) and the Placement +
  # logo lines (the menu opens unanchored and text-only).
  $app = $app -replace '(?s)<Style TargetType="ContextMenu".*?</Style>', ''
  $app = $app -replace '(?s)<Style TargetType="MenuItem".*?</Style>', ''
  $cs = $cs.Replace('menu.Placement = PlacementMode.Bottom;', '')
  $cs = $cs.Replace('BrowserLogoService.GetLogo(code)', 'null')
}

function Get-ImplicitStyleBlock([string]$text, [string]$targetType) {
  return ([regex]::Match($text, "<Style TargetType=`"$targetType`"[\s\S]*?</Style>")).Value
}

# --- Palette parsing (line-based, CRLF-safe; same as check-dark-mode) ---
$palettes = @{}
$current = $null
foreach ($line in (Get-Content $tsPath)) {
  if ($line -match '^\s*\["(LightBlue|Dark|Green|Amber)"\] = new\(\)') {
    $current = $Matches[1]; $palettes[$current] = @{}
  }
  elseif ($null -ne $current) {
    foreach ($m in [regex]::Matches($line, '\["([^"]+)"\] = "(#[0-9A-Fa-f]{6})"')) {
      $palettes[$current][$m.Groups[1].Value] = $m.Groups[2].Value
    }
    if ($line -match '^\s*\},') { $current = $null }
  }
}
foreach ($t in @('LightBlue', 'Dark', 'Green', 'Amber')) {
  if (-not $palettes.ContainsKey($t)) { $errors += "Palette $t not found in ThemeService.cs" }
}
function Get-Pal([string]$theme, [string]$key) {
  if ($palettes.ContainsKey($theme) -and $palettes[$theme].ContainsKey($key)) { return $palettes[$theme][$key] }
  return $null
}

# --- WCAG contrast (6-digit hex only; same as check-dark-mode) ---
function Get-RelLuminance([string]$hex) {
  $hex = $hex.TrimStart('#')
  $r = [Convert]::ToInt32($hex.Substring(0, 2), 16) / 255
  $g = [Convert]::ToInt32($hex.Substring(2, 2), 16) / 255
  $b = [Convert]::ToInt32($hex.Substring(4, 2), 16) / 255
  $r = $(if ($r -le 0.03928) { $r / 12.92 } else { [Math]::Pow(($r + 0.055) / 1.055, 2.4) })
  $g = $(if ($g -le 0.03928) { $g / 12.92 } else { [Math]::Pow(($g + 0.055) / 1.055, 2.4) })
  $b = $(if ($b -le 0.03928) { $b / 12.92 } else { [Math]::Pow(($b + 0.055) / 1.055, 2.4) })
  return 0.2126 * $r + 0.7152 * $g + 0.0722 * $b
}
function Get-Contrast([string]$a, [string]$b) {
  $l1 = Get-RelLuminance $a; $l2 = Get-RelLuminance $b
  $hi = [Math]::Max($l1, $l2); $lo = [Math]::Min($l1, $l2)
  return ($hi + 0.05) / ($lo + 0.05)
}

# 1. ContextMenu style — clean-design card.
$menu = Get-ImplicitStyleBlock $app 'ContextMenu'
if ($menu -eq '') { $errors += 'Rule 1: ContextMenu style missing (the chevron menu would be the plain default popup)' }
else {
  foreach ($pin in @(
    @('Background" Value="{DynamicResource CardBrush}"', 'Background CardBrush (cream card)'),
    @('BorderBrush" Value="{DynamicResource BorderBrush}"', 'BorderBrush BorderBrush (#EDE4D3 in Amber)'),
    @('BorderThickness" Value="1"', 'BorderThickness 1'),
    @('FontFamily" Value="{DynamicResource AppFontFamily}"', 'FontFamily AppFontFamily (Nunito)'),
    @('FontSize" Value="13"', 'FontSize 13'),
    @('Padding" Value="6"', 'Padding 6'),
    @('CornerRadius="12"', 'template CornerRadius 12 (mockup card radius)'),
    @('<ItemsPresenter', 'ItemsPresenter inside the rounded Border')
  )) {
    if ($menu -notmatch [regex]::Escape($pin[0])) { $errors += "Rule 1: ContextMenu $($pin[1]) missing (v0.49 item 2)" }
  }
  foreach ($sh in @('ShadowDepth="2"', 'BlurRadius="6"', 'Direction="270"', 'Opacity="0.14"')) {
    if ($menu -notmatch [regex]::Escape($sh)) { $errors += "Rule 1: ContextMenu shadow must be the mockup .btn shadow ($sh missing, v0.49 item 2)" }
  }
}

# 2. MenuItem style — 13px items, amber hover, logo + name.
$item = Get-ImplicitStyleBlock $app 'MenuItem'
if ($item -eq '') { $errors += 'Rule 2: MenuItem style missing (browser rows would be default text)' }
else {
  foreach ($pin in @(
    @('FontFamily" Value="{DynamicResource AppFontFamily}"', 'FontFamily AppFontFamily (Nunito)'),
    @('FontSize" Value="13"', 'FontSize 13'),
    @('MinHeight" Value="36"', 'MinHeight 36'),
    @('Padding" Value="12,8"', 'Padding 12,8'),
    @('ContentSource="Icon"', 'logo presenter (ContentSource Icon)'),
    @('ContentSource="Header"', 'name presenter (ContentSource Header)'),
    @('CornerRadius="6"', 'hover Border CornerRadius 6'),
    @('Property="IsHighlighted" Value="True"', 'IsHighlighted trigger'),
    @('Value="{DynamicResource OpenBtnHoverBrush}"', 'hover Background OpenBtnHoverBrush (amber tint)'),
    @('Property="Icon" Value="{x:Null}"', 'null-icon trigger (text-only row)')
  )) {
    if ($item -notmatch [regex]::Escape($pin[0])) { $errors += "Rule 2: MenuItem $($pin[1]) missing (v0.49 item 2)" }
  }
}

# 3. Code-behind — the ONE ContextMenu, placed + logged.
$menuCount = ([regex]::Matches($cs, 'new ContextMenu\(\)')).Count
if ($menuCount -ne 1) { $errors += "Rule 3: expected exactly 1 `new ContextMenu()` in MainWindow.xaml.cs, found $menuCount" }
if ($cs -notmatch 'menu\.Placement = PlacementMode\.Bottom;') { $errors += 'Rule 3: menu Placement must be PlacementMode.Bottom (opens under its chevron, v0.49 item 2)' }
if ($cs -notmatch 'menu\.PlacementTarget = btn;') { $errors += 'Rule 3: menu PlacementTarget must be the chevron button' }
if ($cs -notmatch 'menu\.IsOpen = true;') { $errors += 'Rule 3: menu must be opened with IsOpen = true' }
if ($cs -notmatch 'BrowserLogoService\.GetLogo\(code\)') { $errors += 'Rule 3: each menu row must get its REAL logo via BrowserLogoService.GetLogo(code)' }
if ($cs -notmatch 'item\.Icon = new Image') { $errors += 'Rule 3: menu rows must set item.Icon to the logo Image' }
if ($cs -notmatch '\("BuiltIn", "Built-in Browser"\)') { $errors += 'Rule 3: menu must list Built-in Browser first' }
if ($cs -notmatch 'DetectInstalled\(\)') { $errors += 'Rule 3: menu must list the detected installed browsers' }

# 4. The measured JS test.
if (-not $Negative) {
  $node = 'node'
  $test = Join-Path $PSScriptRoot 'test-v049-row-menu.js'
  & $node $test 2>&1 | ForEach-Object { Write-Host $_ }
  if ($LASTEXITCODE -ne 0) { $errors += "Rule 4: test-v049-row-menu.js failed (exit $LASTEXITCODE)" }
}

# 5. Hover contrast: TextBrush on OpenBtnHoverBrush >= 4.5:1, all themes.
foreach ($t in @('LightBlue', 'Dark', 'Green', 'Amber')) {
  $fg = Get-Pal $t 'TextBrush'; $bg = Get-Pal $t 'OpenBtnHoverBrush'
  if ($null -eq $fg -or $null -eq $bg) { $errors += "Rule 5: $t TextBrush or OpenBtnHoverBrush missing from palette" }
  else {
    $r = Get-Contrast $fg $bg
    if ($r -lt 4.5) { $errors += "Rule 5: $t menu hover text $fg on $bg is $([Math]::Round($r, 2)):1, must be >= 4.5:1" }
  }
}

if ($errors.Count -gt 0) {
  Write-Host 'check-row-menu FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-row-menu OK (ContextMenu card radius 12 + .btn shadow + MenuItem 13px/36px amber hover + REAL browser logos + Placement Bottom + hover contrast >= 4.5:1 all themes).'
exit 0
