# HTML button-parity gate (v0.43 — Shoaib, 2026-12-01: live buttons do
# NOT match the HTML mockup; mockup-spec.md §1 is the authority).
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Base .btn: implicit Button MinHeight 42, Padding 14,11 (11px 14px),
#     FontSize AppFontSize, FontWeight ExtraBold 800, Template
#     ActionButtonTemplate.
#  2. ActionButtonTemplate (radius 10) + ActionButtonTemplateSm (radius 9):
#     shadow Depth 2 / Blur 6 / Direction 270 / Opacity 0.14 on the
#     BACKGROUND Border only, pressed translateY(1px) on the root Grid.
#     BLUR FIX: the shadowed Border (Bd) closes BEFORE the transparent
#     text Border — the ContentPresenter is never inside the effect.
#  3. FlatButtonTemplate (radius 10) + FlatButtonTemplateSm (radius 9):
#     NO DropShadowEffect anywhere (HTML .btn-light has no shadow).
#  4. TableOpenButton (v0.49 — his 08:43 EST order, FINAL: the v0.47
#     orange gradient is GONE; Open buttons are the mockup flat pills
#     again, exactly per .open-btn CSS, via the theme-aware OpenBtn*Brush
#     tokens (v0.44): MinHeight 28, Padding 12,4, FontSize 12, ExtraBold,
#     Background OpenBtnBgBrush, BorderBrush OpenBtnBorderBrush, Foreground
#     OpenBtnFgBrush, hover OpenBtnHoverBrush, template radius 8, NO shadow.
#  5. TableOpenSplitButton: BasedOn TableOpenButton, template radius
#     8, BorderThickness 1 — v0.45: the v0.43 JOINED split pill is
#     undone; the Open half is the standalone HTML .open-btn again.
#  6. TableOpenChevronButton (v0.49): BasedOn TableOpenButton, Width 28,
#     Padding 0, BorderThickness 1, template radius 8 — the SAME flat
#     pill as Open (Background OpenBtnBgBrush, BorderBrush
#     OpenBtnBorderBrush, Foreground OpenBtnFgBrush, hover
#     OpenBtnHoverBrush) — v0.45: a separate standalone button beside
#     Open (6px gap), not a joined right half.
#  7. .btn-sm styles: SmallPrimaryButton / SmallGreenButton /
#     SmallSecondaryButton — MinHeight 34, Padding 13,7, FontSize 12.5;
#     coloured ones use ActionButtonTemplateSm, the light one
#     FlatButtonTemplateSm.
#  8. QueueRetryButton: Visibility Collapsed by default, DataTriggers
#     Status Failed/Blocked -> Visible (the ONLY inline-style button
#     in the app now uses this shared style).
#  9. Usages: Dashboard row Open uses TableOpenSplitButton + chevron
#     TableOpenChevronButton (glyph #D97A16 static, SEPARATE — 6px gap
#     between the two buttons, v0.45 item 2); Manager row Open uses
#     TableOpenButton. No row Open button uses the PrimaryButton STYLE
#     any more (the v0.47 orange gradient comes from the Open styles
#     themselves, not the PrimaryButton style).
# 10. EyeButton style is GONE from App.xaml and unused in MainWindow.
# 11. SecondaryButton uses FlatButtonTemplate (no shadow — its own
#     v0.42 comment said "no shadow" while it inherited the shadowed
#     template).
#
# Negative test: run with -Negative to verify the script FAILS on the
# old pattern (TableOpenButton flattened back to the pale #FFF7E8 pill,
# shadow back on the text Border).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$app = Get-Content -Raw (Join-Path $src 'App.xaml')
$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')

if ($Negative) {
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
  # ActionButtonTemplate radius 10 -> 5 (only the FIRST CornerRadius="10"
  # after the template key — the Bd Border — so rule 2 must catch it).
  $app = $app -replace '(?s)(<ControlTemplate x:Key="ActionButtonTemplate".*?)CornerRadius="10"', '${1}CornerRadius="5"'
}

