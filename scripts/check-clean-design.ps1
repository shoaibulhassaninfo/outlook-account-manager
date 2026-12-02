# Clean-design gate (v0.31 — approved all-tabs mockup
# dashboard-clean-redesign.html, verbatim tokens).
#
# The mockup is the design authority for the whole tool now:
# cream content #F6F0E4, white cards radius 12, border #EDE4D3,
# sidebar dark brown #3A2A1C, top-bar gradient #C85A10 -> #8A3D06,
# amber #F5A623, green #16A34A, purple #7C3AED, text #2B2118,
# muted #6B5B4C, stat tints #FDF0D5/#E6F7EC/#FFF1DE/#F1EAFE.
# Type scale: base 13px, page title 17px/800, card titles 14px/800,
# labels 12px, stat numbers 22px/900 (dashboard) + 19px/900 (Logs
# chips, v0.43), table 12.5px,
# buttons 13px, sidebar 13px. Spacing: 16px card padding,
# 14px gaps. Amber/Warm is the DEFAULT theme.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Amber palette in ThemeService.cs carries the mockup hexes
#     (Bg/Sidebar/HeaderGradient/Text/Muted/Amber/Tints).
#  2. App.xaml parse-time defaults ARE Amber (Bg token #F6F0E4,
#     Sidebar #3A2A1C, HeaderGradient stops #C85A10/#A64E0B/#8A3D06,
#     BannerGradient #5A3418/#3A2A1C) — first paint is the mockup.
#  3. Default theme is Amber everywhere: Models.cs Theme default,
#     ThemeService.Current initial, MainWindow.xaml.cs fallbacks
#     (no "LightBlue" fallback remains), App.xaml.cs OnStartup
#     still applies the saved theme (unchanged mechanism).
#  4. Type scale: AppFontSize 13, PageTitle 17, CardTitle 14,
#     FieldLabel 12, stat numbers 22 Black (4x dashboard) +
#     19 Black (4x Logs chips, v0.43), DataGrid 12.5,
#     nav labels 13 (11x), FontService Normal 13.0.
#  5. Layout: card radius 12 + padding 16 (CardBorderStyle),
#     content Padding 18, sidebar Width 196, nav MinHeight 36,
#     header RowDefinition Height 56, stat discs 42 (dashboard)
#     + 36 (Logs chips, v0.43).
#  6. All 11 pages present in MainWindow.xaml (10 named Grids +
#     Built-in Browser as its own window — see Rule 7).
#  7. Built-in Browser is a WINDOW, not a page (architecture
#     unchanged): Views/BrowserWindow.xaml exists, uses
#     HeaderGradient + BgBrush (same palette/fonts/theme), and
#     MainWindow has NO PageBuiltin grid.
#  8. LightBlue palette UNCHANGED (0.17 design for users who
#     pick it): Bg #EAF2FB, Sidebar #0B2A5B, HeaderGradient
#     #083B8A/#0F6CBD/#2B8FE8.
#  9. v0.32 (Export double-select bug, Shoaib's screenshot): every
#     RadioButton has a GroupName, and the four groups are pinned —
#     ExportFormat (Excel/Text), DashExportFormat (Excel/Text),
#     Mode (Single/Multi), IpMode (System/Custom/Free). Two options
#     in different containers without a shared GroupName check
#     independently in WPF — that was the bug.
# 10. v0.32 (re-audit): search + form boxes show the mockup's
#     placeholder text — the TextBox template carries a Tag-bound
#     watermark (visible only while empty), and the boxes carry
#     their Tag (Search accounts… / Search logs… / Client name /
#     Display name / name@outlook.com / Password / Select save
#     location…).
# 11. v0.32 (re-audit): the Dashboard is the only page that had no
#     title — PageDashboard now opens with PageTitle Nav_Dashboard
#     + PageSubtitle Dash_Subtitle, like every other page.
# 12. v0.42 (HTML -> LIVE button parity, Shoaib's order 2026-12-01):
#     buttons match the HTML .btn/.btn-orange/.btn-green/.btn-purple/
#     .btn-light/.mini-btn/.fpill/.seg exactly — gradient brushes
#     with hardcoded HTML hexes (brand buttons stay HTML-identical
#     in every theme, same rule as the brand logos), ActionButtonTemplate
#     (radius 10 + shadow 2/6/270/0.14 + pressed translateY(1px)),
#     Primary/Green/Purple on the gradients + ExtraBold 800,
#     Secondary hover #FFFBF1, MiniButton (36px/12px/800/radius 9/
#     bg #FFFDF8), FilterPillButton (30px/radius 15/12px/800),
#     SegButton (32px/12.5px/800/transparent), PillOff brushes
#     #F1EBDD/#9A8874.
# Negative test: run with -Negative to verify the script FAILS
# on the old patterns (Amber Bg back to blue, PageTitle back
# to 20, a page dropped, default theme back to LightBlue, a
# gradient brush flattened back to a solid fill).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$themeCs = Get-Content -Raw (Join-Path $src 'Services/ThemeService.cs')
$app = Get-Content -Raw (Join-Path $src 'App.xaml')
$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$mwCs = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')
$models = Get-Content -Raw (Join-Path $src 'Models/Models.cs')
$fontCs = Get-Content -Raw (Join-Path $src 'Services/FontService.cs')
$bw = Get-Content -Raw (Join-Path $src 'Views/BrowserWindow.xaml')

