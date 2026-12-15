# VPN tip premium pop-up audit (v0.29, Item 3 — Shoaib 2026-11-30
# 03:29 EST, mockup APPROVED 03:33 EST, artifact
# vpn-block-pop-up-mockups, updated version).
#
# The old pop-up was a generic DialogService.Show: plain Windows
# title bar, generic "i" icon, cut-off button text ("Got it — I'll
# u..."). The approved mockup replaces it with a premium custom
# window — and this gate pins the mockup's values, so a regression
# to the generic dialog (or a drift from the mockup) fails here
# instead of on the user's PC.
#
# Mockup values pinned (read from the updated index.html):
#   card 436px wide, radius 14, border #D9E7F7, shadow
#   0 24px 60px rgba(4,20,45,.42); gradient header #DEEBFB ->
#   #EFF6FE, 46px white icon circle + shield, title 18.5px navy;
#   VPN card #EAF2FB / #C4DFF8 + globe, note 13px muted; Edge row
#   TintBgBrush / LineBrush + amber "e" badge (v0.44 item 5: the old
#   #F5F9FE / #E1EDF9 were light-theme-only); amber reason pill
#   PillOrangeBgBrush / #F5D48B / PillOrangeFgBrush (v0.44 item 5);
#   buttons [Later] auto-width LEFT +
#   gradient primary flex:1 RIGHT, min-height 47; position centred
#   on the owner then (108-26)/2 = 41px BELOW centre.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Custom window, not DialogService.Show: VpnTipWindow.xaml +
#     .xaml.cs exist; ShowVpnTip / ShowBlockedVpnPopup call
#     VpnTipWindow.ShowTip / ShowBlocked and contain NO
#     DialogService.Show.
#  2. Size: window Width 460 (436 card + 12 shadow margin each
#     side), SizeToContent Height, Manual start, NoResize,
#     borderless (WindowStyle None + AllowsTransparency).
#  3. Card: radius 14, border #D9E7F7, shadow BlurRadius 24 /
#     Opacity 0.42.
#  4. Gradient header: LinearGradientBrush #DEEBFB -> #EFF6FE,
#     icon circle 46px white + GeoShield, title 18.5px.
#  5. Message split: the window splits the message key on its
#     blank line (VPN card / no-guarantee note) and, on a block,
#     its first sentence (block message) + the rest (VPN card);
#     the sentence split handles '.' and the Bengali danda '।'.
#  6. VPN card #EAF2FB / #C4DFF8 + GeoGlobe; note 13px; Edge row
#     TintBgBrush / LineBrush + amber "e" badge + "Microsoft Edge" bold;
#     reason pill PillOrangeBgBrush / #F5D48B / PillOrangeFgBrush
#     (v0.44 item 5: theme-aware, the old hardcoded mockup colours
#     were light-theme-only) + VpnTip_ReasonLabel.
#  7. Buttons: columns Auto + * (Later auto LEFT, primary flex:1
#     RIGHT), MinHeight 47, primary gradient #1B7FE0 -> #0F6CBD,
#     both button texts TextWrapping Wrap, NO fixed Width on
#     either button (the old cut-off bug), no X button (the
#     mockup has none — buttons close it).
#  8. Position: BelowCenterOffset 41, centred on the owner +
#     offset, clamped to the work area.
#  9. No host:port anywhere in the window: no ProxyHost /
#     LastProxyTarget / ":port" in VpnTipWindow files; the block
#     call passes the short Ip_* pill label + the sentence
#     fragment for bolding.
# 10. Frequency rules untouched: daily stamp check + 30-minute
#     block throttle still in MainWindow; copy keys unchanged
#     (Msg_VpnTip / Msg_BlockedVpnFmt / Msg_VpnEdgeLine /
#     Btn_BlockedVpnOk / Btn_BlockedVpnLater / Btn_VpnTipOk);
#     i18n 769x4 with VpnTip_ReasonLabel in all four languages
#     (747 at v0.31 + 19 v0.32 re-audit keys - Br_NotDetected v0.33, RE-ADDED v0.42
#     + Set_AboutDevelopedBy v0.36).
# Negative test: run with -Negative to verify the script FAILS on
# the old pattern - DialogService.Show restored, radius 16,
# offset 60, equal-flex buttons, no message split.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$xamlPath = Join-Path $src 'Views/VpnTipWindow.xaml'
$csPath = Join-Path $src 'Views/VpnTipWindow.xaml.cs'
$mwPath = Join-Path $src 'MainWindow.xaml.cs'
if (-not (Test-Path $xamlPath)) { $errors += 'Views/VpnTipWindow.xaml missing (the premium pop-up must be a custom Window, not DialogService.Show)' }
if (-not (Test-Path $csPath)) { $errors += 'Views/VpnTipWindow.xaml.cs missing' }
$xaml = if (Test-Path $xamlPath) { Get-Content -Raw $xamlPath } else { '' }
$cs = if (Test-Path $csPath) { Get-Content -Raw $csPath } else { '' }
$mw = Get-Content -Raw $mwPath

