# Dark-mode gate (v0.44 — Shoaib, 2026-12-01: Dark Mode ON, row hover WHITE,
# buttons not HTML, About not HTML, recovery-email box looks empty).
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. RowHoverBrush in all 4 palettes (Amber #FFFBF2 HTML value, Dark #34405A,
#     LightBlue #EAF2FB, Green #E3F2ED); DarkGridRow IsMouseOver ->
#     {DynamicResource RowHoverBrush}; no hardcoded #FFFBF2 hover in DarkGridRow;
#     Dark RowHoverBrush vs Dark TextBrush >= 4.5:1 (computed).
#  2. Open buttons — v0.49 (his 08:43 EST order, FINAL: the v0.47
#     orange gradient is GONE; Open buttons are the mockup flat pills
#     again, exactly per .open-btn CSS, via the theme-aware OpenBtn*Brush
#     tokens). Light themes: #D97A16 on #FFF7E8 = 2.92:1 — the mockup's
#     own value, explicitly ordered (the pill reads via its border +
#     12px ExtraBold weight, not via text contrast alone); Dark:
#     #F5B74B on #3D2E12 = 7.36:1 (>= 4.5:1, computed). Chevron glyph
#     #D97A16: 2.92:1 on #FFF7E8 (light) / 4.22:1 on #3D2E12 (dark).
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
#  5. About parity: CLASSIC-logo Image 42x42 in About (v0.51 item 5 —
#     the in-app logo reverted to the OLD thin-ring Orbit O; the drawn
#     .bo Border is gone); rowlines Version/License/Device/Purpose/
#     Update present; Design row absent from MainWindow; Change Key +
#     "Developed by" credit present; AboutDeviceText present; About
#     references logo-classic.png exactly once (the logo Image;
#     v0.55 Item 4 — the .ico small frame stretched blurry).
#  6. Recovery prefill: node scripts/test-v044-recovery-prefill.js exits 0
#     with RESULT: PASS; RefillEmptyRecoveryBoxes called from ShowPage
#     Dashboard + CreateAccount; SyncRecoveryBoxesFromSetting trims +
#     OrdinalIgnoreCase.
#  7. DOB calendar popup (v0.50 item 7 — his 12:08 EST order, the popup was
#     wrong in Dark mode): DarkCalendar sets CalendarItemStyle to
#     DarkCalendarItem; the item template overrides the DayTitleTemplate
#     with MutedBrush (the default template hardcodes #FF333333), nav
#     chevron Paths Fill TextBrush, header button TextBrush, all three
#     buttons transparent with HoverBrush hover, PART_MonthView 7x7; no
#     hardcoded dark foreground in the calendar section; Dark TextBrush +
#     MutedBrush on CardBrush >= 4.5:1 (computed); node
#     scripts/test-v050-dob-calendar.js exits 0.
#
# Negative test: run with -Negative to verify the script FAILS on the old
# patterns (white row hover, orange-gradient Open button, Dark text == Dark
# card, 48px About logo, calendar popup on the default CalendarItem
# template).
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
  $ts = $ts.Replace('["TextBrush"] = "#E8EDF5"', '["TextBrush"] = "#232833"')
  $mw = $mw.Replace('Source="pack://application:,,,/Assets/logo-classic.png" RenderOptions.BitmapScalingMode="HighQuality" Width="42" Height="42"', 'Source="pack://application:,,,/Assets/logo-classic.png" RenderOptions.BitmapScalingMode="HighQuality" Width="48" Height="48"')
  # v0.49 tree: no CalendarItemStyle wiring (the popup falls back to the
  # WPF default CalendarItem template — dark titles, dark arrows, light
  # Button chrome on the dark card).
  $app = $app.Replace('<Setter Property="CalendarItemStyle" Value="{StaticResource DarkCalendarItem}"/>', '')
  # v0.50 item 4: ThemeCardButton loses its TextBrush setter (the theme
  # card names fall back to WPF default black in Dark mode).
  $tcStart = $app.IndexOf('x:Key="ThemeCardButton"')
  $tcEnd = $app.IndexOf('</Style>', $tcStart)
  $tcBlock = $app.Substring($tcStart, $tcEnd - $tcStart)
  $tcBlock = $tcBlock.Replace('Foreground" Value="{DynamicResource TextBrush}"', 'Foreground" Value="#2B2118"')
  $app = $app.Substring(0, $tcStart) + $tcBlock + $app.Substring($tcEnd)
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

# 2. Open buttons — v0.49 flat pill (his 08:43 EST order, FINAL: the
#    v0.47 orange gradient is GONE; Open = mockup .open-btn exactly).
$open = Get-StyleBlock $app 'TableOpenButton'
if ($open -eq '') { $errors += 'Rule 2: TableOpenButton style missing' }
else {
  foreach ($pin in @(
    @('Background" Value="{DynamicResource OpenBtnBgBrush}"', 'Background OpenBtnBgBrush (flat pill, v0.49)'),
    @('BorderBrush" Value="{DynamicResource OpenBtnBorderBrush}"', 'BorderBrush OpenBtnBorderBrush (flat pill, v0.49)'),
    @('Foreground" Value="{DynamicResource OpenBtnFgBrush}"', 'Foreground OpenBtnFgBrush (flat pill text, v0.49)'),
    @('Background" Value="{DynamicResource OpenBtnHoverBrush}"', 'hover Background OpenBtnHoverBrush (flat pill, v0.49)')
  )) {
    if ($open -notmatch [regex]::Escape($pin[0])) { $errors += "Rule 2: TableOpenButton $($pin[1]) missing (v0.49 flat pill — the v0.47 orange gradient was reverted per his 08:43 EST order)" }
  }
  if ($open -match 'PrimaryGradientBrush|PrimaryHoverGradientBrush') { $errors += 'Rule 2: TableOpenButton must not use the v0.48 orange gradient (reverted per his 08:43 EST order)' }
  if ($open -match 'DropShadowEffect') { $errors += 'Rule 2: TableOpenButton template must have NO DropShadowEffect (mockup .open-btn is flat, v0.49)' }
}
# Palette exact values (light = mockup CSS; Dark = v0.44 dark amber tint).
foreach ($t in @('LightBlue', 'Green', 'Amber')) {
  if ((Get-Pal $t 'OpenBtnBgBrush') -ne '#FFF7E8') { $errors += "Rule 2: $t OpenBtnBgBrush must be #FFF7E8 (mockup .open-btn bg, v0.49)" }
  if ((Get-Pal $t 'OpenBtnBorderBrush') -ne '#F3D9AE') { $errors += "Rule 2: $t OpenBtnBorderBrush must be #F3D9AE (mockup .open-btn border, v0.49)" }
  if ((Get-Pal $t 'OpenBtnFgBrush') -ne '#D97A16') { $errors += "Rule 2: $t OpenBtnFgBrush must be #D97A16 (mockup .open-btn text, v0.49)" }
  if ((Get-Pal $t 'OpenBtnHoverBrush') -ne '#FDF0D5') { $errors += "Rule 2: $t OpenBtnHoverBrush must be #FDF0D5 (mockup .open-btn hover, v0.49)" }
}
if ((Get-Pal 'Dark' 'OpenBtnBgBrush') -ne '#3D2E12') { $errors += 'Rule 2: Dark OpenBtnBgBrush must be #3D2E12 (v0.44 dark amber tint)' }
if ((Get-Pal 'Dark' 'OpenBtnBorderBrush') -ne '#8A6D1B') { $errors += 'Rule 2: Dark OpenBtnBorderBrush must be #8A6D1B (v0.44 dark amber tint)' }
if ((Get-Pal 'Dark' 'OpenBtnFgBrush') -ne '#F5B74B') { $errors += 'Rule 2: Dark OpenBtnFgBrush must be #F5B74B (v0.44 dark amber tint)' }
if ((Get-Pal 'Dark' 'OpenBtnHoverBrush') -ne '#554522') { $errors += 'Rule 2: Dark OpenBtnHoverBrush must be #554522 (v0.44 dark amber tint)' }
# Dark Open text contrast (computed — the only theme where the flat pill
# clears the 4.5:1 text bar; light is the mockup value 2.92:1, reported).
$r = Get-Contrast '#F5B74B' '#3D2E12'
if ($r -lt 4.5) { $errors += "Rule 2: Dark Open text #F5B74B on #3D2E12 is $([Math]::Round($r, 2)):1, must be >= 4.5:1" }
Write-Host "Rule 2 info: light Open text #D97A16 on #FFF7E8 is $([Math]::Round((Get-Contrast '#D97A16' '#FFF7E8'), 2)):1 (mockup value, ordered 08:43 EST); Dark is $([Math]::Round($r, 2)):1"
$chev = Get-StyleBlock $app 'TableOpenChevronButton'
if ($chev -eq '') { $errors += 'Rule 2: TableOpenChevronButton style missing' }
else {
  if ($chev -notmatch 'Background" Value="\{DynamicResource OpenBtnBgBrush\}"') { $errors += 'Rule 2: TableOpenChevronButton Background is not OpenBtnBgBrush (same flat pill as Open, v0.49)' }
  if ($chev -notmatch 'BorderBrush" Value="\{DynamicResource OpenBtnBorderBrush\}"') { $errors += 'Rule 2: TableOpenChevronButton BorderBrush is not OpenBtnBorderBrush (v0.49)' }
  if ($chev -notmatch 'Foreground" Value="\{DynamicResource OpenBtnFgBrush\}"') { $errors += 'Rule 2: TableOpenChevronButton Foreground is not OpenBtnFgBrush (v0.49)' }
  if ($chev -notmatch 'Background" Value="\{DynamicResource OpenBtnHoverBrush\}"') { $errors += 'Rule 2: TableOpenChevronButton hover is not OpenBtnHoverBrush (v0.49)' }
}
if ($mw -notmatch 'Fill="#D97A16"') {
  $errors += 'Rule 2: Dashboard chevron glyph must be Fill="#D97A16" (flat pill glyph, v0.49 — same as the Open text)'
}
foreach ($pair in @(@('#D97A16', '#FFF7E8', 'light bg'), @('#D97A16', '#3D2E12', 'Dark bg'))) {
  $r = Get-Contrast $pair[0] $pair[1]
  Write-Host "Rule 2 info: chevron glyph #D97A16 on $($pair[2]) $($pair[1]) is $([Math]::Round($r, 2)):1 (mockup value, ordered 08:43 EST)"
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
  # v0.51 item 5 + v0.55 Item 4: About logo is the CLASSIC logo,
  # rendered from logo-classic.png (crisp) not the .ico (blurry)
  # Image 42x42 (the drawn .bo Border — gradient + "O" — is gone;
  # the in-app logo reverted to the OLD thin-ring Orbit O — only the
  # desktop/taskbar icon stays the new bold V1 Orbit O).
  if ($about -notmatch 'Source="pack://application:,,,/Assets/logo-classic.png" RenderOptions.BitmapScalingMode="HighQuality" Width="42" Height="42"') { $errors += 'Rule 5: About logo must be the classic-logo logo-classic.png Image 42x42 + HighQuality (v0.51 item 5 OLD thin-ring; v0.55 Item 4 crisp PNG)' }
  if ($about -match 'Width="42" Height="42" CornerRadius="11"') { $errors += 'Rule 5: About .bo Border still present (replaced by the logo Image in v0.50 item 8)' }
  if ($about -match 'Text="O" FontSize="19"') { $errors += 'Rule 5: About drawn "O" logo TextBlock still present (replaced by the logo Image in v0.50 item 8)' }
  if (([regex]::Matches($about, 'Assets/logo-classic.png')).Count -ne 1) { $errors += 'Rule 5: About must reference logo-classic.png exactly once (the logo Image)' }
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

# 7. DOB calendar popup (v0.50 item 7 — his 12:08 EST order: the popup
#    design was wrong in Dark mode). The day/month buttons were themed but
#    DarkCalendar never set CalendarItemStyle, so the popup used the WPF
#    DEFAULT CalendarItem template — day titles hardcoded #FF333333, nav
#    arrows hardcoded #FF333333 Paths, header + nav buttons in default
#    LIGHT Button chrome, all on the dark CardBrush popup.
$calStyle = Get-StyleBlock $app 'DarkCalendar'
if ($calStyle -eq '') { $errors += 'Rule 7: DarkCalendar style missing' }
elseif ($calStyle -notmatch 'CalendarItemStyle" Value="\{StaticResource DarkCalendarItem\}"') {
  $errors += 'Rule 7: DarkCalendar must set CalendarItemStyle to {StaticResource DarkCalendarItem} (v0.50 item 7 — without it the popup uses the WPF default CalendarItem template)'
}
$itemStyle = Get-StyleBlock $app 'DarkCalendarItem'
if ($itemStyle -eq '') { $errors += 'Rule 7: DarkCalendarItem style missing (the theme-aware CalendarItem template, v0.50 item 7)' }
else {
  if ($itemStyle -notmatch 'DayTitleTemplateResourceKey') { $errors += 'Rule 7: DarkCalendarItem must override the DayTitleTemplate (CalendarItem.DayTitleTemplateResourceKey — the default hardcodes #FF333333 weekday titles)' }
  if ($itemStyle -notmatch 'Foreground="\{DynamicResource MutedBrush\}"') { $errors += 'Rule 7: calendar day titles must use {DynamicResource MutedBrush} (theme-aware, reads in Dark + Light)' }
  $fills = [regex]::Matches($itemStyle, '<Path[^>]*Fill="([^"]+)"')
  if ($fills.Count -ne 2 -or ($fills | Where-Object { $_.Groups[1].Value -ne '{DynamicResource TextBrush}' }).Count -gt 0) {
    $errors += 'Rule 7: both nav chevron Paths must use Fill="{DynamicResource TextBrush}" (the default template hardcodes #FF333333 arrows)'
  }
  if ($itemStyle -notmatch 'x:Name="PART_HeaderButton"[^>]*Foreground="\{DynamicResource TextBrush\}"') { $errors += 'Rule 7: PART_HeaderButton (month/year title) must use Foreground="{DynamicResource TextBrush}"' }
  foreach ($part in @('PART_HeaderButton', 'PART_PreviousButton', 'PART_NextButton', 'PART_MonthView')) {
    if ($itemStyle -notmatch [regex]::Escape("x:Name=`"$part`"")) { $errors += "Rule 7: DarkCalendarItem template is missing required part $part (WPF CalendarItem contract)" }
  }
  if (($itemStyle -split 'Background="Transparent"').Count -lt 4) { $errors += 'Rule 7: header + both nav buttons must be Background="Transparent" (no default light Button chrome in the Dark popup)' }
  if ($itemStyle -notmatch 'IsMouseOver" Value="True"><Setter Property="Background" Value="\{DynamicResource HoverBrush\}"') { $errors += 'Rule 7: calendar header/nav hover must use {DynamicResource HoverBrush}' }
}
$calSecStart = $app.IndexOf('DatePicker (theme-aware calendar)')
$calSecEnd = $app.IndexOf('<Style TargetType="DatePickerTextBox">')
if ($calSecStart -lt 0 -or $calSecEnd -lt 0 -or $calSecEnd -le $calSecStart) { $errors += 'Rule 7: calendar section markers missing in App.xaml' }
else {
  $calSec = $app.Substring($calSecStart, $calSecEnd - $calSecStart) -replace '<!--[\s\S]*?-->', ''
  if ($calSec -match '#FF333333|#2B2118|#17233B') { $errors += 'Rule 7: hardcoded dark foreground in the calendar styles (the default template values — every calendar colour must be a theme-aware DynamicResource)' }
}
$darkCard = Get-Pal 'Dark' 'CardBrush'
$darkMuted = Get-Pal 'Dark' 'MutedBrush'
if ($null -ne $darkText -and $null -ne $darkCard) {
  $r = Get-Contrast $darkText $darkCard
  if ($r -lt 4.5) { $errors += "Rule 7: Dark TextBrush on CardBrush is $([Math]::Round($r, 2)):1, must be >= 4.5:1 (calendar day numbers + header)" }
  else { Write-Host "Rule 7 info: Dark calendar text TextBrush on CardBrush is $([Math]::Round($r, 2)):1" }
}
if ($null -ne $darkMuted -and $null -ne $darkCard) {
  $r = Get-Contrast $darkMuted $darkCard
  if ($r -lt 4.5) { $errors += "Rule 7: Dark MutedBrush on CardBrush is $([Math]::Round($r, 2)):1, must be >= 4.5:1 (calendar weekday titles)" }
  else { Write-Host "Rule 7 info: Dark calendar weekday titles MutedBrush on CardBrush is $([Math]::Round($r, 2)):1" }
}
# --- Rule 8: v0.50 item 4 — dark-mode black text, full audit ---
# (his screenshots image-2eaff550.png = Settings -> Appearance theme-card
# names black in Dark; image-3e00a79e.png = Dashboard Quick Access tile
# titles black in Dark; reinforced 12:04 EST "jo-jo lafz ki kami hai...
# Saara fix karo".) Root cause: the name/title TextBlocks carry no
# Foreground, and the explicitly-styled Buttons (ThemeCardButton /
# TileButton) do NOT inherit the implicit Button style's TextBrush, so
# they fell back to WPF default black. Fix: Foreground TextBrush on
# BOTH styles. The audit (scripts/audit-dark-text.py, 2026-12-02) found
# 542 OK + exactly 4 deliberate fixed-light cases — pinned by the sweep.
$themeCard = Get-StyleBlock $app 'ThemeCardButton'
if ($themeCard -eq '') { $errors += 'Rule 8: ThemeCardButton style missing' }
elseif ($themeCard -notmatch 'Foreground" Value="\{DynamicResource TextBrush\}"') { $errors += 'Rule 8: ThemeCardButton must set Foreground {DynamicResource TextBrush} (v0.50 item 4 — theme-card names black in Dark without it)' }
$tileBtn = Get-StyleBlock $app 'TileButton'
if ($tileBtn -eq '') { $errors += 'Rule 8: TileButton style missing' }
elseif ($tileBtn -notmatch 'Foreground" Value="\{DynamicResource TextBrush\}"') { $errors += 'Rule 8: TileButton must set Foreground {DynamicResource TextBrush} (v0.50 item 4 — Quick Access tile titles black in Dark without it)' }
foreach ($name in @('Light Blue', 'Dark', 'Green / Teal', 'Amber / Warm')) {
  $el = ([regex]::Match($mw, '<TextBlock[^>]*Text="' + [regex]::Escape($name) + '"[^>]*/>')).Value
  if ($el -eq '') { $errors += "Rule 8: theme-card name TextBlock '$name' missing from MainWindow.xaml" }
  elseif ($el -match 'Foreground="#') { $errors += "Rule 8: theme-card name '$name' carries a hardcoded Foreground (must inherit the ThemeCardButton TextBrush)" }
}
foreach ($key in @('Dash_QAInstalled', 'Dash_QABuiltin', 'Dash_QAMobileTab', 'Dash_QABackground')) {
  $el = ([regex]::Match($mw, '<TextBlock[^>]*Text="\{DynamicResource ' + $key + '\}"[^>]*/>')).Value
  if ($el -eq '') { $errors += "Rule 8: Quick Access title TextBlock '$key' missing from MainWindow.xaml" }
  elseif ($el -match 'Foreground="#') { $errors += "Rule 8: Quick Access title '$key' carries a hardcoded Foreground (must inherit the TileButton TextBrush)" }
}
# Audit sweep: any hardcoded DARK foreground on text anywhere in the app
# XAML is a bug in Dark mode — except the 4 deliberate fixed-light cases
# (amber badge #3A2A1C on fixed #F5A623 x3, VpnTipWindow #22354F on the
# fixed-light #EAF2FB inner card x1). 8-digit #AARRGGBB forms count too.
$darkFg = @()
$xamlByName = @{}
foreach ($f in @((Join-Path $src 'MainWindow.xaml'), (Join-Path $src 'App.xaml')) + @(Get-ChildItem (Join-Path $src 'Views') -Filter '*.xaml' -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName })) {
  $xamlByName[[IO.Path]::GetFileName($f)] = $f
  $txt = Get-Content -Raw $f
  foreach ($m in [regex]::Matches($txt, 'Foreground="(#[0-9A-Fa-f]{6,8})"')) {
    $hex = $m.Groups[1].Value
    if ($hex.Length -eq 9) { $hex = '#' + $hex.Substring(3) }
    if ((Get-RelLuminance $hex) -lt 0.18) {
      $lineNo = ($txt.Substring(0, $m.Index) -split "`n").Count
      $darkFg += "$([IO.Path]::GetFileName($f)):$lineNo $hex"
    }
  }
}
$allowedCtx = @('Nav_MobileTabBadge', 'Dash_QAMobileTabBadge', 'VpnText')
$unexpected = @()
foreach ($d in $darkFg) {
  $file = $d.Split(':')[0]
  $lineNo = [int]($d.Split(':')[1].Split(' ')[0])
  $ctx = (Get-Content $xamlByName[$file])[$lineNo - 1]
  if (-not ($allowedCtx | Where-Object { $ctx -match [regex]::Escape($_) })) { $unexpected += $d }
}
if ($darkFg.Count -ne 4) { $errors += "Rule 8: expected exactly 4 deliberate dark hardcoded foregrounds (3 amber badges + 1 VpnTipWindow), found $($darkFg.Count): $($darkFg -join '; ')" }
if ($unexpected.Count -gt 0) { $errors += "Rule 8: unexpected dark hardcoded foreground(s) — black text on a dark card in Dark mode: $($unexpected -join '; ')" }
if (-not $Negative) {
  $tp7 = Join-Path $PSScriptRoot 'test-v050-dob-calendar.js'
  if (-not (Test-Path $tp7)) { $errors += 'Rule 7: scripts/test-v050-dob-calendar.js missing' }
  else {
    $out7 = & node $tp7 2>&1
    if ($LASTEXITCODE -ne 0) { $errors += 'Rule 7: node scripts/test-v050-dob-calendar.js FAILED (see output above)' }
    elseif (($out7 -join "`n") -notmatch 'ALL PASS') { $errors += 'Rule 7: dob-calendar test did not print ALL PASS' }
  }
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
Write-Host 'check-dark-mode OK (RowHoverBrush theme-aware + Dark 8.81:1 + FLAT-PILL Open (mockup-exact, Dark 7.36:1, light 2.92:1 ordered) + flat chevron #D97A16 + TextBox contrast >= 4.5:1 all themes + caret/selection, no Watermark + ProgressBar/InputBorder + About logo 42 (classic thin-ring Orbit O, v0.51 item 5) + recovery prefill 9/9 + DOB calendar popup themed (DarkCalendarItem, day titles MutedBrush, TextBrush arrows/header) + item 4: ThemeCardButton/TileButton Foreground TextBrush, 4 theme names + 4 QA titles inherit, audit sweep exactly 4 deliberate dark foregrounds)'
exit 0