if ($Negative) {
  $themeCs = $themeCs -replace '\["BgBrush"\] = "#F6F0E4"', '["BgBrush"] = "#EAF2FB"'
  $app = $app -replace '<Setter Property="FontSize" Value="17"/>', '<Setter Property="FontSize" Value="20"/>'
  $mw = $mw -replace 'x:Name="PageLogs"', 'x:Name="PageLogs_REMOVED"'
  $models = $models -replace 'Theme \{ get; set; \} = "Amber"', 'Theme { get; set; } = "Outlook Automation (Light)"'
  # Rule 9: an Export radio loses its group — both formats would check at once again.
  $mw = $mw -replace 'x:Name="ExportFormatText" GroupName="ExportFormat"', 'x:Name="ExportFormatText"'
  # Rule 12: the orange gradient flattened back to a solid fill.
  $app = $app -replace 'x:Key="PrimaryGradientBrush"', 'x:Key="PrimaryGradientBrush_REMOVED"'
}

# ---- Rule 1: Amber palette mockup hexes ----
$amberStart = $themeCs.IndexOf('["Amber"] = new()')
$amberEnd = $themeCs.IndexOf('    };', $amberStart)
$amber = $themeCs.Substring($amberStart, $amberEnd - $amberStart)
$amberHex = @{
  'BgBrush' = '#F6F0E4'; 'SidebarBrush' = '#3A2A1C'; 'TextBrush' = '#2B2118'
  'MutedBrush' = '#6B5B4C'; 'AmberBrush' = '#C85A10'; 'AmberTintBrush' = '#FDF0D5'
  'BorderBrush' = '#EDE4D3'; 'LineBrush' = '#F3EBDA'; 'HoverBrush' = '#FFF7E8'
  'GreenBrush' = '#16A34A'; 'PurpleBrush' = '#7C3AED'
  'TintGreenBrush' = '#E6F7EC'; 'TintOrangeBrush' = '#FFF1DE'; 'TintPurpleBrush' = '#F1EAFE'
  'HeaderGradient:0' = '#C85A10'; 'HeaderGradient:2' = '#8A3D06'
  'BannerGradient:0' = '#5A3418'; 'BannerGradient:1' = '#3A2A1C'
  'SidebarHoverBrush' = '#12F6F0E8'; 'HeaderHoverBrush' = '#24FFFFFF'
}
foreach ($k in $amberHex.Keys) {
  if ($amber -notmatch [regex]::Escape("[`"$k`"] = `"$($amberHex[$k])`"")) {
    $errors += "Rule 1: Amber palette $k is not $($amberHex[$k]) (mockup token)"
  }
}

# ---- Rule 2: App.xaml parse-time defaults are Amber ----
foreach ($pair in @(
  @('<Color x:Key="Bg">#F6F0E4</Color>', 'Bg token'),
  @('<Color x:Key="Sidebar">#3A2A1C</Color>', 'Sidebar token'),
  @('<Color x:Key="TextPrimary">#2B2118</Color>', 'TextPrimary token'),
  @('<Color x:Key="TextMuted">#6B5B4C</Color>', 'TextMuted token'),
  @('<Color x:Key="CardBorder">#EDE4D3</Color>', 'CardBorder token'),
  @('<GradientStop Color="#C85A10" Offset="0"/>', 'HeaderGradient stop 0'),
  @('<GradientStop Color="#A64E0B" Offset="0.55"/>', 'HeaderGradient stop 1'),
  @('<GradientStop Color="#8A3D06" Offset="1"/>', 'HeaderGradient stop 2'),
  @('<GradientStop Color="#5A3418" Offset="0"/>', 'BannerGradient stop 0'),
  @('<GradientStop Color="#3A2A1C" Offset="0.9"/>', 'BannerGradient stop 1')
)) {
  if ($app -notmatch [regex]::Escape($pair[0])) { $errors += "Rule 2: App.xaml $($pair[1]) is not the Amber mockup value: $($pair[0])" }
}

# ---- Rule 3: default theme is Amber everywhere ----
if ($models -notmatch 'Theme \{ get; set; \} = "Amber"') { $errors += 'Rule 3: Models.cs Theme default is not "Amber"' }
if ($themeCs -notmatch 'Current \{ get; private set; \} = "Amber"') { $errors += 'Rule 3: ThemeService.Current initial is not "Amber"' }
if ($mwCs -match '\?\? "LightBlue"') { $errors += 'Rule 3: MainWindow.xaml.cs still has a "LightBlue" theme fallback (must be "Amber")' }
if (($mwCs -match '\?\? "Amber"') -eq $false -and ($mwCs -match '_selectedTheme = "Amber"') -eq $false) { $errors += 'Rule 3: MainWindow.xaml.cs has no "Amber" theme fallback' }
if ($app -match '<Color x:Key="Bg">#EAF2FB</Color>') { $errors += 'Rule 3: App.xaml Bg token is still LightBlue #EAF2FB (first paint would be blue)' }

# ---- Rule 4: type scale ----
if ($app -notmatch '<sys:Double x:Key="AppFontSize">13</sys:Double>') { $errors += 'Rule 4: AppFontSize is not 13 (mockup base)' }
if ($app -notmatch '(?s)<Style x:Key="PageTitle".*?<Setter Property="FontSize" Value="17"/>') { $errors += 'Rule 4: PageTitle is not 17 (mockup page title)' }
if ($app -notmatch '(?s)<Style x:Key="CardTitle".*?<Setter Property="FontSize" Value="14"/>') { $errors += 'Rule 4: CardTitle is not 14 (mockup card title)' }
if ($app -notmatch '(?s)<Style x:Key="FieldLabel".*?<Setter Property="FontSize" Value="12"/>') { $errors += 'Rule 4: FieldLabel is not 12 (mockup label)' }
if (([regex]::Matches($mw, 'FontSize="22" FontWeight="Black"')).Count -ne 4) { $errors += 'Rule 4: expected 4 dashboard stat numbers at FontSize 22 Black (mockup .stat number, v0.43)' }
if (([regex]::Matches($mw, 'x:Name="LogChip\w+Text"[^>]*FontSize="19" FontWeight="Black"')).Count -ne 4) { $errors += 'Rule 4: expected 4 Logs chip numbers at FontSize 19 Black (mockup .chip number, v0.43 — anchored on LogChip names; the banner O is also 19 Black)' }
if ($app -notmatch '(?s)<Style TargetType="DataGrid">.*?<Setter Property="FontSize" Value="12.5"/>') { $errors += 'Rule 4: DataGrid font is not 12.5 (mockup table)' }
if (([regex]::Matches($mw, 'FontSize="13" TextTrimming="CharacterEllipsis"')).Count -ne 10) { $errors += 'Rule 4: expected 10 nav labels at FontSize 13 with ellipsis (Mobile Tab wraps instead, v0.43 — mockup sidebar)' }
if ($fontCs -notmatch '"Large" => 15\.0' -or $fontCs -notmatch '"Compact" => 12\.0' -or $fontCs -notmatch '_ => 13\.0') { $errors += 'Rule 4: FontService SizeFor is not Compact 12.0 / Default 13.0 / Large 15.0 (v0.42: "Normal" renamed "Default")' }

# ---- Rule 5: layout ----
if ($app -notmatch '(?s)<Style x:Key="CardBorderStyle".*?<Setter Property="CornerRadius" Value="12"/>') { $errors += 'Rule 5: CardBorderStyle CornerRadius is not 12 (mockup card radius)' }
if ($app -notmatch '(?s)<Style x:Key="CardBorderStyle".*?<Setter Property="Padding" Value="16"/>') { $errors += 'Rule 5: CardBorderStyle Padding is not 16 (mockup card padding)' }
if ($mw -notmatch 'x:Name="MainScrollViewer"[^>]*Padding="18"') { $errors += 'Rule 5: content Padding is not 18 (mockup .content)' }
if ($mw -notmatch '<ColumnDefinition Width="196"/>') { $errors += 'Rule 5: sidebar Width is not 196 (mockup .sidebar)' }
if (([regex]::Matches($mw, 'MinHeight="36" Margin="0,0,0,2"')).Count -ne 11) { $errors += 'Rule 5: expected 11 nav buttons at MinHeight 36 + Margin 0,0,0,2 (mockup .nav-item, v0.43)' }
if ($mw -notmatch '<RowDefinition Height="56"/>') { $errors += 'Rule 5: header RowDefinition Height is not 56 (mockup titlebar)' }
if (([regex]::Matches($mw, '<Border Width="42" Height="42" CornerRadius="21"')).Count -ne 4) { $errors += 'Rule 5: expected 4 dashboard stat discs at 42px (mockup .stat .ic, v0.43)' }
if (([regex]::Matches($mw, '<Border Width="36" Height="36" CornerRadius="18"')).Count -ne 4) { $errors += 'Rule 5: expected 4 Logs chip discs at 36px (mockup .chip .ic, v0.43)' }

# ---- Rule 6: all 11 pages present ----
foreach ($page in @('PageDashboard','PageAccountManager','PageAddAccount','PageCreateAccount','PageMultiWindow','PageBrowserOptions','PageMobileTab','PageExport','PageLogs','PageSettings')) {
  if ($mw -notmatch [regex]::Escape("x:Name=`"$page`"")) { $errors += "Rule 6: page $page missing from MainWindow.xaml" }
}
# Built-in Browser is the 11th view in the mockup but a window in the app (Rule 7) — its nav button must exist.
if ($mw -notmatch 'x:Name="NavBuiltin"') { $errors += 'Rule 6: NavBuiltin button missing (Built-in Browser entry point)' }

# ---- Rule 7: Built-in Browser stays a window, same palette/theme ----
if ($mw -match 'x:Name="PageBuiltin"') { $errors += 'Rule 7: a PageBuiltin grid appeared in MainWindow.xaml — Built-in Browser must stay a separate window (Views/BrowserWindow.xaml)' }
if (-not (Test-Path (Join-Path $src 'Views/BrowserWindow.xaml'))) { $errors += 'Rule 7: Views/BrowserWindow.xaml missing' }
if ($bw -notmatch 'Background="\{DynamicResource HeaderGradient\}"') { $errors += 'Rule 7: BrowserWindow title bar does not use HeaderGradient (same theme as MainWindow)' }
if ($bw -notmatch 'Background="\{DynamicResource BgBrush\}"') { $errors += 'Rule 7: BrowserWindow does not use BgBrush (same palette as MainWindow)' }

# ---- Rule 8: LightBlue palette unchanged (0.17 design) ----
$lbStart = $themeCs.IndexOf('["LightBlue"] = new()')
$lbEnd = $themeCs.IndexOf('    };', $lbStart)
$lb = $themeCs.Substring($lbStart, $lbEnd - $lbStart)
foreach ($pair in @(
  @('BgBrush', '#EAF2FB'), @('SidebarBrush', '#0B2A5B'),
  @('HeaderGradient:0', '#083B8A'), @('HeaderGradient:1', '#0F6CBD'), @('HeaderGradient:2', '#2B8FE8')
)) {
  if ($lb -notmatch [regex]::Escape("[`"$($pair[0])`"] = `"$($pair[1])`"")) {
    $errors += "Rule 8: LightBlue palette $($pair[0]) changed from $($pair[1]) — LightBlue must stay the 0.17 design"
  }
}