if ($Negative) {
  # Simulate the pre-0.29 generic dialog + the first-draft (old
  # mockup) window: DialogService.Show back in both call sites,
  # radius 16, offset 60, equal-flex buttons, no message split.
  $mw = $mw -replace 'VpnTipWindow\.ShowTip\(this', 'DialogService.Show(message + "\n\n" + L.T("Msg_VpnEdgeLine"), L.T("Title_VpnTip"), MessageBoxButton.OK, MessageBoxImage.Information, okText: L.T("Btn_VpnTipOk")); // old-call-removed('
  $mw = $mw -replace 'VpnTipWindow\.ShowBlocked\(this', 'DialogService.Show(L.T("Msg_BlockedVpnFmt", BlockSourceLabel(ipMode)), L.T("Title_BlockedVpn"), MessageBoxButton.OKCancel, MessageBoxImage.Warning, okText: L.T("Btn_BlockedVpnOk"), cancelText: L.T("Btn_BlockedVpnLater")); // old-call-removed('
  $xaml = $xaml -replace 'CornerRadius="14"', 'CornerRadius="16"'
  $xaml = $xaml -replace '<ColumnDefinition Width="Auto"/><ColumnDefinition Width="\*"/>', '<ColumnDefinition Width="*"/><ColumnDefinition Width="*"/>'
  $cs = $cs -replace 'BelowCenterOffset = 41', 'BelowCenterOffset = 60'
  $cs = $cs -replace 'SplitFirstSentence', 'SplitFirst_REMOVED'
}

# 1. Custom window, not the generic dialog.
if ($xaml -notmatch 'x:Class="OutlookAccountManager\.Views\.VpnTipWindow"') { $errors += 'VpnTipWindow.xaml : window class missing' }
if ($mw -notmatch 'VpnTipWindow\.ShowTip\(this') { $errors += 'MainWindow.xaml.cs : ShowVpnTip must call VpnTipWindow.ShowTip (not DialogService.Show)' }
if ($mw -notmatch 'VpnTipWindow\.ShowBlocked\(this') { $errors += 'MainWindow.xaml.cs : ShowBlockedVpnPopup must call VpnTipWindow.ShowBlocked (not DialogService.Show)' }
$tipBody = [regex]::Match($mw, '(?s)private void ShowVpnTip\(string message\)\s*\{(.*?)\n    \}').Groups[1].Value
if ($tipBody -match 'DialogService\.Show') { $errors += 'MainWindow.xaml.cs : ShowVpnTip still uses DialogService.Show (the generic dialog was the complaint)' }
$blockBody = [regex]::Match($mw, '(?s)private void ShowBlockedVpnPopup\(string\? ipMode\)\s*\{(.*?)\n    \}').Groups[1].Value
if ($blockBody -match 'DialogService\.Show') { $errors += 'MainWindow.xaml.cs : ShowBlockedVpnPopup still uses DialogService.Show (the generic dialog was the complaint)' }

# 2. Size: 460 window (436 card + 12 shadow margin), tight height.
if ($xaml -notmatch 'Width="460" SizeToContent="Height"') { $errors += 'VpnTipWindow.xaml : window must be Width 460 (436 card + shadow margin), SizeToContent Height' }
if ($xaml -notmatch 'WindowStartupLocation="Manual"') { $errors += 'VpnTipWindow.xaml : WindowStartupLocation must be Manual (position is set in code, below centre)' }
if ($xaml -notmatch 'WindowStyle="None"') { $errors += 'VpnTipWindow.xaml : WindowStyle must be None (no Windows title bar — that was the complaint)' }
if ($xaml -notmatch 'AllowsTransparency="True"') { $errors += 'VpnTipWindow.xaml : AllowsTransparency must be True (rounded card + soft shadow)' }