function Get-StyleBlock([string]$text, [string]$key) {
  return ([regex]::Match($text, "<Style x:Key=`"$key`"[\s\S]*?</Style>")).Value
}
function Get-TemplateBlock([string]$text, [string]$key) {
  return ([regex]::Match($text, "<ControlTemplate x:Key=`"$key`"[\s\S]*?</ControlTemplate>")).Value
}

# 1. Base .btn (implicit Button style).
$base = ([regex]::Match($app, '<Style TargetType="Button">[\s\S]*?</Style>')).Value
if ($base -eq '') { $errors += 'Implicit Button style not found in App.xaml' }
else {
  if ($base -notmatch 'MinHeight" Value="42"') { $errors += 'Rule 1: implicit Button MinHeight is not 42 (HTML .btn)' }
  if ($base -notmatch 'Padding" Value="14,11"') { $errors += 'Rule 1: implicit Button Padding is not 14,11 (HTML .btn 11px 14px)' }
  if ($base -notmatch 'FontWeight" Value="ExtraBold"') { $errors += 'Rule 1: implicit Button FontWeight is not ExtraBold 800 (HTML .btn)' }
  if ($base -notmatch 'Template" Value="\{StaticResource ActionButtonTemplate\}"') { $errors += 'Rule 1: implicit Button does not use ActionButtonTemplate (HTML .btn shadow + press)' }
}

# 2. Shadowed templates: radius + shadow + press + text outside the effect.
foreach ($pair in @(@('ActionButtonTemplate', '10'), @('ActionButtonTemplateSm', '9'))) {
  $tpl = Get-TemplateBlock $app $pair[0]
  if ($tpl -eq '') { $errors += "Rule 2: template $($pair[0]) missing" }
  else {
    if ($tpl -notmatch [regex]::Escape("x:Name=`"Bd`"") -or $tpl -notmatch "(?s)x:Name=`"Bd`"[^>]*CornerRadius=`"$($pair[1])`"") { $errors += "Rule 2: $($pair[0]) Bd Border radius is not $($pair[1])" }
    if ($tpl -notmatch 'DropShadowEffect ShadowDepth="2" BlurRadius="6" Direction="270"') { $errors += "Rule 2: $($pair[0]) has no HTML shadow (Depth 2, Blur 6, Direction 270)" }
    if ($tpl -notmatch '<TranslateTransform Y="1"/>') { $errors += "Rule 2: $($pair[0]) has no pressed translateY(1px)" }
    if ($tpl -notmatch '(?s)<Border x:Name="Bd"[^>]*>.*?<DropShadowEffect.*?</Border>\s*<Border Background="Transparent"[^>]*>\s*<ContentPresenter') {
      $errors += "Rule 2: $($pair[0]) BLUR FIX broken — the ContentPresenter must sit in the separate transparent Border AFTER the shadowed Bd Border closes"
    }
  }
}

# 3. Flat templates: no shadow anywhere.
foreach ($key in 'FlatButtonTemplate', 'FlatButtonTemplateSm') {
  $tpl = Get-TemplateBlock $app $key
  if ($tpl -eq '') { $errors += "Rule 3: template $key missing" }
  elseif ($tpl -match 'DropShadowEffect') { $errors += "Rule 3: $key must have NO DropShadowEffect (HTML .btn-light has no shadow)" }
}

# 4. TableOpenButton (v0.49 — mockup flat pill, his 08:43 EST order, FINAL).
$open = Get-StyleBlock $app 'TableOpenButton'
if ($open -eq '') { $errors += 'Rule 4: TableOpenButton style missing' }
else {
  foreach ($pin in @(
    @('MinHeight" Value="28"', 'MinHeight 28'), @('Padding" Value="12,4"', 'Padding 12,4'),
    @('FontSize" Value="12"', 'FontSize 12'), @('FontWeight" Value="ExtraBold"', 'ExtraBold 800'),
    @('Background" Value="{DynamicResource OpenBtnBgBrush}"', 'Background OpenBtnBgBrush (flat pill, v0.49)'), @('BorderBrush" Value="{DynamicResource OpenBtnBorderBrush}"', 'BorderBrush OpenBtnBorderBrush (flat pill, v0.49)'),
    @('Foreground" Value="{DynamicResource OpenBtnFgBrush}"', 'Foreground OpenBtnFgBrush (flat pill text, v0.49)'), @('CornerRadius="8"', 'template radius 8'),
    @('Background" Value="{DynamicResource OpenBtnHoverBrush}"', 'hover Background OpenBtnHoverBrush (flat pill, v0.49)')
  )) {
    if ($open -notmatch [regex]::Escape($pin[0])) { $errors += "Rule 4: TableOpenButton $($pin[1]) missing (v0.49 flat pill — the v0.47 orange gradient was reverted per his 08:43 EST order)" }
  }
  if ($open -match 'PrimaryGradientBrush|PrimaryHoverGradientBrush') { $errors += 'Rule 4: TableOpenButton must not use the v0.48 orange gradient (reverted per his 08:43 EST order)' }
  if ($open -match 'DropShadowEffect') { $errors += 'Rule 4: TableOpenButton template must have NO DropShadowEffect (mockup .open-btn is flat, v0.49)' }
}

# 5. Split left half (v0.45: standalone .open-btn — the v0.43 joined
#    pill is undone; see App.xaml TableOpenSplitButton comment).
$split = Get-StyleBlock $app 'TableOpenSplitButton'
if ($split -eq '') { $errors += 'Rule 5: TableOpenSplitButton style missing' }
else {
  if ($split -notmatch 'BasedOn="\{StaticResource TableOpenButton\}"') { $errors += 'Rule 5: TableOpenSplitButton must be BasedOn TableOpenButton' }
  if ($split -notmatch 'CornerRadius="8"') { $errors += 'Rule 5: TableOpenSplitButton template radius is not 8 (standalone .open-btn, v0.45)' }
  if ($split -match 'CornerRadius="8,0,0,8"') { $errors += 'Rule 5: TableOpenSplitButton still has the v0.43 joined radius 8,0,0,8 (v0.45: standalone)' }
  if ($split -notmatch 'BorderThickness" Value="1"') { $errors += 'Rule 5: TableOpenSplitButton BorderThickness is not 1 (standalone .open-btn, v0.45)' }
  if ($split -match 'BorderThickness" Value="1,1,0,1"') { $errors += 'Rule 5: TableOpenSplitButton still has the v0.43 shared middle border 1,1,0,1 (v0.45: standalone)' }
}

# 6. Split right half (chevron) — v0.45: standalone 28px button; v0.47: white button.
$chev = Get-StyleBlock $app 'TableOpenChevronButton'
if ($chev -eq '') { $errors += 'Rule 6: TableOpenChevronButton style missing' }
else {
  if ($chev -notmatch 'BasedOn="\{StaticResource TableOpenButton\}"') { $errors += 'Rule 6: TableOpenChevronButton must be BasedOn TableOpenButton' }
  if ($chev -notmatch 'Width" Value="28"') { $errors += 'Rule 6: TableOpenChevronButton Width is not 28 (standalone, v0.45)' }
  if ($chev -notmatch 'Padding" Value="0"') { $errors += 'Rule 6: TableOpenChevronButton Padding is not 0' }
  if ($chev -notmatch 'BorderThickness" Value="1"') { $errors += 'Rule 6: TableOpenChevronButton BorderThickness is not 1 (standalone, v0.45)' }
  if ($chev -notmatch 'CornerRadius="8"') { $errors += 'Rule 6: TableOpenChevronButton template radius is not 8 (standalone, v0.45)' }
  if ($chev -match 'CornerRadius="0,8,8,0"') { $errors += 'Rule 6: TableOpenChevronButton still has the v0.43 joined radius 0,8,8,0 (v0.45: standalone)' }
  if ($chev -notmatch 'Background" Value="\{DynamicResource OpenBtnBgBrush\}"') { $errors += 'Rule 6: TableOpenChevronButton Background is not OpenBtnBgBrush (same flat pill as Open, v0.49)' }
  if ($chev -notmatch 'BorderBrush" Value="\{DynamicResource OpenBtnBorderBrush\}"') { $errors += 'Rule 6: TableOpenChevronButton BorderBrush is not OpenBtnBorderBrush (v0.49)' }
  if ($chev -notmatch 'Foreground" Value="\{DynamicResource OpenBtnFgBrush\}"') { $errors += 'Rule 6: TableOpenChevronButton Foreground is not OpenBtnFgBrush (v0.49)' }
  if ($chev -notmatch 'Background" Value="\{DynamicResource OpenBtnHoverBrush\}"') { $errors += 'Rule 6: TableOpenChevronButton hover is not OpenBtnHoverBrush (v0.49)' }
}

# 7. .btn-sm styles.
foreach ($pair in @(@('SmallPrimaryButton', 'ActionButtonTemplateSm'), @('SmallGreenButton', 'ActionButtonTemplateSm'), @('SmallSecondaryButton', 'FlatButtonTemplateSm'))) {
  $st = Get-StyleBlock $app $pair[0]
  if ($st -eq '') { $errors += "Rule 7: style $($pair[0]) missing" }
  else {
    if ($st -notmatch 'MinHeight" Value="34"') { $errors += "Rule 7: $($pair[0]) MinHeight is not 34 (HTML .btn-sm)" }
    if ($st -notmatch 'Padding" Value="13,7"') { $errors += "Rule 7: $($pair[0]) Padding is not 13,7 (HTML .btn-sm 7px 13px)" }
    if ($st -notmatch 'FontSize" Value="12.5"') { $errors += "Rule 7: $($pair[0]) FontSize is not 12.5 (HTML .btn-sm)" }
    if ($st -notmatch [regex]::Escape("Template`" Value=`"{StaticResource $($pair[1])}`"")) { $errors += "Rule 7: $($pair[0]) does not use $($pair[1])" }
  }
}

# 8. QueueRetryButton.
$retry = Get-StyleBlock $app 'QueueRetryButton'
if ($retry -eq '') { $errors += 'Rule 8: QueueRetryButton style missing' }
else {
  if ($retry -notmatch 'Visibility" Value="Collapsed"') { $errors += 'Rule 8: QueueRetryButton must be Collapsed by default' }
  if ($retry -notmatch 'DataTrigger Binding="\{Binding Status\}" Value="Failed"') { $errors += 'Rule 8: QueueRetryButton has no Failed -> Visible trigger' }
  if ($retry -notmatch 'DataTrigger Binding="\{Binding Status\}" Value="Blocked"') { $errors += 'Rule 8: QueueRetryButton has no Blocked -> Visible trigger' }
}

# 9. Row Open usages.
if ($mw -notmatch 'Click="DashRowOpenBtn_Click"[^>]*Style="\{StaticResource TableOpenSplitButton\}"' -and $mw -notmatch 'Style="\{StaticResource TableOpenSplitButton\}" Click="DashRowOpenBtn_Click"') {
  $errors += 'Rule 9: Dashboard row Open must use TableOpenSplitButton (flat pill Open, not the PrimaryButton style)'
}
if ($mw -notmatch 'Style="\{StaticResource TableOpenChevronButton\}" Click="DashRowMenuBtn_Click"') {
  $errors += 'Rule 9: Dashboard chevron must use TableOpenChevronButton'
}
$chevLine = ([regex]::Match($mw, '<Button[^>]*Style="\{StaticResource TableOpenChevronButton\}"[^>]*>.*?</Button>')).Value
if ($chevLine -eq '' -or $chevLine -notmatch 'Fill="#D97A16"') { $errors += 'Rule 9: Dashboard chevron glyph must be Fill="#D97A16" (static dark orange — the theme brush #F5B74B washes out on the white chevron in Dark, v0.47)' }
if ($chevLine -notmatch 'Margin="6,0,0,0"') { $errors += 'Rule 9: Dashboard chevron must be separated from Open by a 6px gap (v0.45 item 2 — the v0.43 joined pill is undone)' }
if ($mw -notmatch 'Style="\{StaticResource TableOpenSplitButton\}" Click="MgrRowOpenBtn_Click"') {
  $errors += 'Rule 9: Manager row Open must use TableOpenSplitButton (flat pill Open — v0.49 item 1: the Manager grid keeps the same split + chevron as Dashboard)'
}
if ($mw -notmatch 'Style="\{StaticResource TableOpenChevronButton\}" Click="MgrRowMenuBtn_Click"') {
  $errors += 'Rule 9: Manager chevron must use TableOpenChevronButton (v0.48 item 2)'
}
if ($mw -match 'Click="DashRowOpenBtn_Click"[^>]*Style="\{StaticResource PrimaryButton\}"' -or $mw -match 'Click="MgrRowOpenBtn_Click"[^>]*Style="\{StaticResource PrimaryButton\}"') {
  $errors += 'Rule 9: a row Open button still uses the PrimaryButton style (must be the TableOpen* styles)'
}

# 10. EyeButton gone.
if ($app -match 'x:Key="EyeButton"') { $errors += 'Rule 10: EyeButton style still exists in App.xaml (dead since v0.43 — 0 uses)' }
if ($mw -match 'Style="\{StaticResource EyeButton\}"') { $errors += 'Rule 10: MainWindow still uses the EyeButton style' }

# 11. SecondaryButton is flat (no shadow).
$sec = Get-StyleBlock $app 'SecondaryButton'
if ($sec -eq '') { $errors += 'Rule 11: SecondaryButton style missing' }
elseif ($sec -notmatch 'Template" Value="\{StaticResource FlatButtonTemplate\}"') { $errors += 'Rule 11: SecondaryButton must use FlatButtonTemplate (HTML .btn-light has no shadow)' }

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-buttons-html-parity NEGATIVE TEST FAILED: script passed on the old pattern'; exit 1 }
  Write-Host "check-buttons-html-parity negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-buttons-html-parity FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-buttons-html-parity OK (base .btn 42/14,11/800 + shadow-on-background-only + flat templates + FLAT-PILL Open buttons (OpenBtn*Brush #FFF7E8/#F3D9AE/#D97A16, hover #FDF0D5, v0.49 — mockup-exact, gradient reverted per his 08:43 EST order) + flat chevron (same pill) + split standalone (radius 8 + 28px chevron, 6px gap, v0.45) + .btn-sm 34/13,7/12.5 + QueueRetryButton triggers + row Open usages + EyeButton gone + SecondaryButton flat)'
exit 0
