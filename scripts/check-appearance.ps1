# Appearance system gate (v0.18 Item 8).
#
# Shoaib (2026-11-29): Settings mein 3-4 themes/styles + font family/size,
# poori app par laagu, choice save ho, restart par laagu ho (behtar: live).
# Design: ThemeService REPLACES the resource entries in App.xaml
# with fresh brushes (v0.25 — the 0.18 design mutated the SHARED
# SolidColorBrush instances' .Color, but WPF freezes those once the
# styles/templates that reference them are sealed, so the first theme
# change threw InvalidOperationException on every theme). XAML
# references the palette brushes/gradients with {DynamicResource}
# (the same live mechanism FontService uses for fonts), so a replaced
# entry re-resolves everywhere at once — no dictionary swap, no
# restart. FontService swaps the DynamicResource AppFontFamily/
# AppFontSize values. v0.31: Amber = the approved clean-mockup design
# and the DEFAULT (App.xaml parse-time defaults are Amber); LightBlue
# = the approved 0.17 design, UNCHANGED, for users who pick it.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Exactly 4 palettes (LightBlue/Dark/Green/Amber) in ThemeService.cs,
#     identical key sets, NO duplicate key inside a palette (a second
#     copy silently wins in an index initializer — the 2026-11-29
#     round-3 edit duplicated Note/Pill keys in all four palettes).
#  2. Amber == App.xaml exactly (v0.31 default): every Amber palette
#     brush resolves to the same hex as App.xaml (Color tokens ->
#     SolidColorBrushes, gradient stops by offset), and every App.xaml
#     brush (except the fixed brand YellowBrush #FFC83D) is covered by
#     the Amber palette. LightBlue is NOT compared to App.xaml anymore
#     (it is a non-default theme now, kept byte-identical to 0.17).
#  3. No theme-role inline hex in the 6 XAML files outside the allowlist:
#     allowed are Color-token definitions, GradientStops, and the fixed
#     colours #FFFFFF (white on coloured), #F5A623/#BFD3EC/#33F5A623
#     (v0.18 Item 9 Accent nav), translucent overlays, shadow #38000000,
#     close-hover red #E81123, input hover border #94A3B8, glow #16A34A,
#     brand yellow #FFC83D, scrollbar thumb #B9C9DE (a fixed mid-tone
#     that reads on light and dark alike).
#     v0.43 (HTML 100% match — Shoaib, 2026-12-01): the HTML mockup's
#     FIXED colours, theme-independent by design (same rule as the
#     brand logos + gradient hexes): .open-btn #FFF7E8/#F3D9AE/#D97A16
#     + hover #FDF0D5, nav inactive text #D9C8B2, .tb-btn text #FFF3E2,
#     table row hover #FFFBF2, .ready-pill bg/border #29FFFFFF/#4DFFFFFF,
#     logo-mark border #59FFFFFF, .soon-badge text #3A2A1C, active
#     subtab text #FFF4E2, .win-controls text #FFE9CF + close hover
#     #C0392B.
#     v0.42: the NAV ICON BLOCK in MainWindow.xaml is exempt — the 11
#     icons carry FIXED multi-colour hex fills by design (Shoaib's
#     multi-colour pick, 2026-12-01: the icons never change with the
#     theme, same rule as the brand logos). The exemption is scoped
#     to Fill="#..." inside the NavDashboard..NavSettings button
#     range only — a hardcoded hex anywhere else still fails.
#  4. Settings UI: Appearance is its own subtab now (General /
#     Browser / Appearance / Export / About — the HTML mockup's
#     order, with Export kept), theme is 4 cards (Tag = LightBlue/
#     Dark/Green/Amber, ThemeCard_Click + RefreshThemeCards, load
#     via ThemeService.NormalizeKey, save stores _selectedTheme),
#     SetFontFamily (Nunito only, v0.43 — Segoe UI/Calibri/Verdana
#     removed) + SetFontSize (Compact/Default/Large) still wired
#     to AppearanceCombo_Changed;
#     "Open Browser Options" button lives in the Browser tab.
#  5. Base styles in App.xaml + the MainWindow/BrowserWindow/UpdateWindow
#     roots use DynamicResource AppFontFamily/AppFontSize (a Window-level
#     FontFamily alone would NOT work — the base styles set fonts
#     explicitly, and style setters beat inheritance).
#  6. App.xaml.cs OnStartup applies the saved theme + fonts before the
#     main window shows (first paint already themed).
#  7. The appearance i18n keys exist in all 4 languages
#     (Set_AppearanceTitle/Set_FontFamily/Set_FontSize/
#     Set_AppearanceNote + the v0.32 Appearance-tab + theme-card
#     keys Set_TabAppearance + Set_ThemeDesc*).
#  8. ThemeService.NormalizeKey maps the old theme names to LightBlue,
#     and FontService offers Nunito ONLY (bundled pack URI, v0.43 —
#     Segoe UI/Calibri/Verdana removed) + Compact/Default/Large
#     (v0.42 renames Normal to Default).
#  9. v0.25: Apply NEVER mutates a looked-up brush — no `.Color =` and
#     no SetValue in ThemeService.cs (a frozen Freezable throws
#     InvalidOperationException on either; that was the 0.24 crash).
# 10. v0.25: Apply REPLACES each resource entry (brushes with a fresh
#     SolidColorBrush, gradients with a fresh LinearGradientBrush),
#     and NO XAML file references a palette brush/gradient with
#     {StaticResource} (all live refs are {DynamicResource}; the only
#     StaticResource brush left is the fixed brand YellowBrush).
#
# Negative test: run with -Negative to verify the script FAILS on the
# old patterns (a palette key dropped, a LightBlue value changed, a
# hardcoded hex back in MainWindow, a theme item removed, a brush
# .Color assignment, a StaticResource brush reference).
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
  # Rule 3: hardcoded hex back in MainWindow. Rule 4: drop a theme card.
  # Rule 9: a brush .Color assignment (the 0.18 mutate design).
  # Rule 10: a StaticResource brush reference back in MainWindow.
  $themeCs = $themeCs -replace '\["GreenLightBrush"\] = "#34C759",', ''
  $themeCs = $themeCs -replace '\["BgBrush"\] = "#F6F0E4", \[', '["BgBrush"] = "#FFFFFF", ['
  $mw = $mw -replace 'Foreground="\{DynamicResource MutedBrush\}" TextWrapping="Wrap" Margin="0,0,0,0"', 'Foreground="#5B6B84" TextWrapping="Wrap" Margin="0,0,0,0"'
  $mw = $mw -replace 'x:Name="ThemeCardDark"', 'x:Name="ThemeCardDark_REMOVED"'
  $themeCs += "`n    // NEGATIVE probe`n    brush.Color = color;`n"
  $mw = $mw -replace 'Background="\{DynamicResource CardBrush\}"', 'Background="{StaticResource CardBrush}"'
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

