# v0.48 (item 1b) — every TextBox/PasswordBox has a VISIBLE field border,
# drawn by a PARENT Border (the proven KeyBox shape), NOT by the template.
#
# Why (measured from his live 0.47 screenshot, not guessed): typed text
# PASSED live on 0.47 (bare-host template was the fix) but the fields have
# NO visible border — text floats ("hawa hawa"). v0.47's assumption was
# WRONG: the default WPF ScrollViewer template has NO Border element, so
# Background/BorderBrush/BorderThickness bound onto PART_ContentHost paint
# NOTHING. Live 0.47 pixels prove it: no border on any field; the search
# boxes' parent Border painted only its pale BorderBrush #D5E8E2 in Green
# (~1.25:1) — effectively invisible.
#
# The fix is the PROVEN KeyBox shape: the edge comes from the PARENT
# Border (ActivationWindow.xaml: parent Border CornerRadius 8 draws the
# edge, TextBox Transparent + BorderThickness 0) — NOT from the template.
# Shared style FieldBorderStyle: Background CardBrush, BorderBrush
# InputBorderBrush, BorderThickness 1, CornerRadius 9 (mockup .field).
# The bare-host template is UNTOUCHED (still the v0.47 shape that fixed
# the text) — this gate re-pins it so the border fix never regresses it.
# Password show/hide pairs share ONE Border with an inner Grid (the
# code-behind toggles the CHILDREN's Visibility; a visible empty Border
# would cover the field).
#
# The measured JS test runs here (not in -Negative mode: it reads the
# files, and the Negative reversions below are in-memory only).
# Negative test: run with -Negative to verify the script FAILS on the
# pre-v0.48 pattern (no FieldBorderStyle, fields CardBrush + Border 1,
# search Borders pale BorderBrush, template reverted to Grid/Border).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$app = Get-Content -Raw (Join-Path $src 'App.xaml')
$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$bw = Get-Content -Raw (Join-Path $src 'Views/BrowserWindow.xaml')
$act = Get-Content -Raw (Join-Path $src 'Views/ActivationWindow.xaml')

if ($Negative) {
  # Simulate the pre-v0.48 (v0.47) pattern (in-memory only; tree untouched).
  # (a) FieldBorderStyle gone (no shared parent-Border style).
  $app = $app.Replace('x:Key="FieldBorderStyle"', 'x:Key="FieldBorderStyleGone"')
  # (b) TextBox/PasswordBox back to painting their own square edge.
  $app = $app.Replace('Background" Value="Transparent"', 'Background" Value="{DynamicResource CardBrush}"')
  $app = $app.Replace('BorderThickness" Value="0"', 'BorderThickness" Value="1"')
  # (c) MainWindow fields unwrapped (plain Borders, no FieldBorderStyle).
  $mw = $mw.Replace('Style="{StaticResource FieldBorderStyle}"', 'Style="{StaticResource CardBorderStyle}"')
  # (d) Bare-host template reverted to the v0.46 Grid/Border shape.
  $app = $app.Replace('VerticalAlignment="Stretch"', 'Margin="{TemplateBinding Padding}"')
  # (e) BrowserWindow address pill back to the pale LineBrush edge.
  $bw = $bw.Replace('BorderBrush="{DynamicResource InputBorderBrush}"', 'BorderBrush="{DynamicResource LineBrush}"')
}

# 1. FieldBorderStyle exists with the KeyBox values.
$fbsStart = $app.IndexOf('x:Key="FieldBorderStyle"')
if ($fbsStart -lt 0) { $errors += 'App.xaml : FieldBorderStyle missing (v0.48 item 1b — the parent Border draws the field edge)' }
else {
  $fbsEnd = $app.IndexOf('</Style>', $fbsStart)
  $fbs = $app.Substring($fbsStart, $fbsEnd - $fbsStart)
  if (-not $fbs.Contains('Background" Value="{DynamicResource CardBrush}"')) { $errors += 'FieldBorderStyle Background must be CardBrush (v0.48 item 1b)' }
  if (-not $fbs.Contains('BorderBrush" Value="{DynamicResource InputBorderBrush}"')) { $errors += 'FieldBorderStyle BorderBrush must be InputBorderBrush — the visible field token (Green #97BFAE ~2.1:1, Amber #C9B78E, Dark #4E5A70) (v0.48 item 1b)' }
  if (-not $fbs.Contains('BorderThickness" Value="1"')) { $errors += 'FieldBorderStyle BorderThickness must be 1 (v0.48 item 1b)' }
  if (-not $fbs.Contains('CornerRadius" Value="9"')) { $errors += 'FieldBorderStyle CornerRadius must be 9 (mockup .field — this also answers "kone gol kyun nahi") (v0.48 item 1b)' }
  if (-not $fbs.Contains('HoverBorderBrush')) { $errors += 'FieldBorderStyle must recolour on hover (HoverBorderBrush — old template trigger moved out) (v0.48 item 1b)' }
  if (-not $fbs.Contains('IsKeyboardFocusWithin')) { $errors += 'FieldBorderStyle must recolour on focus-within (AmberBrush) (v0.48 item 1b)' }
}

