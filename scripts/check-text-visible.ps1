# v0.46 — typed text visible in both themes, Open buttons raised (not sunken),
# Last Login column (with AM/PM), Mobile Tab label, button gaps = HTML.
# Pins the renderer structure (KeyBox-shape templates: Grid root, Border is a
# painting sibling, host is a direct child — NOT palette values: the v0.44
# audit measured palette contrast only (14:1, "0 failures") while the live
# screen showed no glyphs at all, and v0.45's template rebuild still failed
# live on confirmed 0.45 because it kept the Border as the host's ancestor.
# The JS test (test-v046-text-visible.js) does the measured-width math; this
# gate pins the same markers in PS.
# Negative test: run with -Negative to verify the script FAILS on the
# pre-v0.46 pattern (Border-parent template, flat sunken Open buttons,
# MinWidth 140 Last Login, no geometry log).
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
  # Simulate the pre-v0.46 pattern (in-memory only; the tree is untouched).
  # (a) Old Border-parent TextBox template: host without Margin=Padding.
  $app = $app.Replace('x:Name="PART_ContentHost" Margin="{TemplateBinding Padding}"', 'x:Name="PART_ContentHost"')
  # (b) Flat sunken Open buttons: strip the shadow.
  $app = $app.Replace('<DropShadowEffect ShadowDepth="2" BlurRadius="6" Direction="270" Color="{DynamicResource BtnShadow}" Opacity="0.14"/>', '')
  # (c) Narrow Last Login columns again.
  $mw = $mw.Replace('MinWidth="165"', 'MinWidth="140"')
  # (d) No geometry proof.
  $cs = $cs.Replace('LogFieldGeometry', '')
  # (e) Watermark after the host (v0.45 z-order pin, kept).
  $app = $app.Replace('x:Name="Watermark"', 'x:Name="WatermarkX"')
  # (f) Chevron joined again (34px, v0.45 pin, kept).
  $app = $app.Replace('<Setter Property="Width" Value="28"/>', '<Setter Property="Width" Value="34"/>')
  # (g) PageTitle back to SidebarBrush (first Foreground setter inside the PageTitle style only).
  $ptStart = $app.IndexOf('x:Key="PageTitle"')
  if ($ptStart -ge 0) {
    $before = $app.Substring(0, $ptStart)
    $after = $app.Substring($ptStart)
    $after = [regex]::Replace($after, [regex]::Escape('<Setter Property="Foreground" Value="{DynamicResource TextBrush}"/>'), '<Setter Property="Foreground" Value="{DynamicResource SidebarBrush}"/>', 1)
    $app = $before + $after
  }
}