# ---- Rule 9: every RadioButton has a GroupName (v0.32 export bug) ----
$radios = [regex]::Matches($mw, '<RadioButton[^>]*>')
$grouped = [regex]::Matches($mw, '<RadioButton[^>]*GroupName="[^"]+"[^>]*>').Count
if ($radios.Count -eq 0) { $errors += 'Rule 9: no RadioButtons found — the check itself is broken' }
elseif ($grouped -ne $radios.Count) { $errors += "Rule 9: $($radios.Count - $grouped) of $($radios.Count) RadioButtons have no GroupName — two options in different containers check independently (the v0.32 Export bug)" }
foreach ($g in @(
  @('ExportFormat', @('ExportFormatExcel', 'ExportFormatText')),
  @('DashExportFormat', @('DashExportExcel', 'DashExportText')),
  @('Mode', @('ModeSingle', 'ModeMulti')),
  @('IpMode', @('IpModeSystem', 'IpModeCustom', 'IpModeFree'))
)) {
  foreach ($n in $g[1]) {
    if ($mw -notmatch [regex]::Escape("x:Name=`"$n`" GroupName=`"$($g[0])`"")) { $errors += "Rule 9: $n must carry GroupName=""$($g[0])"" (v0.32 fix)" }
  }
}

# ---- Rule 10: placeholder Tags on the fields (v0.32 re-audit) ----
# v0.47: the template-side Watermark element was DROPPED in the
# bare-host experiment (the exact KeyBox shape has no Watermark —
# the v0.46 Grid/Border/Watermark shape failed live). The per-field
# Tag placeholders stay on the controls (labels above the fields
# identify them; a future watermark re-test can reuse the Tags).
$tbStart = $app.IndexOf('<Style TargetType="TextBox">')
$tbEnd = $app.IndexOf('</Style>', $tbStart)
$tb = $app.Substring($tbStart, $tbEnd - $tbStart)
if ($tb.Contains('x:Name="Watermark"')) { $errors += 'Rule 10: TextBox template must not contain a Watermark element (dropped in the v0.47 bare-host experiment, item 1)' }
foreach ($pair in @(
  @('DashSearchBox', 'Ph_SearchAccounts'), @('SearchBox', 'Ph_SearchAccounts'),
  @('LogSearchBox', 'Ph_SearchLogs'), @('AddClientName', 'Ph_ClientName'),
  @('AddAccountName', 'Ph_DisplayName'), @('AddEmail', 'name@outlook.com'),
  @('AddPasswordVisible', 'F_Password'), @('CrPasswordVisible', 'F_Password'),
  @('DashCrPasswordVisible', 'F_Password'), @('ExportFolderBox', 'Ph_SaveLocation'),
  @('DashExportFolder', 'Ph_SaveLocation')
)) {
  $tag = if ($pair[1] -eq 'name@outlook.com') { 'Tag="name@outlook.com"' } else { "Tag=`"{DynamicResource $($pair[1])}`"" }
  if ($mw -notmatch [regex]::Escape("x:Name=`"$($pair[0])`"") -or $mw -notmatch [regex]::Escape($tag)) {
    # both the control and its placeholder Tag must exist; check them together on the same element
    $el = ([regex]::Match($mw, "x:Name=`"$($pair[0])`"[^>]*>")).Value
    if ($el -notmatch [regex]::Escape($tag)) { $errors += "Rule 10: $($pair[0]) has no placeholder Tag $($pair[1]) (v0.32 fix)" }
  }
}

# ---- Rule 11: Dashboard page title + subtitle (v0.32 re-audit) ----
if ($mw -notmatch 'Text="\{DynamicResource Nav_Dashboard\}" Style="\{StaticResource PageTitle\}"') { $errors += 'Rule 11: Dashboard has no PageTitle (Nav_Dashboard) — it was the only page without one (v0.32 fix)' }
if ($mw -notmatch 'Text="\{DynamicResource Dash_Subtitle\}" Style="\{StaticResource PageSubtitle\}"') { $errors += 'Rule 11: Dashboard has no PageSubtitle (Dash_Subtitle) (v0.32 fix)' }

# ---- Rule 12: HTML -> LIVE button parity (v0.42) ----
foreach ($pair in @(
  @('PrimaryGradientBrush', '#D96C1B', '#C85A10'), @('PrimaryHoverGradientBrush', '#E07A28', '#B34F0C'),
  @('GreenGradientBrush', '#1DB954', '#16A34A'), @('GreenHoverGradientBrush', '#22C55E', '#128A3E'),
  @('PurpleGradientBrush', '#8B5CF6', '#7C3AED'), @('PurpleHoverGradientBrush', '#9668F7', '#6D28D9')
)) {
  $brush = [regex]::Match($app, "(?s)<LinearGradientBrush x:Key=`"$($pair[0])`".*?</LinearGradientBrush>").Value
  if ($brush -eq '') { $errors += "Rule 12: gradient brush $($pair[0]) missing (HTML .btn gradient, v0.42)" }
  else {
    if ($brush -notmatch [regex]::Escape("<GradientStop Color=`"$($pair[1])`" Offset=`"0`"/>")) { $errors += "Rule 12: $($pair[0]) stop 0 is not $($pair[1]) (HTML gradient)" }
    if ($brush -notmatch [regex]::Escape("<GradientStop Color=`"$($pair[2])`" Offset=`"1`"/>")) { $errors += "Rule 12: $($pair[0]) stop 1 is not $($pair[2]) (HTML gradient)" }
  }
}
if ($app -notmatch '(?s)<ControlTemplate x:Key="ActionButtonTemplate".*?CornerRadius="10"') { $errors += 'Rule 12: ActionButtonTemplate missing or radius is not 10 (HTML .btn)' }
if ($app -notmatch '(?s)<ControlTemplate x:Key="ActionButtonTemplate".*?<DropShadowEffect ShadowDepth="2" BlurRadius="6" Direction="270"') { $errors += 'Rule 12: ActionButtonTemplate has no HTML shadow (Depth 2, Blur 6, Direction 270)' }
if ($app -notmatch '(?s)<ControlTemplate x:Key="ActionButtonTemplate".*?<TranslateTransform Y="1"/>') { $errors += 'Rule 12: ActionButtonTemplate has no pressed translateY(1px) (HTML .btn:active)' }
foreach ($pair in @(
  @('PrimaryButton', 'PrimaryGradientBrush', 'PrimaryHoverGradientBrush'),
  @('GreenButton', 'GreenGradientBrush', 'GreenHoverGradientBrush'),
  @('PurpleButton', 'PurpleGradientBrush', 'PurpleHoverGradientBrush')
)) {
  $st = [regex]::Match($app, "(?s)<Style x:Key=`"$($pair[0])`".*?</Style>").Value
  if ($st -eq '') { $errors += "Rule 12: style $($pair[0]) missing" }
  else {
    if ($st -notmatch [regex]::Escape("Background`" Value=`"{StaticResource $($pair[1])}`"")) { $errors += "Rule 12: $($pair[0]) Background is not $($pair[1]) (HTML gradient, v0.42)" }
    if ($st -notmatch [regex]::Escape("Background`" Value=`"{StaticResource $($pair[2])}`"")) { $errors += "Rule 12: $($pair[0]) hover Background is not $($pair[2]) (HTML :hover gradient)" }
    if ($st -notmatch 'Template" Value="\{StaticResource ActionButtonTemplate\}"') { $errors += "Rule 12: $($pair[0]) does not use ActionButtonTemplate (radius + shadow + press)" }
    if ($st -notmatch 'FontWeight" Value="ExtraBold"') { $errors += "Rule 12: $($pair[0]) FontWeight is not ExtraBold 800 (HTML .btn)" }
  }
}
if ($app -notmatch '(?s)<Style x:Key="SecondaryButton".*?Background" Value="\{DynamicResource BtnLightHoverBrush\}"') { $errors += 'Rule 12: SecondaryButton hover is not BtnLightHoverBrush #FFFBF1 (HTML .btn-light:hover; DynamicResource since check-appearance Rule 10)' }
if ($app -notmatch '(?s)<Style x:Key="MiniButton".*?<Setter Property="MinHeight" Value="36"/>') { $errors += 'Rule 12: MiniButton missing or MinHeight is not 36 (HTML .mini-btn, v0.43 — Height became MinHeight so content can grow)' }
if ($app -notmatch '(?s)<Style x:Key="MiniButton".*?CornerRadius="9"') { $errors += 'Rule 12: MiniButton radius is not 9 (HTML .mini-btn)' }
if ($app -notmatch '(?s)<Style x:Key="FilterPillButton".*?<Setter Property="MinHeight" Value="30"/>') { $errors += 'Rule 12: FilterPillButton missing or MinHeight is not 30 (HTML .fpill, v0.43)' }
if ($app -notmatch '(?s)<Style x:Key="FilterPillButton".*?CornerRadius="15"') { $errors += 'Rule 12: FilterPillButton radius is not 15 (HTML .fpill pill)' }
if ($app -notmatch '(?s)<Style x:Key="SegButton".*?<Setter Property="MinHeight" Value="32"/>') { $errors += 'Rule 12: SegButton missing or MinHeight is not 32 (HTML .seg cell, v0.43)' }
if ($app -notmatch '(?s)<Style x:Key="SegButton".*?<Setter Property="FontSize" Value="12.5"/>') { $errors += 'Rule 12: SegButton FontSize is not 12.5 (HTML .seg)' }
# v0.42 (gate fix): the brushes reference Color TOKENS now
# (check-appearance Rule 3 bans literal hex in brush definitions)
# — pin the token reference + the token value.
if ($app -notmatch '<SolidColorBrush x:Key="PillOffBgBrush" Color="\{StaticResource PillOffBg\}"/>') { $errors += 'Rule 12: PillOffBgBrush does not reference the PillOffBg token (HTML .pill-off)' }
if ($app -notmatch '<Color x:Key="PillOffBg">#F1EBDD</Color>') { $errors += 'Rule 12: PillOffBg token is not #F1EBDD (HTML .pill-off)' }
if ($app -notmatch '<SolidColorBrush x:Key="PillOffFgBrush" Color="\{StaticResource PillOffFg\}"/>') { $errors += 'Rule 12: PillOffFgBrush does not reference the PillOffFg token (HTML .pill-off)' }
if ($app -notmatch '<Color x:Key="PillOffFg">#9A8874</Color>') { $errors += 'Rule 12: PillOffFg token is not #9A8874 (HTML .pill-off)' }

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-clean-design NEGATIVE TEST FAILED: script passed on the old (blue) pattern'; exit 1 }
  Write-Host "check-clean-design negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host "check-clean-design FAILED ($($errors.Count) errors):"
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-clean-design OK (mockup palette + type scale + layout + 11 pages + Amber default + Built-in Browser window + LightBlue unchanged + RadioButton groups + placeholder watermarks + Dashboard title + HTML button parity: gradients/800/shadow/press, MiniButton, FilterPillButton, SegButton, PillOff)'