# ---- Rule 2: Amber == App.xaml (v0.31 default) ----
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
if ($palettes.ContainsKey('Amber')) {
  foreach ($k in $palettes['Amber'].Keys) {
    if (-not $appBrushes.ContainsKey($k)) { $errors += "Rule 2: palette key $k has no brush/gradient in App.xaml" }
    elseif ($appBrushes[$k] -ne $palettes['Amber'][$k]) {
      $errors += "Rule 2: Amber $k = $($palettes['Amber'][$k]) but App.xaml has $($appBrushes[$k])"
    }
  }
  foreach ($k in $appBrushes.Keys) {
    if ($k -eq 'YellowBrush') { continue }  # fixed brand yellow, by design not themed
    if (-not $palettes['Amber'].ContainsKey($k)) { $errors += "Rule 2: App.xaml brush $k is not covered by the Amber palette (theme would leave it blue)" }
  }
}

# ---- Rule 3: no theme-role inline hex in XAML ----
# v0.29 (Item 4): '#14FFFFFF' is the sidebar bottom card's
# translucent-white background (8% white over the navy sidebar),
# same fixed-translucency family as the already-allowed
# '#1AFFFFFF' (its version pill) and '#24FFFFFF' (its border) —
# not a theme-role colour, so it belongs on this list.
$allowedHex = @('#FFFFFF','#F5A623','#BFD3EC','#33F5A623','#14FFFFFF','#1AFFFFFF','#24FFFFFF','#33FFFFFF','#40FFFFFF','#66FFFFFF','#BFFFFFFF','#CCFFFFFF','#38000000','#E81123','#94A3B8','#16A34A','#FFC83D','#B9C9DE','#CBB99F','#4ADE80','#F3E7D3','#A68F73','#FFF7E8','#F3D9AE','#D97A16','#FDF0D5','#D9C8B2','#FFF3E2','#FFFBF2','#59FFFFFF','#29FFFFFF','#4DFFFFFF','#3A2A1C','#FFF4E2','#FFE9CF','#C0392B','#B34F0C','#FFFBF1')
# v0.32: the last four are the HTML mockup's sidebar license-card
# palette (label tan / active green / device cream / dim tan) —
# fixed light-on-dark colours, readable on every theme's dark
# sidebar, like the translucent whites above.
# v0.47: the last two are the redesigned Open button's fixed values —
# #B34F0C (orange-gradient end / Open border) and #FFFBF1 (white
# chevron hover tint). The Open button is deliberately identical in
# every theme (same as the PrimaryButton gradient), so these are
# fixed design values, not theme-role colours.
$xamlFiles = @('App.xaml','MainWindow.xaml','Views/BrowserWindow.xaml','Views/UpdateWindow.xaml','Views/AppToast.xaml','Views/AppDialog.xaml')
foreach ($f in $xamlFiles) {
  $text = Get-Content -Raw (Join-Path $src $f)
  $text = [regex]::Replace($text, '<!--.*?-->', '', [System.Text.RegularExpressions.RegexOptions]::Singleline)
  # v0.42: nav-icon range in MainWindow.xaml (NavDashboard button ..
  # NavSettings button close) — fixed multi-colour Fill hexes only.
  $navStart = -1; $navEnd = -1
  if ($f -eq 'MainWindow.xaml') {
    $navStart = $text.IndexOf('x:Name="NavDashboard"')
    $ns = $text.IndexOf('x:Name="NavSettings"')
    if ($navStart -ge 0 -and $ns -gt $navStart) { $navEnd = $text.IndexOf('</Button>', $ns) }
  }
  $lines = $text -split "`n"
  $off = 0
  for ($i = 0; $i -lt $lines.Count; $i++) {
    $lineStart = $off; $off += $lines[$i].Length + 1
    foreach ($m in [regex]::Matches($lines[$i], '#[0-9A-Fa-f]{6}\b|#[0-9A-Fa-f]{8}\b')) {
      $hex = $m.Value.ToUpper()
      if ($lines[$i] -match '<Color x:Key=') { continue }          # token definition (the source)
      if ($lines[$i] -match 'GradientStop') { continue }            # gradient stop (the source)
      if ($allowedHex -contains $hex) { continue }
      if ($navStart -ge 0 -and ($lineStart + $m.Index) -ge $navStart -and ($lineStart + $m.Index) -le $navEnd -and $lines[$i] -match 'Fill="#') { continue }  # v0.42 fixed multi-colour nav icon fill
      $errors += "Rule 3: ${f}:$($i+1) hardcoded theme hex $hex — use a brush reference: $($lines[$i].Trim())"
    }
  }
}

