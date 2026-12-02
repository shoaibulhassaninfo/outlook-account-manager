# v0.45 — typed text visible in both themes, Open buttons = HTML,
# Mobile Tab label, table column truncation, button gaps = HTML.
# Pins the renderer structure (template z-order + explicit content-host
# bindings + measured font widths), NOT palette values: the v0.44 audit
# measured palette contrast only (14:1, "0 failures") while the live
# screen showed no glyphs at all, and the PasswordBox (already the
# minimal template, no overlay) was invisible too — so colour pins
# cannot catch this bug. The JS test (test-v045-text-visible.js) does
# the measured-width math; this gate pins the same markers in PS.
# Negative test: run with -Negative to verify the script FAILS on the
# pre-v0.45 pattern (watermark over content, joined split pill,
# 34px chevron, narrow columns, 12px gaps, 10/12px field margins).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$app = Get-Content -Raw (Join-Path $src 'App.xaml')
$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$cs = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')

if ($Negative) {
  # Simulate the pre-v0.45 pattern (in-memory only; the tree is untouched).
  $app = $app.Replace('Foreground="{TemplateBinding Foreground}" FontFamily="{TemplateBinding FontFamily}"', 'FontFamily="{TemplateBinding FontFamily}"')
  $app = $app.Replace('x:Name="Watermark"', 'x:Name="WatermarkX"')
  $app = $app.Replace('<Setter Property="Width" Value="28"/>', '<Setter Property="Width" Value="34"/>')
  $mw = $mw.Replace('MinWidth="220"', 'MinWidth="190"')
  $mw = $mw.Replace('MinWidth="140"', 'MinWidth="110"')
  $mw = $mw.Replace('Nav_MobileTabBadge}" FontSize="9"', 'Nav_MobileTabBadge}" FontSize="9.5"')
  $mw = $mw.Replace('<Button Margin="6,0,0,0" Style="{StaticResource TableOpenChevronButton}"', '<Button Style="{StaticResource TableOpenChevronButton}"')
  $mw = $mw.Replace('Margin="0,0,5,0"', 'Margin="0,0,6,0"')
  $mw = $mw.Replace('x:Name="AddEmail" Margin="0,0,0,11"', 'x:Name="AddEmail" Margin="0,0,0,12"')
  $cs = $cs.Replace('LogInputRenderCheck', '')
  # PageTitle back to SidebarBrush (first Foreground setter inside the PageTitle style only).
  $ptStart = $app.IndexOf('x:Key="PageTitle"')
  if ($ptStart -ge 0) {
    $before = $app.Substring(0, $ptStart)
    $after = $app.Substring($ptStart)
    $after = [regex]::Replace($after, [regex]::Escape('<Setter Property="Foreground" Value="{DynamicResource TextBrush}"/>'), '<Setter Property="Foreground" Value="{DynamicResource SidebarBrush}"/>', 1)
    $app = $before + $after
  }
}