# 2. Global TextBox/PasswordBox styles are Transparent + BorderThickness 0 (KeyBox-like).
foreach ($t in 'TextBox','PasswordBox') {
  $stStart = $app.IndexOf("<Style TargetType=`"$t`">")
  if ($stStart -lt 0) { $errors += "App.xaml : global $t style missing" ; continue }
  $stEnd = $app.IndexOf('</Style>', $stStart)
  $st = $app.Substring($stStart, $stEnd - $stStart)
  if (-not $st.Contains('Background" Value="Transparent"')) { $errors += "$t style Background must be Transparent (parent Border paints CardBrush) (v0.48 item 1b)" }
  if (-not $st.Contains('BorderThickness" Value="0"')) { $errors += "$t style BorderThickness must be 0 (parent Border draws the edge) (v0.48 item 1b)" }
  # 3. Bare-host template UNTOUCHED (the 0.47 win is protected).
  $tplStart = $st.IndexOf('<ControlTemplate')
  if ($tplStart -lt 0) { $errors += "$t style has no ControlTemplate (v0.48 item 1b)" ; continue }
  $tplEnd = $st.IndexOf('</ControlTemplate>', $tplStart)
  $tpl = $st.Substring($tplStart, $tplEnd - $tplStart)
  if ($tpl.Contains('<Grid>') -or $tpl.Contains('<Border') -or $tpl.Contains('x:Name="Watermark"')) { $errors += "$t template must stay the bare host (no Grid/Border/Watermark — v0.47 proved this shape fixes the text) (v0.48 item 1b)" }
  if (-not $tpl.Contains('VerticalAlignment="Stretch"')) { $errors += "$t host must be Stretch (v0.47 shape) (v0.48 item 1b)" }
}

# 4. MainWindow: 48 FieldBorderStyle Borders (45 field + 3 search) for 53 fields.
$fbsCount = ([regex]::Matches($mw, [regex]::Escape('<Border Style="{StaticResource FieldBorderStyle}"'))).Count
if ($fbsCount -ne 48) { $errors += "MainWindow must have 48 FieldBorderStyle Borders (45 field + 3 search) — got $fbsCount (v0.48 item 1b)" }
$tbCount = ([regex]::Matches($mw, '<TextBox[\s>]')).Count
$pwCount = ([regex]::Matches($mw, '<PasswordBox[\s>]')).Count
if ($tbCount -ne 48 -or $pwCount -ne 5) { $errors += "MainWindow must have 48 TextBox + 5 PasswordBox (53 fields) — got $tbCount + $pwCount (v0.48 item 1b)" }
$searchCount = ([regex]::Matches($mw, [regex]::Escape('<Border Style="{StaticResource FieldBorderStyle}"') + '[^>]*Padding="10,0" Width="230" Height="32"')).Count
if ($searchCount -ne 3) { $errors += "Dashboard/Manager/Logs search Borders must use FieldBorderStyle — got $searchCount (v0.48 item 1b — the 0.47 search edge was pale #D5E8E2, ~1.25:1)" }
$pairCount = ([regex]::Matches($mw, '<Border Style="\{StaticResource FieldBorderStyle\}"[^>]*>\s*<Grid>\s*<PasswordBox')).Count
if ($pairCount -ne 5) { $errors += "5 password show/hide pairs must share ONE Border with an inner Grid — got $pairCount (v0.48 item 1b)" }
if ($mw -match 'FieldBorderStyle[^>]*>\s*<TextBox[^>]*Visibility="Collapsed"') { $errors += 'No Collapsed visible TextBox may have its own Border (the eye toggle changes the CHILDREN) (v0.48 item 1b)' }

# 5. BrowserWindow address pill edge is the visible field token (radius 5 + TintBg kept, v0.19).
if (-not $bw.Contains('BorderBrush="{DynamicResource InputBorderBrush}"')) { $errors += 'BrowserWindow address pill edge must be InputBorderBrush (v0.48 item 1b — the pale LineBrush was ~1.25:1, invisible)' }

# 6. Activation KeyBox keeps its OWN parent Border (proven reference — do not touch).
$keyIdx = $act.IndexOf('x:Name="KeyBox"')
if ($keyIdx -lt 0) { $errors += 'ActivationWindow KeyBox missing (v0.48 item 1b)' }
else {
  $borderIdx = $act.LastIndexOf('<Border', $keyIdx)
  if ($borderIdx -lt 0) { $errors += 'KeyBox has no parent Border (v0.48 item 1b)' }
  else {
    $keyBlock = $act.Substring($borderIdx, $keyIdx - $borderIdx)
    if (-not $keyBlock.Contains('CornerRadius" Value="8"')) { $errors += 'KeyBox parent Border must keep CornerRadius 8 (v0.48 item 1b)' }
    if (-not $keyBlock.Contains('BorderBrush" Value="{DynamicResource InputBorderBrush}"')) { $errors += 'KeyBox parent Border must keep InputBorderBrush (v0.48 item 1b)' }
  }
}

# The measured JS test runs here (not in -Negative mode: it reads the
# files, and the Negative reversions above are in-memory only).
if (-not $Negative) {
  $tp = Join-Path $Root 'scripts/test-v048-field-border.js'
  if (-not (Test-Path $tp)) { $errors += 'scripts/test-v048-field-border.js missing' }
  else {
    & node $tp
    if ($LASTEXITCODE -ne 0) { $errors += 'node scripts/test-v048-field-border.js FAILED (see output above)' }
  }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-field-border NEGATIVE TEST FAILED: script passed on the old (pre-v0.48) pattern'; exit 1 }
  Write-Host "check-field-border negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) { $errors | ForEach-Object { Write-Host "FAIL: $_" }; exit 1 }
Write-Host 'check-field-border OK (FieldBorderStyle parent Borders on all 53 fields + 3 search boxes, bare-host template untouched, KeyBox reference intact).'
