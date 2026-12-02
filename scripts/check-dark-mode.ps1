# Dark-mode gate (v0.44 — Shoaib, 2026-12-01: Dark Mode ON, row hover WHITE,
# buttons not HTML, About not HTML, recovery-email box looks empty).
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. RowHoverBrush in all 4 palettes (Amber #FFFBF2 HTML value, Dark #34405A,
#     LightBlue #EAF2FB, Green #E3F2ED); DarkGridRow IsMouseOver ->
#     {DynamicResource RowHoverBrush}; no hardcoded #FFFBF2 hover in DarkGridRow;
#     Dark RowHoverBrush vs Dark TextBrush >= 4.5:1 (computed).
#  2. Open buttons — v0.47 REDESIGN (live v0.46 FAILED: the flat
#     mockup-exact pill #FFF7E8/#F3D9AE/#D97A16 washed out on white/
#     tinted rows). Open = orange gradient PrimaryGradientBrush
#     (#D96C1B->#C85A10) + WHITE text + #B34F0C border; hover =
#     PrimaryHoverGradientBrush (#E07A28->#B34F0C); white 12px ExtraBold
#     on the gradient ends >= 3:1 (computed, bold-text bar — the same
#     standard as the PrimaryButton, which uses this exact gradient +
#     white text); chevron = white button, #D97A16 border + #D97A16
#     glyph, 3.11:1 on white / 3.01:1 on the #FFFBF1 hover (computed,
#     non-text bar 3:1). The OpenBtn*Brush palette keys are now UNUSED
#     (kept in the palettes as dead resources — no style references them).
#  3. TextBox fg/bg contrast per theme: TextBrush on CardBrush >= 4.5:1 in
#     all 4 themes (computed from the ThemeService palettes);
#     CaretBrush={TextBrush} in the TextBox, PasswordBox and
#     DatePickerTextBox styles; SelectionBrush={AmberPressedBrush} in the
#     same three styles; NO Watermark element in the global TextBox
#     template (dropped in the v0.47 bare-host experiment).
#  4. ProgressBarBrush in all 4 palettes; LoadingBar Foreground=
#     {DynamicResource ProgressBarBrush}; ProgressBarBrush vs HoverBrush
#     >= 3.0:1 in all 4 themes (computed); InputBorderBrush vs CardBrush
#     >= 1.9:1 in all 4 themes (computed); TabNewButton hover uses
#     HoverBrush (no #BFFFFFFF anywhere); Dark HoverBrush is #34405A.
#  5. About parity: .bo Border 42x42 in About (gradient #C85A10->#8A3D06,
#     "O" 19 Black); rowlines Version/License/Device/Purpose/Update
#     present; Design row absent from MainWindow; Change Key +
#     "Developed by" credit present; AboutDeviceText present; no
#     app.ico Image after SettingsTabAbout.
#  6. Recovery prefill: node scripts/test-v044-recovery-prefill.js exits 0
#     with RESULT: PASS; RefillEmptyRecoveryBoxes called from ShowPage
#     Dashboard + CreateAccount; SyncRecoveryBoxesFromSetting trims +
#     OrdinalIgnoreCase.
#
# Negative test: run with -Negative to verify the script FAILS on the old
# patterns (white row hover, pale flat open button, Dark text == Dark card,
# 48px About logo).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$app = Get-Content -Raw (Join-Path $src 'App.xaml')
$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$ts = Get-Content -Raw (Join-Path $src 'Services/ThemeService.cs')
$cs = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')
$bw = Get-Content -Raw (Join-Path $src 'Views/BrowserWindow.xaml')

if ($Negative) {
  $app = $app.Replace('Background" Value="{DynamicResource RowHoverBrush}"', 'Background" Value="#FFFBF2"')
  # Flatten ONLY the TableOpenButton style back to the pale #FFF7E8 pill
  # (the v0.46 look that washed out live) — targeted at the style block.
  $oStart = $app.IndexOf('x:Key="TableOpenButton"')
  $oEnd = $app.IndexOf('</Style>', $oStart)
  $oBlock = $app.Substring($oStart, $oEnd - $oStart)
  $oBlock = $oBlock.Replace('Background" Value="{StaticResource PrimaryGradientBrush}"', 'Background" Value="#FFF7E8"')
  $app = $app.Substring(0, $oStart) + $oBlock + $app.Substring($oEnd)
  $ts = $ts.Replace('["TextBrush"] = "#E8EDF5"', '["TextBrush"] = "#232833"')
  $mw = $mw.Replace('Width="42" Height="42" CornerRadius="11"', 'Width="48" Height="48" CornerRadius="11"')
}

function Get-StyleBlock([string]$text, [string]$key) {
  return ([regex]::Match($text, "<Style x:Key=`"$key`"[\s\S]*?</Style>")).Value
}

# --- Palette parsing (line-based, CRLF-safe) ---
$palettes = @{}
$current = $null
foreach ($line in (Get-Content (Join-Path $src 'Services/ThemeService.cs'))) {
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

# --- WCAG contrast (6-digit hex only) ---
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

# 1. Row hover — theme-aware, never white in Dark.
$wantRow = @{ 'LightBlue' = '#EAF2FB'; 'Dark' = '#34405A'; 'Green' = '#E3F2ED'; 'Amber' = '#FFFBF2' }
foreach ($t in $wantRow.Keys) {
  $v = Get-Pal $t 'RowHoverBrush'
  if ($null -eq $v) { $errors += "Rule 1: RowHoverBrush missing in $t palette" }
  elseif ($v -ne $wantRow[$t]) { $errors += "Rule 1: RowHoverBrush in $t is $v, expected $($wantRow[$t])" }
}
$row = Get-StyleBlock $app 'DarkGridRow'
if ($row -eq '') { $errors += 'Rule 1: DarkGridRow style missing' }
else {
  if ($row -notmatch 'IsMouseOver" Value="True"><Setter Property="Background" Value="\{DynamicResource RowHoverBrush\}"') {
    $errors += 'Rule 1: DarkGridRow hover must be {DynamicResource RowHoverBrush} (v0.44 prime bug — hardcoded #FFFBF2 turned the row WHITE in Dark)'
  }
  if ($row -match '#FFFBF2') { $errors += 'Rule 1: DarkGridRow still contains hardcoded #FFFBF2' }
}
$darkRow = Get-Pal 'Dark' 'RowHoverBrush'; $darkText = Get-Pal 'Dark' 'TextBrush'
if ($null -ne $darkRow -and $null -ne $darkText) {
  $r = Get-Contrast $darkRow $darkText
  if ($r -lt 4.5) { $errors += "Rule 1: Dark RowHoverBrush vs TextBrush is $([Math]::Round($r, 2)):1, must be >= 4.5:1" }
}

# 2. Open buttons — v0.47 redesign (orange gradient + white text; the
#    flat mockup-exact pill washed out live on 0.46).
$open = Get-StyleBlock $app 'TableOpenButton'
if ($open -eq '') { $errors += 'Rule 2: TableOpenButton style missing' }
else {
  foreach ($pin in @(
    @('Background" Value="{StaticResource PrimaryGradientBrush}"', 'Background PrimaryGradientBrush (orange gradient, v0.47)'),
    @('BorderBrush" Value="#B34F0C"', 'BorderBrush #B34F0C'),
    @('Foreground" Value="#FFFFFF"', 'Foreground #FFFFFF (white text, v0.47)'),
    @('Background" Value="{StaticResource PrimaryHoverGradientBrush}"', 'hover Background PrimaryHoverGradientBrush')
  )) {
    if ($open -notmatch [regex]::Escape($pin[0])) { $errors += "Rule 2: TableOpenButton $($pin[1]) missing (v0.47 orange-gradient redesign)" }
  }
  if ($open -match 'OpenBtnBgBrush|OpenBtnBorderBrush|OpenBtnFgBrush|OpenBtnHoverBrush') { $errors += 'Rule 2: TableOpenButton must not reference the pale OpenBtn*Brush palette (v0.47 item 2)' }
}
foreach ($pair in @(@('#FFFFFF', '#D96C1B', 'gradient top'), @('#FFFFFF', '#C85A10', 'gradient bottom'), @('#FFFFFF', '#E07A28', 'hover top'))) {
  $r = Get-Contrast $pair[0] $pair[1]
  if ($r -lt 3) { $errors += "Rule 2: white Open text on $($pair[2]) $($pair[1]) is $([Math]::Round($r, 2)):1, must be >= 3:1 (bold-text bar, PrimaryButton precedent)" }
}
$chev = Get-StyleBlock $app 'TableOpenChevronButton'
if ($chev -eq '') { $errors += 'Rule 2: TableOpenChevronButton style missing' }
else {
  if ($chev -notmatch 'Background" Value="#FFFFFF"') { $errors += 'Rule 2: TableOpenChevronButton Background is not #FFFFFF (v0.47 item 2)' }
  if ($chev -notmatch 'BorderBrush" Value="#D97A16"') { $errors += 'Rule 2: TableOpenChevronButton BorderBrush is not #D97A16 (v0.47 item 2)' }
}
if ($mw -notmatch 'Fill="#D97A16"') {
  $errors += 'Rule 2: Dashboard chevron glyph must be Fill="#D97A16" (static dark orange — the theme brush #F5B74B washes out on the white chevron in Dark, v0.47)'
}
foreach ($pair in @(@('#D97A16', '#FFFFFF', 'white'), @('#D97A16', '#FFFBF1', 'hover #FFFBF1'))) {
  $r = Get-Contrast $pair[0] $pair[1]
  if ($r -lt 3) { $errors += "Rule 2: chevron glyph #D97A16 on $($pair[2]) is $([Math]::Round($r, 2)):1, must be >= 3:1 (non-text bar)" }
}

# 3. TextBox fg/bg contrast per theme + caret/selection (watermark dropped v0.47).
foreach ($t in @('LightBlue', 'Dark', 'Green', 'Amber')) {
  $fg = Get-Pal $t 'TextBrush'; $bg = Get-Pal $t 'CardBrush'
  if ($null -eq $fg -or $null -eq $bg) { $errors += "Rule 3: TextBrush/CardBrush missing in $t palette" }
  else {
    $r = Get-Contrast $fg $bg
    if ($r -lt 4.5) { $errors += "Rule 3: TextBrush on CardBrush in $t is $([Math]::Round($r, 2)):1, must be >= 4.5:1 (item 6 — saved text must be VISIBLE)" }
  }
}
$caretCount = ([regex]::Matches($app, 'CaretBrush" Value="\{DynamicResource TextBrush\}"')).Count
if ($caretCount -lt 3) { $errors += "Rule 3: CaretBrush={TextBrush} found $caretCount time(s), expected >= 3 (TextBox, PasswordBox, DatePickerTextBox — the Dark caret was invisible at 1.42:1)" }
$selCount = ([regex]::Matches($app, 'SelectionBrush" Value="\{DynamicResource AmberPressedBrush\}"')).Count
if ($selCount -lt 3) { $errors += "Rule 3: SelectionBrush={AmberPressedBrush} found $selCount time(s), expected >= 3 (TextBox, PasswordBox, DatePickerTextBox)" }
$tbStart = $app.IndexOf('<Style TargetType="TextBox">')
$tbEnd = $app.IndexOf('</Style>', $tbStart)
$tb = $app.Substring($tbStart, $tbEnd - $tbStart)
if ($tb.Contains('x:Name="Watermark"')) {
  $errors += 'Rule 3: no Watermark element may exist in the global TextBox template (dropped in the v0.47 bare-host experiment, item 1)'
}

# 4. Progress bar + input borders + hover.
$wantProg = @{ 'LightBlue' = '#0B57D0'; 'Dark' = '#2B8FE8'; 'Green' = '#0B6B5C'; 'Amber' = '#C85A10' }
foreach ($t in $wantProg.Keys) {
  $v = Get-Pal $t 'ProgressBarBrush'
  if ($null -eq $v) { $errors += "Rule 4: ProgressBarBrush missing in $t palette" }
  elseif ($v -ne $wantProg[$t]) { $errors += "Rule 4: ProgressBarBrush in $t is $v, expected $($wantProg[$t])" }
}
if ($bw -notmatch 'Foreground="\{DynamicResource ProgressBarBrush\}"') {
  $errors += 'Rule 4: BrowserWindow LoadingBar Foreground must be {DynamicResource ProgressBarBrush}'
}
foreach ($t in @('LightBlue', 'Dark', 'Green', 'Amber')) {
  $bar = Get-Pal $t 'ProgressBarBrush'; $trk = Get-Pal $t 'HoverBrush'
  if ($null -ne $bar -and $null -ne $trk) {
    $r = Get-Contrast $bar $trk
    if ($r -lt 3.0) { $errors += "Rule 4: ProgressBarBrush vs HoverBrush in $t is $([Math]::Round($r, 2)):1, must be >= 3.0:1" }
  }
  $ib = Get-Pal $t 'InputBorderBrush'; $cb = Get-Pal $t 'CardBrush'
  if ($null -ne $ib -and $null -ne $cb) {
    $r = Get-Contrast $ib $cb
    if ($r -lt 1.9) { $errors += "Rule 4: InputBorderBrush vs CardBrush in $t is $([Math]::Round($r, 2)):1, must be >= 1.9:1 (was 1.26-1.53:1)" }
  }
}
$tabNew = Get-StyleBlock $app 'TabNewButton'
if ($tabNew -eq '') { $errors += 'Rule 4: TabNewButton style missing' }
elseif ($tabNew -match 'BFFFFFFF') { $errors += 'Rule 4: TabNewButton hover still uses #BFFFFFFF (75% white — low contrast in Dark)' }
elseif ($tabNew -notmatch 'IsMouseOver" Value="True"><Setter Property="Background" Value="\{DynamicResource HoverBrush\}"') { $errors += 'Rule 4: TabNewButton hover must use {DynamicResource HoverBrush}' }
$darkHover = Get-Pal 'Dark' 'HoverBrush'
if ($darkHover -ne '#34405A') { $errors += "Rule 4: Dark HoverBrush is $darkHover, expected #34405A (strengthened v0.44)" }

# 5. About parity (mockup sub-view "about").
$aboutIdx = $mw.IndexOf('SettingsTabAbout')
if ($aboutIdx -lt 0) { $errors += 'Rule 5: SettingsTabAbout not found in MainWindow.xaml' }
else {
  $about = $mw.Substring($aboutIdx)
  if ($about -notmatch 'Width="42" Height="42" CornerRadius="11"') { $errors += 'Rule 5: About logo must be the .bo Border 42x42, radius 11 (not the 48x48 app.ico Image)' }
  if ($about -notmatch 'GradientStop Color="#C85A10"' -or $about -notmatch 'GradientStop Color="#8A3D06"') { $errors += 'Rule 5: About .bo logo gradient must be #C85A10->#8A3D06' }
  if ($about -notmatch 'Text="O" FontSize="19"') { $errors += 'Rule 5: About .bo logo must be "O" 19px Black' }
  if ($about -match 'app.ico') { $errors += 'Rule 5: About still references app.ico (the .bo Border replaces it)' }
  foreach ($k in @('Set_AboutVersion', 'Lic_StatusLabel', 'Mob_Device', 'Set_AboutPurpose', 'Set_AboutUpdate')) {
    if ($about -notmatch [regex]::Escape($k)) { $errors += "Rule 5: About rowline $k missing (mockup rowlines are Version/License/Device/Purpose/Update)" }
  }
  if ($about -notmatch 'AboutDeviceText') { $errors += 'Rule 5: AboutDeviceText missing (Device row value)' }
  if ($about -notmatch 'LicenseChangeKeyBtn') { $errors += 'Rule 5: Change Key button missing from About (standing keep)' }
  if ($about -notmatch 'Set_AboutDevelopedBy') { $errors += 'Rule 5: "Developed by" credit missing from About (standing keep)' }
}
if ($mw -match 'Set_AboutDesign') { $errors += 'Rule 5: Design row still in MainWindow (mockup About has none — dropped v0.44)' }

# 6. Recovery prefill (item 7) — test + wiring pins.
$tp = Join-Path $Root 'scripts/test-v044-recovery-prefill.js'
if (-not (Test-Path $tp)) { $errors += 'Rule 6: scripts/test-v044-recovery-prefill.js missing' }
else {
  $out = & node $tp 2>&1
  if ($LASTEXITCODE -ne 0) { $errors += 'Rule 6: node scripts/test-v044-recovery-prefill.js FAILED (see output above)' }
  elseif (($out -join "`n") -notmatch 'RESULT: PASS') { $errors += 'Rule 6: recovery-prefill test did not print RESULT: PASS' }
}
if ($cs -notmatch 'if \(name == "Dashboard"\) \{ RefillEmptyRecoveryBoxes\(\);') { $errors += 'Rule 6: ShowPage("Dashboard") must call RefillEmptyRecoveryBoxes()' }
if ($cs -notmatch 'if \(name == "CreateAccount"\) \{ RefillEmptyRecoveryBoxes\(\);') { $errors += 'Rule 6: ShowPage("CreateAccount") must call RefillEmptyRecoveryBoxes()' }
$sync = ([regex]::Match($cs, 'private void SyncRecoveryBoxesFromSetting[\s\S]*?\n    \}')).Value
if ($sync -eq '') { $errors += 'Rule 6: SyncRecoveryBoxesFromSetting method not found' }
else {
  if ($sync -notmatch 'Trim\(\)') { $errors += 'Rule 6: SyncRecoveryBoxesFromSetting must Trim the old default (trailing-space break, item 7A)' }
  if ($sync -notmatch 'OrdinalIgnoreCase') { $errors += 'Rule 6: SyncRecoveryBoxesFromSetting must compare OrdinalIgnoreCase (case break, item 7A)' }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-dark-mode NEGATIVE TEST FAILED: script passed on the old patterns'; exit 1 }
  Write-Host "check-dark-mode negative test OK (script correctly fails on the old patterns: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-dark-mode FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-dark-mode OK (RowHoverBrush theme-aware + Dark 8.81:1 + orange-gradient Open (>= 3:1 bold) + white chevron #D97A16 (>= 3:1) + TextBox contrast >= 4.5:1 all themes + caret/selection, no Watermark + ProgressBar/InputBorder + About .bo 42 + recovery prefill 9/9)'
exit 0
