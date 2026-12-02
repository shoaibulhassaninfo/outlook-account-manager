# v0.48 — typed text visible in both themes (bare-host template, v0.47
# win — PROTECTED), Open buttons fully visible (RowHeight 52 slot,
# Action 128 both grids), field borders via parent FieldBorderStyle
# (see check-field-border.ps1), chevron fully inside the table, Last
# Login kept at 165, Mobile Tab label, button gaps = HTML.
# Pins the renderer structure (bare-host KeyBox templates: the
# ScrollViewer IS the template root — NO Grid, NO Border, NO Watermark,
# NO Margin=Padding, NO explicit font bindings on the host). v0.46's
# "KeyBox shape" (Grid root + Border painting sibling + host direct
# child + Margin=Padding) FAILED live on confirmed 0.46, and the hostH
# number (hostH=20 GOOD) exonerated the layout — so the template is now
# the EXACT KeyBox shape, and the gate pins that exact shape. The JS
# test (test-v047-text-visible.js) does the measured-width math; this
# gate pins the same markers in PS.
# Negative test: run with -Negative to verify the script FAILS on the
# pre-v0.47 pattern (Grid/Border/Watermark template, pale flat Open
# buttons, 815-wide Dashboard columns, MinWidth 140 Last Login, no
# geometry log).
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
  # Simulate the pre-v0.47 pattern (in-memory only; the tree is untouched).
  # (a) v0.46 Grid template shape back: host gets Margin=Padding instead of Stretch.
  $app = $app.Replace('VerticalAlignment="Stretch"', 'Margin="{TemplateBinding Padding}"')
  # (b) Orange gradient back (the v0.48 pattern his 08:43 EST order reverted).
  # Inject the v0.48 orange gradient into the Open styles (the old
  # pattern his 08:43 EST order reverted) — targeted at the style
  # blocks, not the whole file (PrimaryButton legitimately uses it).
  foreach ($key in 'TableOpenButton', 'TableOpenChevronButton') {
    $oStart = $app.IndexOf("x:Key=`"$key`"")
    $oEnd = $app.IndexOf('</Style>', $oStart)
    $oBlock = $app.Substring($oStart, $oEnd - $oStart)
    $oBlock = $oBlock.Replace('Background" Value="{DynamicResource OpenBtnBgBrush}"', 'Background" Value="{StaticResource PrimaryGradientBrush}"')
    $oBlock = $oBlock.Replace('BorderBrush" Value="{DynamicResource OpenBtnBorderBrush}"', 'BorderBrush" Value="#B34F0C"')
    $oBlock = $oBlock.Replace('Foreground" Value="{DynamicResource OpenBtnFgBrush}"', 'Foreground" Value="#FFFFFF"')
    $oBlock = $oBlock.Replace('Background" Value="{DynamicResource OpenBtnHoverBrush}"', 'Background" Value="{StaticResource PrimaryHoverGradientBrush}"')
    $app = $app.Substring(0, $oStart) + $oBlock + $app.Substring($oEnd)
  }
  # (c) Dashboard columns back to the v0.47 widths (min total 762 — the
  # v0.47 math was wrong anyway: it never measured the row-height slot).
  $mw = $mw.Replace('Binding="{Binding Id}" Width="32"', 'Binding="{Binding Id}" Width="36"')
  $mw = $mw.Replace('MinWidth="115"', 'MinWidth="118"')
  $mw = $mw.Replace('MinWidth="207"', 'MinWidth="215"')
  $mw = $mw.Replace('Header="{DynamicResource Col_Status}" Width="118"', 'Header="{DynamicResource Col_Status}" Width="108"')
  $mw = $mw.Replace('Header="{DynamicResource Dash_ColAction}" Width="128"', 'Header="{DynamicResource Dash_ColAction}" Width="120"')
  # (d) No geometry proof.
  $cs = $cs.Replace('LogFieldGeometry', '')
  # (e) Chevron joined again (34px, v0.45 pin, kept).
  $app = $app.Replace('<Setter Property="Width" Value="28"/>', '<Setter Property="Width" Value="34"/>')
  # (f) Last Login narrow again.
  $mw = $mw.Replace('MinWidth="165"', 'MinWidth="140"')
  # (g) Chevron glyph back to the theme brush (washed out on white in Dark).
  $mw = $mw.Replace('Fill="#D97A16"', 'Fill="{DynamicResource OpenBtnFgBrush}"')
  # (h) PageTitle back to SidebarBrush (first Foreground setter inside the PageTitle style only).
  $ptStart = $app.IndexOf('x:Key="PageTitle"')
  if ($ptStart -ge 0) {
    $before = $app.Substring(0, $ptStart)
    $after = $app.Substring($ptStart)
    $after = [regex]::Replace($after, [regex]::Escape('<Setter Property="Foreground" Value="{DynamicResource TextBrush}"/>'), '<Setter Property="Foreground" Value="{DynamicResource SidebarBrush}"/>', 1)
    $app = $before + $after
  }
}

# 1. TextBox template IS the bare host (no Grid, no Border, no Watermark in the template).
$tbStart = $app.IndexOf('<Style TargetType="TextBox">')
$tbEnd = $app.IndexOf('</Style>', $tbStart)
$tb = $app.Substring($tbStart, $tbEnd - $tbStart)
if ($tb -notmatch '(?s)<ControlTemplate TargetType="TextBox">\s*<!--.*?-->\s*<ScrollViewer x:Name="PART_ContentHost"') {
  $errors += 'TextBox template must open with the bare <ScrollViewer x:Name="PART_ContentHost" (exact KeyBox shape, v0.47 item 1)'
}
if ($tb.Contains('<Grid>')) {
  $errors += 'TextBox template must not contain a Grid (v0.46 shape failed live, v0.47 item 1)'
}
if ($tb.Contains('x:Name="Watermark"')) {
  $errors += 'TextBox template must not contain a Watermark element (dropped in the v0.47 experiment, item 1)'
}
# 2. No Margin=Padding on the host (the KeyBox has none) and no explicit font bindings.
if ($tb.Contains('x:Name="PART_ContentHost" Margin="{TemplateBinding Padding}"')) {
  $errors += 'TextBox host must not carry Margin="{TemplateBinding Padding}" (v0.46 shape, v0.47 item 1)'
}
if ($tb.Contains('Foreground="{TemplateBinding Foreground}"')) {
  $errors += 'TextBox host must not carry explicit Foreground/FontFamily/FontSize bindings (inherits like the KeyBox, v0.47 item 1)'
}
# 3. Host stretches (KeyBox centres because its parent draws the box; here the host IS the box).
if (-not $tb.Contains('VerticalAlignment="Stretch"')) {
  $errors += 'TextBox host must be VerticalAlignment="Stretch" (v0.47 item 1)'
}
# 4. Host paints the themed field edge via TemplateBindings (bg/border/thickness).
if (-not $tb.Contains('Background="{TemplateBinding Background}"')) {
  $errors += 'TextBox host must bind Background (the framework ScrollViewer template paints the field edge, v0.47 item 1)'
}
if (-not $tb.Contains('BorderBrush="{TemplateBinding BorderBrush}"')) {
  $errors += 'TextBox host must bind BorderBrush (v0.47 item 1)'
}
# 5. PasswordBox template: same bare-host shape.
$pwStart = $app.IndexOf('<Style TargetType="PasswordBox">')
$pwEnd = $app.IndexOf('</Style>', $pwStart)
$pw = $app.Substring($pwStart, $pwEnd - $pwStart)
if ($pw -notmatch '(?s)<ControlTemplate TargetType="PasswordBox">\s*<!--.*?-->\s*<ScrollViewer x:Name="PART_ContentHost"') {
  $errors += 'PasswordBox template must open with the bare <ScrollViewer x:Name="PART_ContentHost" (v0.47 item 1)'
}
if ($pw.Contains('<Grid>') -or $pw.Contains('Margin="{TemplateBinding Padding}"')) {
  $errors += 'PasswordBox template must not contain a Grid or host Margin=Padding (v0.47 item 1)'
}
# 6. No line-height setter anywhere on the global TextBox/PasswordBox styles (dead 05:33 EST).
if ($tb -match 'LineHeight="' -or $pw -match 'LineHeight="') {
  $errors += 'No LineHeight setter may exist on the TextBox/PasswordBox styles (ruled out 05:33 EST, v0.47 item 1)'
}
# 7. The KeyBox still uses its own bare-host template (the working reference control).
$act = Get-Content -Raw (Join-Path $src 'Views/ActivationWindow.xaml')
if (-not $act.Contains('<ScrollViewer x:Name="PART_ContentHost" VerticalAlignment="Center"/>')) {
  $errors += 'ActivationWindow KeyBox must keep its bare-host template (the v0.47 experiment control, item 1)'
}
# 8. Open buttons are the mockup flat pills (v0.49 item 1 — his 08:43 EST
# order, FINAL: the v0.47 orange gradient is GONE).
$openStart = $app.IndexOf('x:Key="TableOpenButton"')
$openEnd = $app.IndexOf('</Style>', $openStart)
$open = $app.Substring($openStart, $openEnd - $openStart)
if (-not $open.Contains('Background" Value="{DynamicResource OpenBtnBgBrush}"')) {
  $errors += 'TableOpenButton Background must be OpenBtnBgBrush (flat pill, v0.49 item 1)'
}
if (-not $open.Contains('Foreground" Value="{DynamicResource OpenBtnFgBrush}"')) {
  $errors += 'TableOpenButton Foreground must be OpenBtnFgBrush (flat pill text, v0.49 item 1)'
}
if (-not $open.Contains('BorderBrush" Value="{DynamicResource OpenBtnBorderBrush}"')) {
  $errors += 'TableOpenButton BorderBrush must be OpenBtnBorderBrush (flat pill, v0.49 item 1)'
}
if (-not $open.Contains('Background" Value="{DynamicResource OpenBtnHoverBrush}"')) {
  $errors += 'TableOpenButton hover must be OpenBtnHoverBrush (flat pill, v0.49 item 1)'
}
if ($open.Contains('PrimaryGradientBrush') -or $open.Contains('PrimaryHoverGradientBrush')) {
  $errors += 'TableOpenButton must not use the v0.48 orange gradient (reverted per his 08:43 EST order)'
}
# 9. Open buttons are FLAT: NO shadow in the three Open templates
# (the mockup .open-btn has no shadow; the v0.46 shadow is gone, v0.49 item 1).
foreach ($key in 'TableOpenButton', 'TableOpenSplitButton', 'TableOpenChevronButton') {
  $st = ([regex]::Match($app, "<Style x:Key=`"$key`"[\s\S]*?</Style>")).Value
  if ($st -eq '') { $errors += "Open style $key missing (v0.49 item 1)" }
  elseif ($st -match 'DropShadowEffect') { $errors += "$key template must have NO DropShadowEffect (flat mockup pill, v0.49 item 1)" }
}
# 10. Chevron is the SAME flat pill as Open (cream bg, #F3D9AE border, #D97A16 glyph), separate 28px, 6px gap.
$chevStart = $app.IndexOf('x:Key="TableOpenChevronButton"')
$chevEnd = $app.IndexOf('</Style>', $chevStart)
$chev = $app.Substring($chevStart, $chevEnd - $chevStart)
if (-not $chev.Contains('<Setter Property="Background" Value="{DynamicResource OpenBtnBgBrush}"/>')) {
  $errors += 'TableOpenChevronButton Background must be OpenBtnBgBrush (same flat pill as Open, v0.49 item 1)'
}
if (-not $chev.Contains('<Setter Property="BorderBrush" Value="{DynamicResource OpenBtnBorderBrush}"/>')) {
  $errors += 'TableOpenChevronButton BorderBrush must be OpenBtnBorderBrush (v0.49 item 1)'
}
if (-not $chev.Contains('Background" Value="{DynamicResource OpenBtnHoverBrush}"')) {
  $errors += 'TableOpenChevronButton hover must be OpenBtnHoverBrush (v0.49 item 1)'
}
if (-not $app.Contains('<Setter Property="Width" Value="28"/>')) {
  $errors += 'TableOpenChevronButton must be Width 28 (v0.45 item 2)'
}
if (-not $mw.Contains('<Button Margin="6,0,0,0" Style="{StaticResource TableOpenChevronButton}"')) {
  $errors += 'Dashboard chevron button must have Margin 6,0,0,0 (v0.45 item 2)'
}
if (-not $mw.Contains('Fill="#D97A16"')) {
  $errors += 'Dashboard chevron glyph Fill must be #D97A16 (dark enough on white in both themes, v0.47 item 2)'
}
# 11. Dashboard columns fit (min total 765 <= 767 available at his 1365 window).
if (-not $mw.Contains('Binding="{Binding Id}" Width="32"')) { $errors += 'Dashboard # column must be Width 32 (v0.48 item 2 — Action column was clipped)' }
if (-not $mw.Contains('MinWidth="115"')) { $errors += 'Dashboard Client column must be MinWidth 115 (v0.48 item 2)' }
if (-not $mw.Contains('MinWidth="207"')) { $errors += 'Dashboard Email column must be MinWidth 207 (v0.48 item 2)' }
if (-not $mw.Contains('Header="{DynamicResource Col_Status}" Width="118"')) { $errors += 'Dashboard Status column must be Width 118 (v0.48 item 2 — v0.47 108 clipped the "Login Required" pill)' }
if (-not $mw.Contains('Header="{DynamicResource Dash_ColAction}" Width="128"')) { $errors += 'Dashboard Action column must be Width 128 (v0.48 item 2 — Urdu split needs ~127.8)' }
$actionCount = ([regex]::Matches($mw, [regex]::Escape('Header="{DynamicResource Dash_ColAction}" Width="128"'))).Count
if ($actionCount -ne 2) { $errors += "Dashboard AND Manager Action columns must both be Width 128 — got $actionCount (v0.48 item 2)" }
if (-not $mw.Contains('MinWidth="165"')) { $errors += 'Last Login columns must be MinWidth 165 (v0.46 item 3 — do not regress)' }
if ($mw.Contains('MinWidth="140"')) { $errors += 'No Last Login column may keep MinWidth 140 (v0.46 item 3)' }
if (-not $mw.Contains('MinWidth="220"')) { $errors += 'Manager Email column must stay MinWidth 220 (v0.47 item 2 — only Dashboard changed)' }
# 12. Mobile Tab badge is small enough that "Mobile" (40.3px) fits its label column.
if (-not $mw.Contains('Nav_MobileTabBadge}" FontSize="9"')) {
  $errors += 'Mobile Tab badge must be FontSize 9 (v0.45 item 3)'
}
# 13. Page title is the mockup ink, not the sidebar colour.
$ptStart = $app.IndexOf('x:Key="PageTitle"')
$ptEnd = $app.IndexOf('</Style>', $ptStart)
$pt = $app.Substring($ptStart, $ptEnd - $ptStart)
if (-not ($pt.Contains('<Setter Property="Foreground" Value="{DynamicResource TextBrush}"/>'))) {
  $errors += 'PageTitle Foreground must be TextBrush (mockup ink) (v0.45 item 5)'
}
# 14. Two-button rows use the mockup .btn-row gap 10px (5+5), not 12px.
if (-not $mw.Contains('Margin="0,0,5,0" Click="SaveAccountBtn_Click"')) {
  $errors += 'Add Save/Clear row must use 5px margins (10px gap) (v0.45 item 5)'
}
# 15. Field margins are the mockup .field 11px. v0.48: the margin lives on
# the parent FieldBorderStyle Border now (the field itself carries no
# layout attrs — the wrap moved them out), so pin the Border's margin.
if (-not ([regex]::IsMatch($mw, 'FieldBorderStyle\}" Margin="0,0,0,11">\s*<TextBox x:Name="AddEmail"'))) {
  $errors += 'AddEmail field margin must be 0,0,0,11 on its parent FieldBorderStyle Border (v0.45 item 5, v0.48 wrap)'
}
# 16. InputRender geometry proof exists (startup log + page-show probe).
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
  # test-v047-text-visible.js is ORPHANED (its 36/118/215/108/120 column
  # pins contradict v0.48 by design; no gate runs it — kept for history).
  # The v0.48 measured tests run here instead.
  foreach ($tn in 'test-v048-field-border.js','test-v048-open-buttons.js') {
    $tp = Join-Path $Root "scripts/$tn"
    if (-not (Test-Path $tp)) { $errors += "scripts/$tn missing" }
    else {
      & node $tp
      if ($LASTEXITCODE -ne 0) { $errors += "node scripts/$tn FAILED (see output above)" }
    }
  }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-text-visible NEGATIVE TEST FAILED: script passed on the old (pre-v0.47) pattern'; exit 1 }
  Write-Host "check-text-visible negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) { $errors | ForEach-Object { Write-Host "FAIL: $_" }; exit 1 }
Write-Host 'check-text-visible OK (bare-host KeyBox templates + FLAT-PILL Open buttons + flat chevron (v0.49 item 1) + Dashboard columns 32/115/207/118/165/128 + Last Login 165 + geometry proof).'