# 1. TextBox content host carries its own explicit Foreground (not inherited).
if (-not $app.Contains('Foreground="{TemplateBinding Foreground}" FontFamily="{TemplateBinding FontFamily}"')) {
  $errors += 'TextBox/PasswordBox content host lacks explicit Foreground TemplateBinding (v0.45 item 1)'
}
# 2. Watermark paints UNDER the content host (declared first in the TextBox template).
$tbStart = $app.IndexOf('<Style TargetType="TextBox">')
$tbEnd = $app.IndexOf('</Style>', $tbStart)
$tb = $app.Substring($tbStart, $tbEnd - $tbStart)
$wmIdx = $tb.IndexOf('x:Name="Watermark"')
$hostIdx = $tb.IndexOf('x:Name="PART_ContentHost"')
if (-not ($wmIdx -gt 0 -and $hostIdx -gt 0 -and $wmIdx -lt $hostIdx)) {
  $errors += 'TextBox template: Watermark must be declared BEFORE PART_ContentHost (v0.45 item 1)'
}
# 3. Chevron is a separate 28px button, not a joined 34px pill half.
if (-not $app.Contains('<Setter Property="Width" Value="28"/>')) {
  $errors += 'TableOpenChevronButton must be Width 28 (v0.45 item 2)'
}
$splitStart = $app.IndexOf('x:Key="TableOpenSplitButton"')
$splitEnd = $app.IndexOf('</Style>', $splitStart)
$split = $app.Substring($splitStart, $splitEnd - $splitStart)
if ($split.Contains('CornerRadius="8,0,0,8"') -or $split.Contains('BorderThickness" Value="1,1,0,1"')) {
  $errors += 'TableOpenSplitButton must be a standalone button (full radius 8, full border) — joined pill removed (v0.45 item 2)'
}
# 4. Dashboard chevron is separated from the Open button by a 6px gap.
if (-not $mw.Contains('<Button Margin="6,0,0,0" Style="{StaticResource TableOpenChevronButton}"')) {
  $errors += 'Dashboard chevron button must have Margin 6,0,0,0 (v0.45 item 2)'
}
# 5. Columns never truncate (measured widths: email 194.2px, login 118.0px at 12.5px + WPF x1.04 + 12px inset).
if (-not $mw.Contains('MinWidth="220"')) { $errors += 'Email columns must be MinWidth 220 (v0.45 item 4)' }
if (-not $mw.Contains('MinWidth="140"')) { $errors += 'Last Login columns must be MinWidth 140 (v0.45 item 4)' }
# 6. Mobile Tab badge is small enough that "Mobile" (40.3px) fits its label column.
if (-not $mw.Contains('Nav_MobileTabBadge}" FontSize="9"')) {
  $errors += 'Mobile Tab badge must be FontSize 9 (v0.45 item 3)'
}
# 7. Page title is the mockup ink, not the sidebar colour.
$ptStart = $app.IndexOf('x:Key="PageTitle"')
$ptEnd = $app.IndexOf('</Style>', $ptStart)
$pt = $app.Substring($ptStart, $ptEnd - $ptStart)
if (-not ($pt.Contains('<Setter Property="Foreground" Value="{DynamicResource TextBrush}"/>'))) {
  $errors += 'PageTitle Foreground must be TextBrush (mockup ink) (v0.45 item 5)'
}
# 8. Two-button rows use the mockup .btn-row gap 10px (5+5), not 12px.
if (-not $mw.Contains('Margin="0,0,5,0" Click="SaveAccountBtn_Click"')) {
  $errors += 'Add Save/Clear row must use 5px margins (10px gap) (v0.45 item 5)'
}
# 9. Field margins are the mockup .field 11px.
if (-not $mw.Contains('x:Name="AddEmail" Margin="0,0,0,11"')) {
  $errors += 'AddEmail field margin must be 0,0,0,11 (v0.45 item 5)'
}
# 10. Startup InputRender diagnostic exists (proves the computed values on the next live test).
if (-not $cs.Contains('LogInputRenderCheck')) {
  $errors += 'MainWindow must log the InputRender diagnostic at startup (v0.45 item 1)'
}

# The measured-width JS test runs here (not in -Negative mode: it reads the
# files, and the Negative reversions above are in-memory only).
if (-not $Negative) {
  $tp = Join-Path $Root 'scripts/test-v045-text-visible.js'
  if (-not (Test-Path $tp)) { $errors += 'scripts/test-v045-text-visible.js missing' }
  else {
    & node $tp
    if ($LASTEXITCODE -ne 0) { $errors += 'node scripts/test-v045-text-visible.js FAILED (see output above)' }
  }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-text-visible NEGATIVE TEST FAILED: script passed on the old (pre-v0.45) pattern'; exit 1 }
  Write-Host "check-text-visible negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) { $errors | ForEach-Object { Write-Host "FAIL: $_" }; exit 1 }
Write-Host 'check-text-visible OK (typed text renderer + Open buttons + Mobile label + columns + gaps).'