# 1. TextBox content host is a direct Grid child with Margin=Padding (KeyBox shape).
$tbStart = $app.IndexOf('<Style TargetType="TextBox">')
$tbEnd = $app.IndexOf('</Style>', $tbStart)
$tb = $app.Substring($tbStart, $tbEnd - $tbStart)
if (-not $tb.Contains('x:Name="PART_ContentHost" Margin="{TemplateBinding Padding}"')) {
  $errors += 'TextBox host must carry Margin="{TemplateBinding Padding}" (KeyBox shape, v0.46 item 1)'
}
# 2. No Border-parent pattern left in the TextBox template (the v0.45 broken shape).
if ($tb.Contains('CornerRadius="9" Padding="{TemplateBinding Padding}"')) {
  $errors += 'TextBox template must not wrap the host in a padded Border (v0.45 broken shape, v0.46 item 1)'
}
# 3. Watermark paints UNDER the content host (declared first in the TextBox template).
$wmIdx = $tb.IndexOf('x:Name="Watermark"')
$hostIdx = $tb.IndexOf('x:Name="PART_ContentHost"')
if (-not ($wmIdx -gt 0 -and $hostIdx -gt 0 -and $wmIdx -lt $hostIdx)) {
  $errors += 'TextBox template: Watermark must be declared BEFORE PART_ContentHost (v0.46 item 1)'
}
# 4. PasswordBox template: same KeyBox shape (host Margin=Padding, no padded Border).
$pwStart = $app.IndexOf('<Style TargetType="PasswordBox">')
$pwEnd = $app.IndexOf('</Style>', $pwStart)
$pw = $app.Substring($pwStart, $pwEnd - $pwStart)
if (-not $pw.Contains('x:Name="PART_ContentHost" Margin="{TemplateBinding Padding}"')) {
  $errors += 'PasswordBox host must carry Margin="{TemplateBinding Padding}" (KeyBox shape, v0.46 item 1)'
}
if ($pw.Contains('CornerRadius="9" Padding="{TemplateBinding Padding}"')) {
  $errors += 'PasswordBox template must not wrap the host in a padded Border (v0.46 item 1)'
}
# 5. Open buttons are raised: the mockup .btn shadow on the background Border.
$shadowCount = ([regex]::Matches($app, 'ShadowDepth="2" BlurRadius="6" Direction="270"')).Count
if ($shadowCount -lt 3) {
  $errors += "Open button templates must carry the raised shadow (found $shadowCount, need 3 — one per Open style, v0.46 item 2)"
}
# 6. Chevron is a separate 28px button, not a joined 34px pill half.
if (-not $app.Contains('<Setter Property="Width" Value="28"/>')) {
  $errors += 'TableOpenChevronButton must be Width 28 (v0.45 item 2)'
}
$splitStart = $app.IndexOf('x:Key="TableOpenSplitButton"')
$splitEnd = $app.IndexOf('</Style>', $splitStart)
$split = $app.Substring($splitStart, $splitEnd - $splitStart)
if ($split.Contains('CornerRadius="8,0,0,8"') -or $split.Contains('BorderThickness" Value="1,1,0,1"')) {
  $errors += 'TableOpenSplitButton must be a standalone button (full radius 8, full border) — joined pill removed (v0.45 item 2)'
}
# 7. Dashboard chevron is separated from the Open button by a 6px gap.
if (-not $mw.Contains('<Button Margin="6,0,0,0" Style="{StaticResource TableOpenChevronButton}"')) {
  $errors += 'Dashboard chevron button must have Margin 6,0,0,0 (v0.45 item 2)'
}
# 8. Columns never truncate (measured WITH AM/PM: longest "12/12/2026 12:23:13 PM"
#    142.8px at 12.5px + WPF x1.04 + 12px inset + 3 slack = 163.5 -> MinWidth 165).
if (-not $mw.Contains('MinWidth="220"')) { $errors += 'Email columns must be MinWidth 220 (v0.45 item 4)' }
if (-not $mw.Contains('MinWidth="165"')) { $errors += 'Last Login columns must be MinWidth 165 (v0.46 item 3 — v0.45 measured without AM/PM)' }
if ($mw.Contains('MinWidth="140"')) { $errors += 'No Last Login column may keep MinWidth 140 (v0.46 item 3)' }
# 9. Mobile Tab badge is small enough that "Mobile" (40.3px) fits its label column.
if (-not $mw.Contains('Nav_MobileTabBadge}" FontSize="9"')) {
  $errors += 'Mobile Tab badge must be FontSize 9 (v0.45 item 3)'
}
# 10. Page title is the mockup ink, not the sidebar colour.
$ptStart = $app.IndexOf('x:Key="PageTitle"')
$ptEnd = $app.IndexOf('</Style>', $ptStart)
$pt = $app.Substring($ptStart, $ptEnd - $ptStart)
if (-not ($pt.Contains('<Setter Property="Foreground" Value="{DynamicResource TextBrush}"/>'))) {
  $errors += 'PageTitle Foreground must be TextBrush (mockup ink) (v0.45 item 5)'
}
# 11. Two-button rows use the mockup .btn-row gap 10px (5+5), not 12px.
if (-not $mw.Contains('Margin="0,0,5,0" Click="SaveAccountBtn_Click"')) {
  $errors += 'Add Save/Clear row must use 5px margins (10px gap) (v0.45 item 5)'
}
# 12. Field margins are the mockup .field 11px.
if (-not $mw.Contains('x:Name="AddEmail" Margin="0,0,0,11"')) {
  $errors += 'AddEmail field margin must be 0,0,0,11 (v0.45 item 5)'
}
# 13. InputRender geometry proof exists (startup log + page-show probe).
if (-not $cs.Contains('LogInputRenderCheck')) {
  $errors += 'MainWindow must log the InputRender diagnostic at startup (v0.45 item 1)'
}
if (-not $cs.Contains('LogFieldGeometry')) {
  $errors += 'MainWindow must log the InputRender geometry probe (host ActualHeight, v0.46 item 1)'
}
if (-not $cs.Contains('fontSize={CrUsername.FontSize}')) {
  $errors += 'Startup InputRender log must include CrUsername fontSize (v0.46 item 1)'
}

# The measured-width JS test runs here (not in -Negative mode: it reads the
# files, and the Negative reversions above are in-memory only).
if (-not $Negative) {
  $tp = Join-Path $Root 'scripts/test-v046-text-visible.js'
  if (-not (Test-Path $tp)) { $errors += 'scripts/test-v046-text-visible.js missing' }
  else {
    & node $tp
    if ($LASTEXITCODE -ne 0) { $errors += 'node scripts/test-v046-text-visible.js FAILED (see output above)' }
  }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-text-visible NEGATIVE TEST FAILED: script passed on the old (pre-v0.46) pattern'; exit 1 }
  Write-Host "check-text-visible negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) { $errors | ForEach-Object { Write-Host "FAIL: $_" }; exit 1 }
Write-Host 'check-text-visible OK (KeyBox-shape renderer + raised Open buttons + Last Login 165 + geometry proof).'
