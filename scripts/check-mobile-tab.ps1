# Mobile Tab (Coming Soon) audit (v0.26, part of the local-first gate).
# The heavy Android emulator is gone; the Mobile Tab is a placeholder
# page (device picker + URL bar + 390x844 phone-frame preview under a
# Coming Soon overlay) until the lightweight mobile view goes live.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Sidebar nav: NavMobileTab (Tag "MobileTab", phone icon, label
#     Nav_MobileTab 13 + wrap (v0.43 — two lines, mockup flex-wrap; was
#     ellipsis, which truncated to 'Mob...') + Coming Soon badge (.soon-badge,
#     PillOrangeBgBrush + NoteAmberBorderBrush, Nav_MobileTabBadge).
#     NavEmulator / Nav_Emulator are gone from the nav.
#     v0.42: the nav icon is the mockup's MULTI-COLOUR phone
#     (coral slab #F87171 + cream screen + yellow detail) — the old
#     v0.26 single-ink slab is gone with the Style 3 icons.
#  2. Page: PageMobileTab with Mob_Title/Mob_Subtitle header, DISABLED
#     device picker (Android selected + iPhone), DISABLED URL bar
#     (outlook.live.com), MobPhoneFrame 390x844 radius 28, Coming Soon
#     HERO CARD (badge + Mob_ComingTitle + Mob_ComingText, above the
#     frame), goto buttons navigate to the Built-in Browser /
#     Browser Options. NO live browser in the page (no WebView2),
#     NO enabled input — everything is a preview.
#     v0.42: the 0.88 Coming Soon OVERLAY on the phone frame is GONE
#     (HTML parity — the mockup shows the phone uncovered; the hero
#     card + nav badge already say Coming Soon).
#  3. Quick Access: Mobile Tab tile (Dash_QAMobileTab + Sub + Badge
#     in-flow) whose click opens the Mobile Tab page.
#  4. No emulator UI left: no "Emulator" outside XAML comments, no
#     EmulatorManager page, no RefreshEmulators, no Settings Emulator
#     tab (4 tabs, UniformGrid Columns="4"), no EmulatorService use in
#     MainWindow. (Backend Models/DatabaseService keep the
#     AssignedEmulator field for stored data — UI only is in scope.)
#  5. i18n: the 17 new keys exist in all 4 languages.
# Negative test: run with -Negative to verify the script FAILS on the
# old patterns (nav renamed back, badge removed, frame resized,
# toolbar enabled, tile pointing at the old page, EmulatorManager
# string back in).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$cs = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')
$stringsDir = Join-Path $src 'Strings'

if ($Negative) {
  $mw = $mw -replace 'x:Name="NavMobileTab"', 'x:Name="NavMobileTab_REMOVED"'
  $mw = $mw -replace 'Text="\{DynamicResource Nav_MobileTabBadge\}" FontSize="10"', 'Text="{DynamicResource Nav_MobileTabBadge_REMOVED}" FontSize="10"'
  $mw = $mw -replace 'x:Name="MobPhoneFrame" Width="390" Height="844"', 'x:Name="MobPhoneFrame" Width="380" Height="844"'
  $mw = $mw -replace 'x:Name="MobDeviceCombo" Width="140" Margin="0,0,12,0" IsEnabled="False"', 'x:Name="MobDeviceCombo" Width="140" Margin="0,0,12,0"'
  $cs = $cs -replace 'ShowPage\("MobileTab"\)', 'ShowPage("EmulatorManager")'
  $cs = $cs -replace '_pages\["MobileTab"\] = PageMobileTab;', '_pages["EmulatorManager"] = PageMobileTab;'
}

# 1. Sidebar nav.
$navStart = $mw.IndexOf('x:Name="NavDashboard"')
$navEnd = $mw.IndexOf('</Button>', $mw.IndexOf('x:Name="NavSettings"')) + '</Button>'.Length
if ($navStart -lt 0 -or $navEnd -le $navStart) { $errors += 'MainWindow: nav section not found' }
else {
  $nav = $mw.Substring($navStart, $navEnd - $navStart)
  if ($nav -notmatch 'x:Name="NavMobileTab" Tag="MobileTab"') { $errors += 'MainWindow: NavMobileTab (Tag "MobileTab") missing from the sidebar' }
  if ($nav -match 'NavEmulator|Nav_Emulator') { $errors += 'MainWindow: NavEmulator / Nav_Emulator still in the sidebar — the emulator nav is gone (v0.26)' }
  if ($nav -notmatch 'Text="\{DynamicResource Nav_MobileTab\}" FontSize="13"[^>]*TextWrapping="Wrap"') { $errors += 'MainWindow: nav label Nav_MobileTab is not 13 with wrap (v0.43 — two lines, mockup flex-wrap)' }
  $mobBtnStart = $nav.IndexOf('x:Name="NavMobileTab"')
  if ($mobBtnStart -lt 0) { $errors += 'MainWindow: NavMobileTab button block not found' }
  else {
    $mobBtnEnd = $nav.IndexOf('</Button>', $mobBtnStart)
    $mobBtn = $nav.Substring($mobBtnStart, $mobBtnEnd - $mobBtnStart)
    if ($mobBtn -notmatch 'M2\.6 2\.4L7\.4 2\.4A2\.6 2\.6 0 0 1 10 5L10 19') { $errors += 'MainWindow: NavMobileTab icon is not the v0.42 multi-colour phone (coral slab, mockup)' }
    if ($mobBtn -notmatch 'Fill="#F87171"') { $errors += 'MainWindow: NavMobileTab icon slab is not coral #F87171 (v0.42 multi-colour icon)' }
    if ($mobBtn -notmatch 'Nav_MobileTabBadge') { $errors += 'MainWindow: NavMobileTab has no Coming Soon badge (v0.26 mockup)' }
    if ($mobBtn -notmatch 'CornerRadius="12" Background="#F5A623" Padding="7,2"') { $errors += 'MainWindow: nav Coming Soon badge is not the HTML .soon-badge (radius 12, #F5A623, Padding 7,2, no border — v0.43)' }
  }
}
if ($cs -notmatch 'NavMobileTab') { $errors += 'MainWindow.xaml.cs: NavMobileTab is not in the nav accent arrays (ShowPage / ApplyNavAccent)' }