# 3. Card: radius 14, border #D9E7F7, soft shadow.
if ($xaml -notmatch 'CornerRadius="14" Background="\{DynamicResource CardBrush\}" BorderBrush="#D9E7F7"') { $errors += 'VpnTipWindow.xaml : card must be radius 14, border #D9E7F7 (mockup)' }
if ($xaml -notmatch 'DropShadowEffect Color="#04142D" BlurRadius="24" ShadowDepth="0" Opacity="0.42"') { $errors += 'VpnTipWindow.xaml : card shadow must be 0 24px 60px rgba(4,20,45,.42) (mockup)' }

# 4. Gradient header: #DEEBFB -> #EFF6FE, 46px icon circle + shield, title 18.5.
if ($xaml -notmatch '(?s)<LinearGradientBrush StartPoint="0,0" EndPoint="1,1">\s*<GradientStop Offset="0" Color="#DEEBFB"/>\s*<GradientStop Offset="0.78" Color="#EFF6FE"/>') { $errors += 'VpnTipWindow.xaml : header gradient must be #DEEBFB -> #EFF6FE (mockup)' }
if ($xaml -notmatch 'Width="46" Height="46" CornerRadius="23" Background="#FFFFFF"') { $errors += 'VpnTipWindow.xaml : icon circle must be 46px white (mockup)' }
if ($xaml -notmatch 'Data="\{StaticResource GeoShield\}" Fill="#0F6CBD" Width="25" Height="25"') { $errors += 'VpnTipWindow.xaml : shield icon must be 25px (mockup)' }
if ($xaml -notmatch 'x:Name="TitleText"[^>]*FontSize="18.5"') { $errors += 'VpnTipWindow.xaml : title must be 18.5px (mockup)' }

# 5. Message split: blank-line paragraphs + first-sentence split ('.' + '।').
if ($cs -notmatch 'Split\(new\[\] \{ "\\r\\n\\r\\n", "\\n\\n" \}') { $errors += 'VpnTipWindow.xaml.cs : message must split on its blank line (VPN card / no-guarantee note)' }
if ($cs -notmatch 'SplitFirstSentence') { $errors += 'VpnTipWindow.xaml.cs : block message must split off its first sentence (block msg / VPN card)' }
if ($cs -notmatch "c == '\.' \|\| c == '।'") { $errors += 'VpnTipWindow.xaml.cs : first-sentence split must handle ''.'' and the Bengali danda ''।'' (all four languages)' }

# 6. VPN card / note / Edge row / reason pill.
if ($xaml -notmatch 'Background="#EAF2FB" BorderBrush="#C4DFF8"') { $errors += 'VpnTipWindow.xaml : VPN card must be #EAF2FB / #C4DFF8 (mockup)' }
if ($xaml -notmatch 'Data="\{StaticResource GeoGlobe\}" Fill="#0F6CBD" Width="21" Height="21"') { $errors += 'VpnTipWindow.xaml : VPN card globe must be 21px blue (mockup)' }
if ($xaml -notmatch 'x:Name="NoteText" FontSize="13"') { $errors += 'VpnTipWindow.xaml : no-guarantee note must be 13px muted (mockup)' }
if ($xaml -notmatch 'Background="\{DynamicResource TintBgBrush\}" BorderBrush="\{DynamicResource LineBrush\}"') { $errors += 'VpnTipWindow.xaml : Edge row must be TintBgBrush / LineBrush (v0.44 item 5: the old hardcoded #F5F9FE / #E1EDF9 are light-theme-only and unreadable in dark mode)' }
if ($xaml -notmatch 'Background="\{DynamicResource AmberBrush\}"[^>]*>\s*<TextBlock Text="e"') { $errors += 'VpnTipWindow.xaml : Edge row badge must be the amber "e" circle' }
if ($xaml -notmatch 'Background="\{DynamicResource PillOrangeBgBrush\}" BorderBrush="#F5D48B"') { $errors += 'VpnTipWindow.xaml : reason pill must be PillOrangeBgBrush / #F5D48B (v0.44 item 5: the old hardcoded #FEF3E2 is light-theme-only)' }
if ($xaml -notmatch 'Foreground="\{DynamicResource PillOrangeFgBrush\}"') { $errors += 'VpnTipWindow.xaml : reason pill text must be PillOrangeFgBrush (v0.44 item 5: the old hardcoded #B45309 is light-theme-only)' }
if ($mw -notmatch 'reasonLabel: L\.T\("VpnTip_ReasonLabel"\)') { $errors += 'MainWindow.xaml.cs : block call must pass the VpnTip_ReasonLabel label ("Block ki wajah")' }

