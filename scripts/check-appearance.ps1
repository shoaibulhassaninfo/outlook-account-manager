# Appearance system gate (v0.18 Item 8).
#
# Shoaib (2026-11-29): Settings mein 3-4 themes/styles + font family/size,
# poori app par laagu, choice save ho, restart par laagu ho (behtar: live).
# Design: ThemeService mutates the SHARED SolidColorBrush instances in
# App.xaml (StaticResource resolves to the same object at parse time, so
# changing .Color re-renders everything live — no dictionary swap, no
# restart) + the two gradient stops; FontService swaps the DynamicResource
# AppFontFamily/AppFontSize values. LightBlue = the approved 0.17 design,
# byte-identical, and the default.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Exactly 4 palettes (LightBlue/Dark/Green/Amber) in ThemeService.cs,
#     identical key sets, NO duplicate key inside a palette (a second
#     copy silently wins in an index initializer — the 2026-11-29
#     round-3 edit duplicated Note/Pill keys in all four palettes).
#  2. LightBlue == App.xaml exactly: every palette brush resolves to the
#     same hex as App.xaml (Color tokens -> SolidColorBrushes, gradient
#     stops by offset), and every App.xaml brush (except the fixed brand
#     YellowBrush #FFC83D) is covered by the LightBlue palette.
#  3. No theme-role inline hex in the 6 XAML files outside the allowlist:
#     allowed are Color-token definitions, GradientStops, and the fixed
#     colours #FFFFFF (white on coloured), #F5A623/#BFD3EC/#33F5A623
#     (v0.18 Item 9 Accent nav), translucent overlays, shadow #38000000,
#     close-hover red #E81123, input hover border #94A3B8, glow #16A34A,
#     brand yellow #FFC83D, scrollbar thumb #B9C9DE (a fixed mid-tone
#     that reads on light and dark alike).
#  4. Settings UI: General tab has SetTheme (4 items, Tag = LightBlue/
#     Dark/Green/Amber), SetFontFamily (Segoe UI/Calibri/Verdana),
#     SetFontSize (Normal/Large), all wired to AppearanceCombo_Changed;
#     load matches theme by Tag via ThemeService.NormalizeKey (old saved
#     names "Outlook Automation (Light)" / "Command Workspace" map to
#     LightBlue); save stores the Tag + the font values.
#  5. Base styles in App.xaml + the MainWindow/BrowserWindow/UpdateWindow
#     roots use DynamicResource AppFontFamily/AppFontSize (a Window-level
#     FontFamily alone would NOT work — the base styles set fonts
#     explicitly, and style setters beat inheritance).
#  6. App.xaml.cs OnStartup applies the saved theme + fonts before the
#     main window shows (first paint already themed).
#  7. The 4 new i18n keys (Set_AppearanceTitle/Set_FontFamily/
#     Set_FontSize/Set_AppearanceNote) exist in all 4 languages.
#  8. ThemeService.NormalizeKey maps the old theme names to LightBlue,
#     and FontService offers Segoe UI/Calibri/Verdana + Normal/Large.
#
# Negative test: run with -Negative to verify the script FAILS on the
# old patterns (a palette key dropped, a LightBlue value changed, a
# hardcoded hex back in MainWindow, a theme item removed).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$themeCs = Get-Content -Raw (Join-Path $src 'Services/ThemeService.cs')
$fontCs = Get-Content -Raw (Join-Path $src 'Services/FontService.cs')
$app = Get-Content -Raw (Join-Path $src 'App.xaml')
$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$mwCs = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')
$appCs = Get-Content -Raw (Join-Path $src 'App.xaml.cs')

if ($Negative) {
  # Rule 1: drop a Dark key. Rule 2: change a LightBlue value.
  # Rule 3: hardcoded hex back in MainWindow. Rule 4: drop the Dark item.
  $themeCs = $themeCs -replace '\["GreenLightBrush"\] = "#34C759",', ''
  $themeCs = $themeCs -replace '\["BgBrush"\] = "#EAF2FB", \[', '["BgBrush"] = "#FFFFFF", ['
  $mw = $mw -replace 'Foreground="\{StaticResource MutedBrush\}" TextWrapping="Wrap" Margin="0,0,0,0"', 'Foreground="#5B6B84" TextWrapping="Wrap" Margin="0,0,0,0"'
  $mw = $mw -replace '<ComboBoxItem Content="Dark" Tag="Dark"/>', ''
}