# 2. Mobile Tab page.
$pageStart = $mw.IndexOf('x:Name="PageMobileTab"')
if ($pageStart -lt 0) { $errors += 'MainWindow: PageMobileTab missing' }
else {
  $pageEnd = $mw.IndexOf('x:Name="PageExport"', $pageStart)
  $page = $mw.Substring($pageStart, $pageEnd - $pageStart)
  if ($page -notmatch 'Text="\{DynamicResource Mob_Title\}"') { $errors += 'MainWindow: Mobile Tab page header (Mob_Title) missing' }
  if ($page -notmatch 'Text="\{DynamicResource Mob_Subtitle\}"') { $errors += 'MainWindow: Mobile Tab page subtitle (Mob_Subtitle) missing' }
  if ($page -notmatch 'Text="\{DynamicResource Mob_ComingTitle\}"') { $errors += 'MainWindow: Mobile Tab Coming Soon title (Mob_ComingTitle) missing' }
  if ($page -notmatch 'Text="\{DynamicResource Mob_ComingText\}"') { $errors += 'MainWindow: Mobile Tab Coming Soon text (Mob_ComingText) missing' }
  if ($page -notmatch 'x:Name="MobDeviceCombo"[^>]*IsEnabled="False"') { $errors += 'MainWindow: device picker (MobDeviceCombo) is not disabled — the page is a preview, not live (v0.26)' }
  if ($page -notmatch '<ComboBoxItem IsSelected="True"><TextBlock Text="\{DynamicResource Mob_DeviceAndroid\}"/>') { $errors += 'MainWindow: device picker has no default-selected Android item' }
  if ($page -notmatch 'Text="\{DynamicResource Mob_DeviceIPhone\}"') { $errors += 'MainWindow: device picker has no iPhone item' }
  if ($page -notmatch 'x:Name="MobUrlBar"[^>]*Text="https://outlook\.live\.com"[^>]*IsEnabled="False"') { $errors += 'MainWindow: URL bar (MobUrlBar) is not the disabled outlook.live.com preview (v0.26)' }
  if ($page -notmatch 'x:Name="MobPhoneFrame" Width="390" Height="844" CornerRadius="28"') { $errors += 'MainWindow: phone frame (MobPhoneFrame) is not 390x844 radius 28 (v0.26 mockup)' }
  $frameStart = $page.IndexOf('x:Name="MobPhoneFrame"')
  if ($frameStart -lt 0) { $errors += 'MainWindow: MobPhoneFrame block not found' }
  else {
    $frame = $page.Substring($frameStart)
    # v0.42: the Coming Soon OVERLAY is GONE from the phone frame
    # (HTML parity — phone uncovered; the hero card above the frame
    # carries badge + Mob_ComingTitle, pinned at page level above).
    if ($frame -match 'Opacity="0\.88"') { $errors += 'MainWindow: phone frame still has the 0.88 Coming Soon overlay (removed in v0.42 — HTML shows the phone uncovered)' }
    if ($frame -match 'Mob_ComingTitle') { $errors += 'MainWindow: Mob_ComingTitle must live in the hero card ABOVE the frame, not inside it (v0.42)' }
  }
  if ($page -match 'WebView2|CoreWebView2') { $errors += 'MainWindow: Mobile Tab page contains a live browser control — the feature is Coming Soon, not live (v0.26)' }
  if ($page -notmatch 'Click="MobGotoBuiltinBtn_Click"') { $errors += 'MainWindow: Mobile Tab "Open Built-in Browser" button missing' }
  if ($page -notmatch 'Click="MobGotoBrowserBtn_Click"') { $errors += 'MainWindow: Mobile Tab "Browser Options" button missing' }
}
if ($cs -notmatch 'MobGotoBuiltinBtn_Click\(object s, RoutedEventArgs e\) => OpenBuiltinBrowser\(\)') { $errors += 'MainWindow.xaml.cs: MobGotoBuiltinBtn_Click does not open the Built-in Browser' }
if ($cs -notmatch 'MobGotoBrowserBtn_Click\(object s, RoutedEventArgs e\) => ShowPage\("BrowserOptions"\)') { $errors += 'MainWindow.xaml.cs: MobGotoBrowserBtn_Click does not open Browser Options' }
if ($cs -notmatch '_pages\["MobileTab"\] = PageMobileTab;') { $errors += 'MainWindow.xaml.cs: MobileTab is not registered in the _pages map' }