# 7. Buttons: Auto + * (Later auto LEFT, primary flex:1 RIGHT),
# MinHeight 47, primary gradient, both texts wrap, no fixed Width,
# no X button (the mockup has none).
if ($xaml -notmatch '(?s)<Grid Margin="0,17,0,0">\s*<Grid\.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="\*"/></Grid\.ColumnDefinitions>') { $errors += 'VpnTipWindow.xaml : buttons must be Auto + * (Later auto-width LEFT, primary flex:1 RIGHT — mockup)' }
if ($xaml -notmatch 'x:Name="SecondaryBtn" Grid.Column="0"') { $errors += 'VpnTipWindow.xaml : Later must be the LEFT button' }
if ($xaml -notmatch 'x:Name="PrimaryBtn" Grid.Column="1"') { $errors += 'VpnTipWindow.xaml : primary must be the RIGHT button' }
if (($xaml | Select-String -Pattern 'MinHeight="47"' -AllMatches).Matches.Count -lt 2) { $errors += 'VpnTipWindow.xaml : both buttons must be MinHeight 47 (mockup)' }
if ($xaml -notmatch '(?s)<GradientStop Offset="0" Color="#1B7FE0"/>\s*<GradientStop Offset="1" Color="#0F6CBD"/>') { $errors += 'VpnTipWindow.xaml : primary must be the gradient #1B7FE0 -> #0F6CBD (mockup)' }
if ($xaml -notmatch 'x:Name="SecondaryText" TextWrapping="Wrap"') { $errors += 'VpnTipWindow.xaml : Later text must wrap (the old cut-off bug)' }
if ($xaml -notmatch 'x:Name="PrimaryText" TextWrapping="Wrap"') { $errors += 'VpnTipWindow.xaml : primary text must wrap (the old cut-off bug)' }
if ($xaml -match 'x:Name="(Secondary|Primary)Btn"[^>]*Width="') { $errors += 'VpnTipWindow.xaml : buttons must have NO fixed Width (fixed width cut the text off)' }
if ($xaml -match 'CloseBtn') { $errors += 'VpnTipWindow.xaml : no X close button (the mockup has none — the buttons close it)' }

# 8. Position: 41px below centre, clamped to the work area.
if ($cs -notmatch 'BelowCenterOffset = 41') { $errors += 'VpnTipWindow.xaml.cs : BelowCenterOffset must be 41 (mockup scrim 108 top / 26 bottom -> (108-26)/2)' }
if ($cs -notmatch '\+ BelowCenterOffset') { $errors += 'VpnTipWindow.xaml.cs : position must add BelowCenterOffset to the centred Top' }
if ($cs -notmatch 'Math\.Max\(area\.Left \+ 8, Math\.Min\(Left, area\.Right - ActualWidth - 8\)\)') { $errors += 'VpnTipWindow.xaml.cs : position must clamp inside the work area' }

# 9. No host:port anywhere in the window.
foreach ($bad in 'ProxyHost', 'LastProxyTarget', 'ProxyPort') {
  if ($cs -match $bad -or $xaml -match $bad) { $errors += "VpnTipWindow : must never reference $bad (the proxy host:port is never shown)" }
}
if ($mw -notmatch 'sourcePill: BlockSourcePill\(ipMode\)') { $errors += 'MainWindow.xaml.cs : block call must pass the short Ip_* pill label (BlockSourcePill)' }
if ($mw -notmatch 'boldFragment: BlockSourceLabel\(ipMode\)') { $errors += 'MainWindow.xaml.cs : block call must pass the sentence fragment for bolding (BlockSourceLabel)' }