# ---- Rule 1: parse the 4 palettes ----
$palettes = @{}
$current = $null
foreach ($line in ($themeCs -split "`n")) {
  if ($line -match '\["(LightBlue|Dark|Green|Amber)"\] = new\(\)') { $current = $Matches[1]; $palettes[$current] = @{}; continue }
  if ($null -ne $current) {
    foreach ($m in [regex]::Matches($line, '\["([A-Za-z0-9:]+)"\] = "(#[0-9A-Fa-f]{6,8})"')) {
      $k = $m.Groups[1].Value
      if ($palettes[$current].ContainsKey($k)) { $errors += "Rule 1: palette $current has duplicate key $k" }
      else { $palettes[$current][$k] = $m.Groups[2].Value.ToUpper() }
    }
  }
}
foreach ($name in @('LightBlue','Dark','Green','Amber')) {
  if (-not $palettes.ContainsKey($name)) { $errors += "Rule 1: palette $name missing from ThemeService.cs" }
}
if ($palettes.Count -eq 4) {
  $ref = $palettes['LightBlue'].Keys | Sort-Object
  foreach ($name in @('Dark','Green','Amber')) {
    $diff = Compare-Object $ref ($palettes[$name].Keys | Sort-Object)
    if ($diff) { $errors += "Rule 1: palette $name key set differs from LightBlue ($($diff.Count) differences)" }
  }
  if ($palettes['LightBlue'].Count -lt 60) { $errors += "Rule 1: LightBlue palette suspiciously small ($($palettes['LightBlue'].Count) keys)" }
}