# 3. Quick Access tile.
$qaStart = $mw.IndexOf('UniformGrid Columns="2"')
$qaEnd = $mw.IndexOf('</UniformGrid>', $qaStart)
if ($qaStart -lt 0 -or $qaEnd -lt 0) { $errors += 'MainWindow: Quick Access tile grid not found' }
else {
  $qa = $mw.Substring($qaStart, $qaEnd - $qaStart)
  if ($qa -notmatch 'Click="TileMobileTabBtn_Click"') { $errors += 'MainWindow: Quick Access Mobile Tab tile (TileMobileTabBtn_Click) missing' }
  if ($qa -notmatch 'Dash_QAMobileTabSub[\s\S]*?Dash_QAMobileTabBadge') { $errors += 'MainWindow: Mobile Tab tile badge does not follow the subtitle (not in-flow)' }
  if ($qa -match 'Dash_QAEmulator') { $errors += 'MainWindow: Quick Access still has the Emulator tile (v0.26)' }
}
if ($cs -notmatch 'TileMobileTabBtn_Click\(object s, RoutedEventArgs e\) => ShowPage\("MobileTab"\)') { $errors += 'MainWindow.xaml.cs: TileMobileTabBtn_Click does not open the Mobile Tab page' }

# 4. No emulator UI left.
$mwNoComments = [regex]::Replace($mw, '<!--[\s\S]*?-->', '')
if ($mwNoComments -match 'Emulator') { $errors += 'MainWindow.xaml: "Emulator" still appears outside comments — the emulator UI is gone (v0.26)' }
foreach ($bad in 'PageEmulatorManager','EmulatorManager','RefreshEmulators','SetTabEmulator','SettingsTabEmulator','SetDefaultEmulator','SetEmuCount','SetEmuAutoTile','SetEmuCloseWithTool','EmulatorService','_emulators') {
  if ($cs -match [regex]::Escape($bad)) { $errors += "MainWindow.xaml.cs: '$bad' still present — the emulator UI is gone (v0.26)" }
}
if ($cs -match 'L\.T\("Emu_') { $errors += 'MainWindow.xaml.cs: an Emu_* string is still used — the emulator UI is gone (v0.26)' }
if ($mw -notmatch '<UniformGrid Rows="1" Columns="5">') { $errors += 'MainWindow: Settings tab strip is not 5 columns (Appearance subtab added, v0.32 re-audit)' }
if ($cs -notmatch 'SetTabGeneralBtn, SetTabBrowserBtn, SetTabAppearanceBtn, SetTabExportBtn, SetTabAboutBtn') { $errors += 'MainWindow.xaml.cs: ShowSettingsTab buttons are not the 5 tabs (v0.32: Appearance added)' }
if ($cs -notmatch 'SettingsTabGeneral, SettingsTabBrowser, SettingsTabAppearance, SettingsTabExport, SettingsTabAbout') { $errors += 'MainWindow.xaml.cs: ShowSettingsTab panels are not the 5 tabs (v0.32: Appearance added)' }

# 5. i18n: the 17 new keys exist in all 4 languages.
$newKeys = @('Nav_MobileTab','Nav_MobileTabBadge','Mob_Title','Mob_Subtitle','Mob_ComingTitle','Mob_ComingText','Mob_Device','Mob_DeviceAndroid','Mob_DeviceIPhone','Mob_GotoBuiltin','Mob_GotoBrowser','Mob_Preview','Dash_QAMobileTab','Dash_QAMobileTabSub','Dash_QAMobileTabBadge','Upd_RateLimited','Upd_RateLimitedFmt')
foreach ($lang in 'en','ur','bn','es') {
  $f = Join-Path $stringsDir "Strings.$lang.xaml"
  $text = Get-Content -Raw $f
  foreach ($k in $newKeys) {
    if ($text -notmatch [regex]::Escape("x:Key=`"$k`"")) { $errors += "Strings.$lang.xaml: new key $k missing (v0.26)" }
  }
  foreach ($old in 'Nav_Emulator','Emu_Title','Dash_QAEmulator','Set_TabEmulator') {
    if ($text -match [regex]::Escape("x:Key=`"$old`"")) { $errors += "Strings.$lang.xaml: old emulator key $old still present (v0.26)" }
  }
}

if ($errors.Count -gt 0) {
  Write-Host "check-mobile-tab FAILED:"; $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-mobile-tab OK (nav Mobile Tab multi-colour icon + Coming Soon badge; page with disabled device picker + URL bar + 390x844 phone frame + Coming Soon hero card (overlay gone in v0.42), no live browser; Quick Access Mobile Tab tile; no emulator UI left; 17 new i18n keys x4)."