# 10. Frequency rules + copy keys + i18n.
if ($mw -notmatch 'LastVpnTipShownDate\.Date == DateTime\.Today') { $errors += 'MainWindow.xaml.cs : daily tip stamp check lost (the tip must stay once-a-day)' }
if ($mw -notmatch 'TotalMinutes < 30') { $errors += 'MainWindow.xaml.cs : 30-minute block throttle lost (one block event = one pop-up)' }
foreach ($k in 'Msg_VpnTip', 'Msg_BlockedVpnFmt', 'Msg_VpnEdgeLine', 'Btn_BlockedVpnOk', 'Btn_BlockedVpnLater', 'Btn_VpnTipOk') {
  if ($mw -notmatch [regex]::Escape($k)) { $errors += "MainWindow.xaml.cs : copy key $k no longer used (keys stay — the mockup changed the design, not the copy)" }
}
$counts = @{}
foreach ($lang in 'en', 'ur', 'bn', 'es') {
  $dict = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
  $counts[$lang] = ([regex]::Matches($dict, 'x:Key="')).Count
  if ($dict -notmatch 'x:Key="VpnTip_ReasonLabel"') { $errors += "Strings.$lang.xaml : VpnTip_ReasonLabel missing (the reason-row label)" }
}
if ($counts['en'] -ne $counts['ur'] -or $counts['en'] -ne $counts['bn'] -or $counts['en'] -ne $counts['es']) {
  $errors += "i18n counts differ: en=$($counts['en']) ur=$($counts['ur']) bn=$($counts['bn']) es=$($counts['es']) (must be equal)"
}
if ($counts['en'] -ne 826) { $errors += "i18n en count is $($counts['en']), expected 826 (814 + 12 v0.55 keys: Set_TwoFactorMode + Set_TwoFactorModeAuto + Set_TwoFactorModeManual + Set_TwoFactorModeNote + Log_TwoFactorManualFmt + Exp_TwoFactorKeyMissing + Exp_RecoveryCodeMissing + Title_TwoFactorModeTip + Msg_TwoFactorModeTip + Btn_TwoFactorModeSettings + Btn_TwoFactorModeLater + Log_StartupTimingFmt; 811 + 3 v0.52 keys: Log_StartedFmt + Log_TwoFactorNoButtonFmt + Log_TwoFactorDiagFmt; 809 + 2 v0.51 keys: Log_WaitingForFmt + Msg_BuiltinBlockFallbackGuidance; 807 + 2 v0.50 Items 9/10 keys: Bw_NoticeBanner + Verify_Notice; 800 + 7 v0.50 Item 3 keys: Lic_Deactivate + Lic_DeactivateTitle + Lic_DeactivateConfirm + Lic_DeactivateDone + Lic_DeactivateFailed + Lic_DeactivateNotBound + Lic_DeactivateNoKey; 795 + 5 v0.43 Item 15 keys: IpCountry_AutoDetect + IpCountry_DetectedFmt + IpCountry_FailedFmt + IpCountry_RandomFree + IpCountry_UnsupportedFmt; 791 v0.42 + 4 v0.43 Item 10 keys: Bw_DobNextBanner + Verify_DobNext + Log_LoadingWaitFmt + Log_DobNextFmt; 790 + Dash_SkipRecovery; 788 + 2 login-persist keys: Msg_OpenNoSavedLogin + Title_NoSavedLogin; 774 v0.41 + 14 v0.42 keys: Br_NotDetected re-added + Cr_DobRegen + Dash_CreateAccount + Dash_ExpAccounts + Dash_OpenLogs + F_Show + F_Hide + Mgr_PillAll + Mgr_PillActive + Mob_Address + Set_AutoFill + Set_ClearSession + Set_SepProfile + Set_LogosNote)" }

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-vpn-tip NEGATIVE TEST FAILED: script passed on the old (generic-dialog) pattern'; exit 1 }
  Write-Host "check-vpn-tip negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-vpn-tip FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-vpn-tip OK (approved-mockup premium window: 436px/radius 14/gradient header/VPN card/note/Edge row/amber pill/Auto+* buttons/min-height 47/41px below centre; no DialogService.Show; no host:port; frequency rules + copy keys + i18n 826x4 intact).'