# ---- Rule 2: LightBlue == App.xaml ----
$tokens = @{}
foreach ($m in [regex]::Matches($app, '<Color x:Key="([A-Za-z]+)">(#[0-9A-Fa-f]{6,8})</Color>')) {
  $tokens[$m.Groups[1].Value] = $m.Groups[2].Value.ToUpper()
}
$appBrushes = @{}
foreach ($m in [regex]::Matches($app, '<SolidColorBrush x:Key="([A-Za-z]+Brush)" Color="(\{StaticResource ([A-Za-z]+)\}|(#[0-9A-Fa-f]{6}))"/>')) {
  $key = $m.Groups[1].Value
  if ($m.Groups[3].Value) {
    if ($tokens.ContainsKey($m.Groups[3].Value)) { $appBrushes[$key] = $tokens[$m.Groups[3].Value] }
    else { $errors += "Rule 2: App.xaml brush $key references unknown token $($m.Groups[3].Value)" }
  } else { $appBrushes[$key] = $m.Groups[4].Value.ToUpper() }
}
# Gradients: HeaderGradient (3 stops) + BannerGradient (2 stops), by offset order.
foreach ($g in @('HeaderGradient','BannerGradient')) {
  $start = $app.IndexOf("<LinearGradientBrush x:Key=`"$g`"")
  if ($start -lt 0) { $errors += "Rule 2: gradient $g not found in App.xaml"; continue }
  $end = $app.IndexOf('</LinearGradientBrush>', $start)
  $seg = $app.Substring($start, $end - $start)
  $stops = [regex]::Matches($seg, '<GradientStop Color="(#[0-9A-Fa-f]{6})" Offset="([\d.]+)"/>') | Sort-Object { [double]$_.Groups[2].Value }
  $i = 0
  foreach ($s in $stops) { $appBrushes["${g}:$i"] = $s.Groups[1].Value.ToUpper(); $i++ }
}
if ($palettes.ContainsKey('LightBlue')) {
  foreach ($k in $palettes['LightBlue'].Keys) {
    if (-not $appBrushes.ContainsKey($k)) { $errors += "Rule 2: palette key $k has no brush/gradient in App.xaml" }
    elseif ($appBrushes[$k] -ne $palettes['LightBlue'][$k]) {
      $errors += "Rule 2: LightBlue $k = $($palettes['LightBlue'][$k]) but App.xaml has $($appBrushes[$k])"
    }
  }
  foreach ($k in $appBrushes.Keys) {
    if ($k -eq 'YellowBrush') { continue }  # fixed brand yellow, by design not themed
    if (-not $palettes['LightBlue'].ContainsKey($k)) { $errors += "Rule 2: App.xaml brush $k is not covered by the LightBlue palette (theme would leave it blue)" }
  }
}

# ---- Rule 3: no theme-role inline hex in XAML ----
$allowedHex = @('#FFFFFF','#F5A623','#BFD3EC','#33F5A623','#1AFFFFFF','#24FFFFFF','#33FFFFFF','#40FFFFFF','#66FFFFFF','#BFFFFFFF','#CCFFFFFF','#38000000','#E81123','#94A3B8','#16A34A','#FFC83D','#B9C9DE')
$xamlFiles = @('App.xaml','MainWindow.xaml','Views/BrowserWindow.xaml','Views/UpdateWindow.xaml','Views/AppToast.xaml','Views/AppDialog.xaml')
foreach ($f in $xamlFiles) {
  $text = Get-Content -Raw (Join-Path $src $f)
  $text = [regex]::Replace($text, '<!--.*?-->', '', [System.Text.RegularExpressions.RegexOptions]::Singleline)
  $lines = $text -split "`n"
  for ($i = 0; $i -lt $lines.Count; $i++) {
    foreach ($m in [regex]::Matches($lines[$i], '#[0-9A-Fa-f]{6}\b|#[0-9A-Fa-f]{8}\b')) {
      $hex = $m.Value.ToUpper()
      if ($lines[$i] -match '<Color x:Key=') { continue }          # token definition (the source)
      if ($lines[$i] -match 'GradientStop') { continue }            # gradient stop (the source)
      if ($allowedHex -contains $hex) { continue }
      $errors += "Rule 3: ${f}:$($i+1) hardcoded theme hex $hex — use a brush reference: $($lines[$i].Trim())"
    }
  }
}

# ---- Rule 4: Settings UI ----
$generalStart = $mw.IndexOf('Set_AppearanceTitle')
if ($generalStart -lt 0) { $errors += 'Rule 4: Appearance section (Set_AppearanceTitle) not found in MainWindow.xaml' }
else {
  foreach ($item in @('<ComboBoxItem Content="Light Blue" Tag="LightBlue"','<ComboBoxItem Content="Dark" Tag="Dark"','<ComboBoxItem Content="Green / Teal" Tag="Green"','<ComboBoxItem Content="Amber / Warm" Tag="Amber"')) {
    if ($mw -notmatch [regex]::Escape($item)) { $errors += "Rule 4: SetTheme is missing item $item" }
  }
  if ($mw -notmatch 'x:Name="SetTheme" SelectionChanged="AppearanceCombo_Changed"') { $errors += 'Rule 4: SetTheme is not wired to AppearanceCombo_Changed' }
  if ($mw -notmatch 'x:Name="SetFontFamily" SelectionChanged="AppearanceCombo_Changed"') { $errors += 'Rule 4: SetFontFamily is not wired to AppearanceCombo_Changed' }
  if ($mw -notmatch 'x:Name="SetFontSize" SelectionChanged="AppearanceCombo_Changed"') { $errors += 'Rule 4: SetFontSize is not wired to AppearanceCombo_Changed' }
  foreach ($fam in @('Segoe UI','Calibri','Verdana')) {
    if ($mw -notmatch [regex]::Escape("<ComboBoxItem Content=`"$fam`"")) { $errors += "Rule 4: SetFontFamily is missing $fam" }
  }
  foreach ($sz in @('Normal','Large')) {
    if ($mw -notmatch [regex]::Escape("<ComboBoxItem Content=`"$sz`"")) { $errors += "Rule 4: SetFontSize is missing $sz" }
  }
}
if ($mw -match 'x:Name="SetTheme"><ComboBoxItem Content="Outlook Automation \(Light\)"') {
  $errors += 'Rule 4: old single-item SetTheme (Outlook Automation (Light)) still present — it moved to the Appearance section'
}
if ($mwCs -notmatch 'ThemeService\.NormalizeKey\(s\.Theme\)') { $errors += 'Rule 4: theme load does not match by Tag via ThemeService.NormalizeKey' }
if ($mwCs -notmatch '\(SetTheme\.SelectedItem as ComboBoxItem\)\?\.Tag as string') { $errors += 'Rule 4: theme save does not store the ComboBoxItem Tag' }
if ($mwCs -notmatch 'st\.FontFamily = FontService\.NormalizeFamily\(ComboText\(SetFontFamily\)\)') { $errors += 'Rule 4: font family is not saved' }
if ($mwCs -notmatch 'st\.FontSize = FontService\.NormalizeSize\(ComboText\(SetFontSize\)\)') { $errors += 'Rule 4: font size is not saved' }
if ($mwCs -notmatch 'void AppearanceCombo_Changed') { $errors += 'Rule 4: AppearanceCombo_Changed handler missing' }
if ($mwCs -notmatch 'ThemeService\.Apply\(theme\)') { $errors += 'Rule 4: AppearanceCombo_Changed does not call ThemeService.Apply' }
if ($mwCs -notmatch 'FontService\.Apply\(ComboText\(SetFontFamily\), ComboText\(SetFontSize\)\)') { $errors += 'Rule 4: AppearanceCombo_Changed does not call FontService.Apply' }

# ---- Rule 5: DynamicResource fonts in base styles + window roots ----
# (Setters carry them as Value="{DynamicResource ...}", not as an
# attribute on the element — match the Value form.)
if ($app -notmatch 'Value="\{DynamicResource AppFontFamily\}"') { $errors += 'Rule 5: App.xaml base styles do not use DynamicResource AppFontFamily' }
if ($app -notmatch 'Value="\{DynamicResource AppFontSize\}"') { $errors += 'Rule 5: App.xaml base styles do not use DynamicResource AppFontSize' }
$mwRoot = $mw.Substring(0, [Math]::Min(3000, $mw.Length))
if ($mwRoot -notmatch 'FontFamily="\{DynamicResource AppFontFamily\}"') { $errors += 'Rule 5: MainWindow root does not use DynamicResource AppFontFamily' }
if ($mwRoot -notmatch 'FontSize="\{DynamicResource AppFontSize\}"') { $errors += 'Rule 5: MainWindow root does not use DynamicResource AppFontSize' }
$bw = Get-Content -Raw (Join-Path $src 'Views/BrowserWindow.xaml')
if ($bw -notmatch 'FontFamily="\{DynamicResource AppFontFamily\}"') { $errors += 'Rule 5: BrowserWindow root does not use DynamicResource AppFontFamily' }
$uw = Get-Content -Raw (Join-Path $src 'Views/UpdateWindow.xaml')
if ($uw -notmatch 'FontFamily="\{DynamicResource AppFontFamily\}"') { $errors += 'Rule 5: UpdateWindow root does not use DynamicResource AppFontFamily' }

# ---- Rule 6: OnStartup applies theme + fonts ----
if ($appCs -notmatch 'ThemeService\.Apply\(settings\.Current\.Theme\)') { $errors += 'Rule 6: App.xaml.cs OnStartup does not apply the saved theme' }
if ($appCs -notmatch 'FontService\.Apply\(settings\.Current\.FontFamily, settings\.Current\.FontSize\)') { $errors += 'Rule 6: App.xaml.cs OnStartup does not apply the saved fonts' }

# ---- Rule 7: i18n keys in all 4 languages ----
foreach ($lang in @('en','ur','bn','es')) {
  $strings = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
  foreach ($k in @('Set_AppearanceTitle','Set_FontFamily','Set_FontSize','Set_AppearanceNote')) {
    if ($strings -notmatch [regex]::Escape("x:Key=`"$k`"")) { $errors += "Rule 7: Strings.$lang.xaml is missing $k" }
  }
}

# ---- Rule 8: normalizers cover the old names ----
if ($themeCs -notmatch 'Outlook Automation \(Light\)') { $errors += 'Rule 8: ThemeService.NormalizeKey does not mention the old "Outlook Automation (Light)" name' }
if ($themeCs -notmatch 'Command Workspace') { $errors += 'Rule 8: ThemeService.NormalizeKey does not mention the old "Command Workspace" name' }
if ($fontCs -notmatch '"Segoe UI"' -or $fontCs -notmatch '"Calibri"' -or $fontCs -notmatch '"Verdana"') { $errors += 'Rule 8: FontService does not offer Segoe UI/Calibri/Verdana' }
if ($fontCs -notmatch '"Normal"' -or $fontCs -notmatch '"Large"') { $errors += 'Rule 8: FontService does not offer Normal/Large sizes' }

if ($errors.Count -gt 0) {
  Write-Host "check-appearance FAILED ($($errors.Count) errors):"
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-appearance OK'