# ---- Rule 4: Settings UI (v0.32: Appearance is its own subtab, theme is 4 cards) ----
$generalStart = $mw.IndexOf('Set_AppearanceTitle')
if ($generalStart -lt 0) { $errors += 'Rule 4: Appearance section (Set_AppearanceTitle) not found in MainWindow.xaml' }
# Appearance is its own subtab (5 pills: General / Browser / Appearance / Export / About).
if ($mw -notmatch 'x:Name="SettingsTabAppearance"') { $errors += 'Rule 4: SettingsTabAppearance grid missing — Appearance must be its own subtab (v0.32 fix)' }
if ($mw -notmatch 'x:Name="SetTabAppearanceBtn" Tag="2"') { $errors += 'Rule 4: SetTabAppearanceBtn (Tag 2) missing — the subtab strip must have 5 pills (v0.32 fix)' }
if ($mw -notmatch '<UniformGrid Rows="1" Columns="5">') { $errors += 'Rule 4: Settings subtab strip must be UniformGrid 1x5 for the 5 pills (v0.32 fix)' }
# Theme is 4 cards, not a combo.
if ($mw -match 'x:Name="SetTheme"') { $errors += 'Rule 4: SetTheme combo must be GONE — the theme picker is 4 cards now (v0.32 fix)' }
foreach ($card in @('ThemeCardLightBlue', 'ThemeCardDark', 'ThemeCardGreen', 'ThemeCardAmber')) {
  if ($mw -notmatch [regex]::Escape("x:Name=`"$card`"")) { $errors += "Rule 4: theme card $card missing (v0.32 fix)" }
}
foreach ($tag in @('LightBlue', 'Dark', 'Green', 'Amber')) {
  if ($mw -notmatch [regex]::Escape("Tag=`"$tag`"")) { $errors += "Rule 4: no theme card carries Tag $tag (v0.32 fix)" }
}
if (([regex]::Matches($mw, 'Click="ThemeCard_Click"')).Count -ne 4) { $errors += 'Rule 4: all 4 theme cards must use Click="ThemeCard_Click" (v0.32 fix)' }
if (([regex]::Matches($mw, 'Style="\{StaticResource ThemeCardButton\}"')).Count -ne 4) { $errors += 'Rule 4: all 4 theme cards must use the ThemeCardButton style (v0.32 fix)' }
foreach ($d in @('Set_ThemeDescLightBlue', 'Set_ThemeDescDark', 'Set_ThemeDescGreen', 'Set_ThemeDescAmber')) {
  if ($mw -notmatch [regex]::Escape("Text=`"{DynamicResource $d}`"")) { $errors += "Rule 4: theme card is missing its description $d (v0.32 fix)" }
}
# Fonts still live in the Appearance tab, wired to AppearanceCombo_Changed.
if ($mw -notmatch 'x:Name="SetFontFamily" SelectionChanged="AppearanceCombo_Changed"') { $errors += 'Rule 4: SetFontFamily is not wired to AppearanceCombo_Changed' }
if ($mw -notmatch 'x:Name="SetFontSize" SelectionChanged="AppearanceCombo_Changed"') { $errors += 'Rule 4: SetFontSize is not wired to AppearanceCombo_Changed' }
foreach ($fam in @('Nunito')) {
  if ($mw -notmatch [regex]::Escape("<ComboBoxItem Content=`"$fam`"")) { $errors += "Rule 4: SetFontFamily is missing $fam (v0.43 — Nunito only)" }
}
if (([regex]::Matches($mw, '<ComboBox x:Name="SetFontFamily"[\s\S]*?</ComboBox>')).Count -ne 1 -or ([regex]::Match($mw, '<ComboBox x:Name="SetFontFamily"[\s\S]*?</ComboBox>').Value -split '<ComboBoxItem').Count -ne 2) { $errors += 'Rule 4: SetFontFamily must offer exactly one font (Nunito, v0.43)' }
foreach ($sz in @('Compact', 'Default', 'Large')) {
  if ($mw -notmatch [regex]::Escape("<ComboBoxItem Content=`"$sz`"")) { $errors += "Rule 4: SetFontSize is missing $sz (v0.32 adds Compact; v0.42 renames Normal to Default, the HTML label)" }
}
# "Open Browser Options" button in the Browser tab.
if ($mw -notmatch 'Tag="BrowserOptions"[^>]*Click="Nav_Click"') { $errors += 'Rule 4: Settings Browser tab has no "Open Browser Options" button (Tag BrowserOptions + Nav_Click, v0.32 fix)' }
if ($mwCs -notmatch '_selectedTheme = ThemeService\.NormalizeKey\(s\.Theme\)') { $errors += 'Rule 4: theme load does not set _selectedTheme via ThemeService.NormalizeKey' }
if ($mwCs -notmatch 'RefreshThemeCards\(\)') { $errors += 'Rule 4: theme load/click never calls RefreshThemeCards (selected card would not highlight)' }
if ($mwCs -notmatch 'st\.Theme = _selectedTheme;') { $errors += 'Rule 4: theme save does not store _selectedTheme' }
if ($mwCs -notmatch 'void ThemeCard_Click') { $errors += 'Rule 4: ThemeCard_Click handler missing' }
if ($mwCs -notmatch 'ThemeService\.Apply\(theme\)') { $errors += 'Rule 4: ThemeCard_Click does not call ThemeService.Apply' }
if ($mwCs -notmatch 'st\.FontFamily = FontService\.NormalizeFamily\(ComboText\(SetFontFamily\)\)') { $errors += 'Rule 4: font family is not saved' }
if ($mwCs -notmatch 'st\.FontSize = FontService\.NormalizeSize\(ComboText\(SetFontSize\)\)') { $errors += 'Rule 4: font size is not saved' }
if ($mwCs -notmatch 'void AppearanceCombo_Changed') { $errors += 'Rule 4: AppearanceCombo_Changed handler missing' }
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
  foreach ($k in @('Set_AppearanceTitle','Set_FontFamily','Set_FontSize','Set_AppearanceNote','Set_TabAppearance','Set_ThemeDescLightBlue','Set_ThemeDescDark','Set_ThemeDescGreen','Set_ThemeDescAmber')) {
    if ($strings -notmatch [regex]::Escape("x:Key=`"$k`"")) { $errors += "Rule 7: Strings.$lang.xaml is missing $k" }
  }
}

# ---- Rule 8: normalizers cover the old names ----
if ($themeCs -notmatch 'Outlook Automation \(Light\)') { $errors += 'Rule 8: ThemeService.NormalizeKey does not mention the old "Outlook Automation (Light)" name' }
if ($themeCs -notmatch 'Command Workspace') { $errors += 'Rule 8: ThemeService.NormalizeKey does not mention the old "Command Workspace" name' }
if ($fontCs -notmatch 'Families = \{ "Nunito" \}' -or $fontCs -notmatch 'NunitoPackUri') { $errors += 'Rule 8: FontService does not offer Nunito only (v0.43 — Segoe UI/Calibri/Verdana removed, bundled pack URI)' }
if ($fontCs -notmatch '"Default"' -or $fontCs -notmatch '"Large"' -or $fontCs -notmatch '"Compact"') { $errors += 'Rule 8: FontService does not offer Compact/Default/Large sizes (v0.42 renames Normal to Default; old saved Normal still maps to Default)' }

# ---- Rule 9: Apply never mutates a looked-up brush (v0.25) ----
# The 0.18 design assigned .Color on the shared brush instances; WPF
# freezes those once the styles/templates referencing them are sealed,
# so the first theme change threw InvalidOperationException on every
# theme (0.24 live crash, '#FFEAF2FB' read-only). A .Color assignment
# or a SetValue call on a looked-up Freezable is banned — Apply must
# replace the resource entry (Rule 10).
if ($themeCs -match '\.Color\s*=') { $errors += 'Rule 9: ThemeService.cs assigns a brush .Color — frozen brushes throw; replace the resource entry instead' }
if ($themeCs -match 'SetValue\s*\(') { $errors += 'Rule 9: ThemeService.cs calls SetValue — mutate-via-SetValue is banned; replace the resource entry instead' }

# ---- Rule 10: Apply replaces entries; XAML uses DynamicResource (v0.25) ----
if ($themeCs -notmatch 'app\.Resources\[kv\.Key\] = new SolidColorBrush\(color\)') { $errors += 'Rule 10: ThemeService.Apply does not replace brush entries with fresh SolidColorBrush instances' }
if ($themeCs -notmatch 'app\.Resources\[name\] = fresh') { $errors += 'Rule 10: ThemeService.Apply does not replace gradient entries with a fresh LinearGradientBrush' }
$paletteBrushKeys = @()
if ($palettes.ContainsKey('LightBlue')) { $paletteBrushKeys = @($palettes['LightBlue'].Keys | Where-Object { $_ -match 'Brush$' }) }
$paletteBrushKeys += @('HeaderGradient','BannerGradient')
# MainWindow.xaml is checked from the in-memory $mw (the negative test
# mutates $mw, not the disk file) — every other XAML is read from disk.
$xamlContents = @{ 'MainWindow.xaml' = $mw }
foreach ($xf in (Get-ChildItem -Path $src -Filter '*.xaml' -Recurse)) {
  $rel = $xf.FullName.Replace($src, '').TrimStart('\','/')
  if ($rel -eq 'MainWindow.xaml') { continue }
  $xamlContents[$rel] = Get-Content -Raw $xf.FullName
}
foreach ($rel in $xamlContents.Keys) {
  foreach ($k in $paletteBrushKeys) {
    if ($xamlContents[$rel] -match [regex]::Escape("{StaticResource $k}")) {
      $errors += "Rule 10: $rel still references palette brush $k with {StaticResource} — must be {DynamicResource}"
    }
  }
}

if ($errors.Count -gt 0) {
  Write-Host "check-appearance FAILED ($($errors.Count) errors):"
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-appearance OK'
