# License system gate (v0.20 — Shoaib, 2026-11-29: license-key
# activation + web dashboard, Supabase free tier, FORAN LOCK).
#
# Design: the app talks to Supabase ONLY through the four SECURITY
# DEFINER RPCs (activate_license / validate_license / heartbeat /
# deactivate_license) with the publishable (anon) key. Direct table reads are BLOCKED by
# RLS (anon gets 401) and there is NO service_role key anywhere —
# a service_role key in the shipped app would bypass RLS for anyone
# who decompiles it. The activated KEY lives ONLY in Windows
# Credential Manager (target OutlookAccountManager:license). The
# hardware id is a SHA256 hash — raw identifiers never leave the
# machine. Launch validates online; offline trusts a cached
# activation < 7 days old only. No key = activation window FIRST and
# no tab/function works until activated (FORAN LOCK — his explicit
# decision, no grace, he gives keys manually).
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. LicenseService.cs exists; ProjectUrl is the live Supabase URL;
#     AnonKey is present and is a publishable key (sb_publishable_).
#  2. No service_role key anywhere in src/ (any spelling) — the
#     publishable key is the ONLY Supabase credential in the app.
#  3. Only the four RPC names are called (activate_license /
#     validate_license / heartbeat / deactivate_license); no direct table REST
#     (/rest/v1/licenses, /devices, /installs, /usage_daily).
#  4. Credential target OutlookAccountManager:license exists
#     (LicenseTarget + SaveLicense + ReadLicense) and is used by
#     LicenseService (SaveStored / ReadStored).
#  5. Activation window exists (Views/ActivationWindow.xaml + .cs)
#     with KeyBox + Activate button + StatusText; MainWindow validates
#     on Loaded (EnsureLicensedAsync), gates ShowPage and
#     NavBuiltin_Click while unlicensed, and shuts down when the
#     activation window is dismissed without a key.
#  6. HWID is a SHA256 hash (SHA256 in LicenseService); offline grace
#     is exactly 7 days (TimeSpan.FromDays(7) + IsCacheFresh).
#  7. Heartbeat: 5-minute timer + final beat on close (Closed
#     handler calls SendHeartbeatAsync); InstallId setting exists.
#  8. i18n: all 41 Lic_* keys exist in all 4 languages; key counts
#     equal across en/ur/bn/es (769 each for v0.40 — 747 for v0.31
#     plus 19 v0.32 re-audit keys minus Br_NotDetected (removed v0.33, RE-ADDED v0.42)
#     plus Set_AboutDevelopedBy (v0.36 credit line):
#     Dash_Subtitle, Dash_QuickCreateTitle, Dash_QuickCreateSub,
#     Side_LicenseCountFmt, Set_StartupDashboard, Set_StartupLastTab,
#     Cr_BrowserIp, Set_TabAppearance, Set_ThemeDescLightBlue/Dark/
#     Green/Amber, Set_OpenBrowserOptions, Ph_SearchAccounts,
#     Ph_SearchLogs, Ph_ClientName, Ph_DisplayName, Ph_SaveLocation).
#  9. tests/LicenseTest runs green (dotnet run --project).
# 10. Activation key field: ALWAYS plain text (v0.23 — Shoaib's 0.22
#     live test: the 0.22 eye toggle ran but his screenshot STILL
#     showed dots — the toggle itself was the confusion). A license
#     key is not a password: there is NO PasswordBox and NO eye toggle
#     anywhere in the activation window — one TextBox (KeyBox), always
#     visible, with explicit theme-aware brushes (Foreground TextBrush,
#     Nunito pack URI (v0.43), SelectionBrush AmberBrush, SelectionTextBrush
#     White, CaretBrush TextBrush — v0.44 item 5: the old hardcoded
#     #0B2A5B / #0F6CBD were light-theme-only and invisible in dark mode)
#     and NO SelectAll anywhere (paste leaves the caret at
#     the end, no selection); ActivateAsync reads KeyBox.Text
#     directly (no GetKey swap, no ToggleKeyVisibility).
# 11. Proxy-aware client + real failure reasons (v0.21, Item 4 —
#     Shoaib's live test: internet connected, yet activation said
#     "No internet" — the old client used UseProxy = false while his
#     traffic goes through a proxy, and every failure mapped to
#     "offline"). The client follows the app's IP Mode (System =
#     system proxy, Custom = configured host/port + CredMan
#     credentials, Free = tested working free proxy); a failure
#     reports its REAL cause (timeout / dns / proxy_auth / tls /
#     server / connect_failed / network) and "offline" only when no
#     network interface is up; one retry on transient failures;
#     30 s per attempt. The activation window AND the MainWindow
#     license log show the same reason text (ReasonI18nKey).
#     v0.22: 'UseProxy = false' lives EXACTLY ONCE — the direct
#     fallback route inside BuildRouteList.
# 12. Multi-route fallback + sanitized detail + connection test
#     (v0.22 — his 0.21 live test STILL failed with "Network
#     error": VPN on failed AND VPN off on local IP failed too, so
#     it is the app's request path, not the VPN — or Firewall /
#     antivirus blocking the app while the browser is allowed).
#     The client tries routes in order, first success wins; the Free
#     configured route gets ONE attempt only (a dead free proxy must
#     not hold the chain up); every failure surfaces its sanitized
#     detail (route + exception text, proxy credentials stripped);
#     the activation window has a "Test connection" button showing
#     the CURRENT IP Mode + one line per route tried; when all routes
#     fail, the firewall hint shows (allow 'Outlook AM' in Windows
#     Firewall — hint only, the app never touches the firewall).
# 13. Route order + invalid-key guidance (v0.23 — his 0.22 live test:
#     the connection test showed his Apni Proxy returning 402 while
#     System + Direct reached the server, so the settings proxy must
#     NEVER be tried before the IP he is sitting on; and activation
#     still said Invalid key even after he deleted + re-created it).
#     BuildRouteList returns system -> direct -> configured, in that
#     order; the configured route is added ONLY when it is a real
#     proxy (Proxy != null) — a default handler is a duplicate of the
#     system route and is skipped. On reason "invalid" the window
#     shows the 3-step guidance (Lic_InvalidHelp) + the attempted key
#     exactly as sent (Lic_AttemptedKey, NormalizeKey); the attempted
#     key appears ONLY in the window's DetailText — never in
#     result.Detail / the logs (the key lives only in Credential
#     Manager). ShowsInvalidHelp pins the trigger.
#
# 14. Key field rebuild + live sent-key preview (v0.24 — his 0.23
#     live test: the key rendered ~7 rows tall, caret a tiny line).
#     KeyBox pins FontSize 18 + SemiBold + Height 48 + Padding 12,10
#     + explicit local Style (bare PART_ContentHost template) + all
#     explicit brushes; no hover tip anywhere in the window; format
#     hint + live preview (KeyPreviewText, updated on every keystroke
#     via KeyBox_TextChanged, NormalizeKey exactly as sent).
#
# 15. Empty status/detail lines collapse (v0.25 — his 0.24 live
#     test: ~65px of dead space between "Test connection" and the
#     "Without a key" note, pixel-measured from his screenshot.
#     An empty TextBlock still takes a full line height in WPF, so
#     StatusText + DetailText each held a line open even with no
#     text. Both carry an inline Style trigger: Text "" ->
#     Visibility Collapsed, so the note sits right under the buttons
#     until a real message appears.
#
# Negative test: run with -Negative. It mutates in-memory copies (the
# AnonKey line removed, a service_role string injected, the English
# Lic_Title key removed, a PasswordBox injected into the activation
# window, UseProxy flipped to false, a SelectAll call injected into
# the activation code-behind, the fallback route builder renamed) and
# expects the gate to catch every one (9 errors). If the mutated copy
# passes, the gate is blind and the negative test itself FAILS (exit 1).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'

$licKeys = @('Lic_Title', 'Lic_Prompt', 'Lic_Activate', 'Lic_Invalid',
  'Lic_InvalidHelp', 'Lic_AttemptedKey', 'Lic_KeyFormatHint', 'Lic_KeyPreview',
  'Lic_Revoked', 'Lic_Expired', 'Lic_LimitReached', 'Lic_Offline',
  'Lic_NotBound', 'Lic_Activating', 'Lic_StatusLabel', 'Lic_StatusActive',
  'Lic_StatusInactive', 'Lic_ChangeKey', 'Lic_CloseNote',
  'Lic_Timeout', 'Lic_Dns', 'Lic_ProxyAuth', 'Lic_Tls', 'Lic_Server',
  'Lic_ConnectFailed', 'Lic_Network',
  'Lic_TestConnection', 'Lic_Testing', 'Lic_ConnOk', 'Lic_RouteConfigured',
  'Lic_RouteSystem', 'Lic_RouteDirect', 'Lic_Detail', 'Lic_FirewallHint',
  'Lic_Deactivate', 'Lic_DeactivateTitle', 'Lic_DeactivateConfirm',
  'Lic_DeactivateDone', 'Lic_DeactivateFailed', 'Lic_DeactivateNotBound',
  'Lic_DeactivateNoKey')

function Test-License([string]$svc, [string]$cred, [string]$models,
  [string]$xaml, [string]$cs, [string]$actXaml, [string]$actCs,
  [string]$allSrc, [hashtable]$dicts, [string]$migration)
{
  $errors = @()

  # 1. Service + live project + publishable key.
  if ([string]::IsNullOrEmpty($svc)) { $errors += "Services/LicenseService.cs missing"; return $errors }
  if ($svc -notmatch 'ProjectUrl = "https://yqfkynhbwlxjslyetdpt\.supabase\.co"') {
    $errors += "LicenseService.cs : ProjectUrl must be the live Supabase project URL"
  }
  if ($svc -notmatch 'AnonKey = "sb_publishable_') {
    $errors += "LicenseService.cs : AnonKey must be the publishable (anon) key, never a service_role key"
  }

  # 2. No service_role key anywhere in the shipped source — checked
  # on COMMENT-STRIPPED code (the LicenseService header comments name
  # the ban; a comment must never trip this rule — 0.19 nav-ink lesson).
  $codeOnly = $allSrc -replace '(?m)^\s*//.*$', '' -replace '/\*[\s\S]*?\*/', '' -replace '<!--[\s\S]*?-->', ''
  foreach ($pat in 'service_role', 'serviceRole', 'service-role') {
    if ($codeOnly -match [regex]::Escape($pat)) {
      $errors += "src/ : '$pat' must never appear in the app source (it would bypass RLS for anyone who decompiles it)"
    }
  }

  # 3. RPCs only — no direct table REST.
  foreach ($rpc in 'activate_license', 'validate_license', 'heartbeat', 'deactivate_license') {
    if ($svc -notmatch [regex]::Escape($rpc)) { $errors += "LicenseService.cs : RPC '$rpc' missing" }
  }
  foreach ($t in 'rest/v1/licenses', 'rest/v1/devices', 'rest/v1/installs', 'rest/v1/usage_daily') {
    if ($svc -match [regex]::Escape($t)) { $errors += "LicenseService.cs : direct table REST '$t' is blocked by RLS — use the RPCs only" }
  }

  # 4. Credential Manager target.
  if ($cred -notmatch 'LicenseTarget => Prefix \+ "license"') {
    $errors += "CredentialService.cs : LicenseTarget must be OutlookAccountManager:license"
  }
  if ($cred -notmatch 'SaveLicense\(string json\)') { $errors += "CredentialService.cs : SaveLicense missing" }
  if ($cred -notmatch 'ReadLicense\(\)') { $errors += "CredentialService.cs : ReadLicense missing" }
  if ($svc -notmatch 'CredentialService\.SaveLicense' -or $svc -notmatch 'CredentialService\.ReadLicense') {
    $errors += "LicenseService.cs : must store/read the key via CredentialService (never settings.json / DB / logs)"
  }

  # 5. Activation window + MainWindow gating.
  if ([string]::IsNullOrEmpty($actXaml)) { $errors += "Views/ActivationWindow.xaml missing" }
  else {
    if ($actXaml -notmatch 'x:Name="KeyBox"') { $errors += "ActivationWindow.xaml : KeyBox missing" }
    if ($actXaml -notmatch 'x:Name="ActivateBtn"') { $errors += "ActivationWindow.xaml : ActivateBtn missing" }
    if ($actXaml -notmatch 'x:Name="StatusText"') { $errors += "ActivationWindow.xaml : StatusText missing" }
  }
  if ([string]::IsNullOrEmpty($actCs)) { $errors += "Views/ActivationWindow.xaml.cs missing" }
  elseif ($actCs -notmatch 'ActivateAsync') { $errors += "ActivationWindow.xaml.cs : must call LicenseService.ActivateAsync" }
  if ($cs -notmatch 'EnsureLicensedAsync\(\)') { $errors += "MainWindow.xaml.cs : EnsureLicensedAsync missing" }
  if ($cs -notmatch 'Loaded \+= MainWindow_Loaded_License') { $errors += "MainWindow.xaml.cs : license check must run on Loaded (activation window needs a visible owner)" }
  if ($cs -notmatch 'if \(!_licenseActivated && _initialized\)') { $errors += "MainWindow.xaml.cs : ShowPage must gate on !_licenseActivated" }
  if ($cs -notmatch 'NavBuiltin_Click[\s\S]{0,400}?if \(!_licenseActivated && _initialized\)') {
    $errors += "MainWindow.xaml.cs : NavBuiltin_Click must gate on !_licenseActivated (built-in browser is a function too)"
  }
  if ($cs -notmatch 'Application\.Current\.Shutdown\(\)') { $errors += "MainWindow.xaml.cs : dismissing activation without a key must shut the app down (FORAN LOCK)" }

  # 6. HWID hash + 7-day offline grace.
  if ($svc -notmatch 'SHA256') { $errors += "LicenseService.cs : HWID must be a SHA256 hash (raw identifiers never leave the machine)" }
  if ($svc -notmatch 'TimeSpan\.FromDays\(7\)') { $errors += "LicenseService.cs : offline grace must be exactly 7 days" }
  if ($svc -notmatch 'IsCacheFresh') { $errors += "LicenseService.cs : IsCacheFresh missing" }

  # 7. Heartbeat: 5-minute timer + close flush + InstallId.
  if ($cs -notmatch '_heartbeatTimer = new\(\) \{ Interval = TimeSpan\.FromMinutes\(5\) \}') {
    $errors += "MainWindow.xaml.cs : heartbeat timer must tick every 5 minutes"
  }
  if ($cs -notmatch 'SendHeartbeatAsync') { $errors += "MainWindow.xaml.cs : SendHeartbeatAsync missing (timer + close flush)" }
  if ($models -notmatch 'public string InstallId \{ get; set; \} = ""') {
    $errors += "Models.cs : AppSettings.InstallId missing (heartbeat install guid)"
  }

  # 8. i18n: all Lic_* keys in all 4 languages, counts equal.
  $counts = @{}
  foreach ($lang in 'en', 'ur', 'bn', 'es') {
    $dict = $dicts[$lang]
    foreach ($k in $licKeys) {
      if ($dict -notmatch [regex]::Escape("x:Key=`"$k`"")) { $errors += "Strings.$lang.xaml : key '$k' missing" }
    }
    $counts[$lang] = ([regex]::Matches($dict, 'x:Key="')).Count
  }
  if ($counts['en'] -ne $counts['ur'] -or $counts['en'] -ne $counts['bn'] -or $counts['en'] -ne $counts['es']) {
    $errors += "i18n counts differ: en=$($counts['en']) ur=$($counts['ur']) bn=$($counts['bn']) es=$($counts['es']) (must be equal)"
  }
  if ($counts['en'] -ne 826) { $errors += "i18n en count is $($counts['en']), expected 826 (814 + 12 v0.55 keys: Set_TwoFactorMode + Set_TwoFactorModeAuto + Set_TwoFactorModeManual + Set_TwoFactorModeNote + Log_TwoFactorManualFmt + Exp_TwoFactorKeyMissing + Exp_RecoveryCodeMissing + Title_TwoFactorModeTip + Msg_TwoFactorModeTip + Btn_TwoFactorModeSettings + Btn_TwoFactorModeLater + Log_StartupTimingFmt; 811 + 3 v0.52 keys: Log_StartedFmt + Log_TwoFactorNoButtonFmt + Log_TwoFactorDiagFmt; 809 + 2 v0.51 keys: Log_WaitingForFmt + Msg_BuiltinBlockFallbackGuidance; 807 + 2 v0.50 item 9 keys: Bw_NoticeBanner + Verify_Notice; 800 + 7 v0.50 item 3 deactivate keys: Lic_Deactivate + Lic_DeactivateTitle + Lic_DeactivateConfirm + Lic_DeactivateDone + Lic_DeactivateFailed + Lic_DeactivateNotBound + Lic_DeactivateNoKey. Old maths: 800 v0.49 = 795 + 5 v0.43 Item 15 keys: IpCountry_AutoDetect + IpCountry_DetectedFmt + IpCountry_FailedFmt + IpCountry_RandomFree + IpCountry_UnsupportedFmt; 791 v0.42 + 4 v0.43 Item 10 keys: Bw_DobNextBanner + Verify_DobNext + Log_LoadingWaitFmt + Log_DobNextFmt. Older: 790 + Dash_SkipRecovery; 788 + 2 login-persist keys: Msg_OpenNoSavedLogin + Title_NoSavedLogin; 774 v0.41 + 14 v0.42 keys: Br_NotDetected re-added + Cr_DobRegen + Dash_CreateAccount + Dash_ExpAccounts + Dash_OpenLogs + F_Show + F_Hide + Mgr_PillAll + Mgr_PillActive + Mob_Address + Set_AutoFill + Set_ClearSession + Set_SepProfile + Set_LogosNote. Older still: 747 v0.31 + 19 v0.32 re-audit keys - Br_NotDetected removed v0.33 + Set_AboutDevelopedBy v0.36 + Cr_FillMethodFmt + ExtWatchdog_Title + ExtWatchdog_MsgFmt v0.40 + Finish_Title + Finish_MessageFmt + Finish_CountdownFmt + Finish_Close + Finish_Stay v0.41: Dash_Subtitle, Dash_QuickCreateTitle, Dash_QuickCreateSub, Side_LicenseCountFmt, Set_StartupDashboard, Set_StartupLastTab, Cr_BrowserIp, Set_TabAppearance, Set_ThemeDescLightBlue/Dark/Green/Amber, Set_OpenBrowserOptions, Ph_SearchAccounts, Ph_SearchLogs, Ph_ClientName, Ph_DisplayName, Ph_SaveLocation)" }

  # 10. Activation key field: ALWAYS plain text, REBUILT (v0.24 —
  # Shoaib's 0.23 live test, pixel-measured from his screenshot: the
  # key text rendered ~7 rows tall while the prompt (13.5pt) in the
  # SAME window measured ~16 rows — the field's effective font was
  # ~40% of its declared 15pt, caret equally short. No transform or
  # scale exists in the window, so the cause sits in the inherited
  # global TextBox style/template chain — the field inherits NOTHING:
  # an explicit local Style (minimal template = bare PART_ContentHost)
  # detaches it from App.xaml, every text property is an explicit
  # local value (FontSize 18, SemiBold, Height 48, Padding 12,10,
  # Nunito pack URI (v0.43), Foreground TextBrush, SelectionBrush AmberBrush,
  # SelectionTextBrush White, CaretBrush TextBrush (v0.44 item 5: theme-aware,
  # the old hardcoded #0B2A5B / #0F6CBD were light-theme-only), the rounded border
  # is an explicit wrapping Border, and there is NO hover tip (the old
  # one overlapped the Activate button). A license key is not a
  # password: NO PasswordBox and NO eye toggle anywhere in the
  # activation window, and NO SelectAll anywhere (paste leaves the
  # caret at the end, no selection). ActivateAsync reads KeyBox.Text
  # directly (no GetKey swap, no ToggleKeyVisibility, no masked box
  # anywhere).
  if ($actXaml -match 'PasswordBox') { $errors += "ActivationWindow.xaml : PasswordBox must never appear — the key is always plain text (v0.23, masked mode removed)" }
  if ($actXaml -match 'KeyEyeBtn|GeoEye|KeyPassBox') { $errors += "ActivationWindow.xaml : eye toggle must never appear (KeyEyeBtn / GeoEye / KeyPassBox) — the key is always plain text (v0.23)" }
  if ($actXaml -match 'ToolTip') { $errors += "ActivationWindow.xaml : no hover tip anywhere in the window (v0.24 — the old tip overlapped the Activate button)" }
  $keyBlock = [regex]::Match($actXaml, 'x:Name="KeyBox"[\s\S]*?</TextBox>').Value
  if ([string]::IsNullOrEmpty($keyBlock)) { $errors += "ActivationWindow.xaml : KeyBox block not found" }
  else {
    if ($keyBlock -notmatch 'FontSize" Value="18"') { $errors += "ActivationWindow.xaml : KeyBox FontSize must be 18 (v0.24 rebuild — the field inherits nothing)" }
    if ($keyBlock -notmatch 'FontWeight" Value="SemiBold"') { $errors += "ActivationWindow.xaml : KeyBox FontWeight must be SemiBold (v0.24 rebuild)" }
    if ($keyBlock -notmatch 'FontFamily" Value="pack://application:,,,/Assets/Fonts/#Nunito"') { $errors += "ActivationWindow.xaml : KeyBox must pin FontFamily to the bundled Nunito pack URI (v0.43 — Segoe UI removed)" }
    if ($keyBlock -notmatch 'Foreground" Value="{DynamicResource TextBrush}"') { $errors += "ActivationWindow.xaml : KeyBox must pin Foreground to TextBrush (v0.44 item 5: the old hardcoded #0B2A5B is light-theme-only and invisible in dark mode)" }
    if ($keyBlock -notmatch 'SelectionBrush" Value="{DynamicResource AmberBrush}"') { $errors += "ActivationWindow.xaml : KeyBox must pin SelectionBrush to AmberBrush (v0.44 item 5: the old hardcoded #0F6CBD is light-theme-only)" }
    if ($keyBlock -notmatch 'SelectionTextBrush" Value="White"') { $errors += "ActivationWindow.xaml : KeyBox must pin SelectionTextBrush White" }
    if ($keyBlock -notmatch 'CaretBrush" Value="{DynamicResource TextBrush}"') { $errors += "ActivationWindow.xaml : KeyBox must pin CaretBrush to TextBrush (v0.44 item 5: the old hardcoded #0B2A5B is light-theme-only)" }
    if ($keyBlock -notmatch '<ControlTemplate TargetType="TextBox">') { $errors += "ActivationWindow.xaml : KeyBox must carry an explicit local template (v0.24 — detaches it from the App.xaml TextBox template)" }
    if ($keyBlock -notmatch 'PART_ContentHost') { $errors += "ActivationWindow.xaml : KeyBox template must host PART_ContentHost (the text surface)" }
  }
  if ($actXaml -notmatch 'x:Name="KeyBox"[^>]*Height="48"') { $errors += "ActivationWindow.xaml : KeyBox Height must be 48 (v0.24 rebuild)" }
  if ($actXaml -notmatch 'x:Name="KeyBox"[^>]*Padding="12,10"') { $errors += "ActivationWindow.xaml : KeyBox Padding must be 12,10 (v0.24 rebuild)" }
  if ($actXaml -match 'x:Name="KeyBox"[^>]*Visibility="Collapsed"') {
    $errors += "ActivationWindow.xaml : KeyBox must be VISIBLE (the pasted key must be readable)"
  }
  if ($actCs -match 'SelectAll') { $errors += "ActivationWindow.xaml.cs : SelectAll must never appear — paste leaves the caret at the end with NO selection" }
  if ($actCs -match 'ToggleKeyVisibility|GetKey\(\)|KeyPassBox') { $errors += "ActivationWindow.xaml.cs : eye-toggle code must never appear (ToggleKeyVisibility / GetKey / KeyPassBox)" }
  if ($actCs -notmatch 'var key = KeyBox\.Text;') { $errors += "ActivationWindow.xaml.cs : ActivateAsync must read the key straight from KeyBox.Text" }

  # 11. Proxy-aware client + real failure reasons (v0.21, Item 4).
  # v0.22: 'UseProxy = false' exists EXACTLY ONCE — the direct
  # fallback route inside BuildRouteList. The old static client
  # (direct always, proxy bypassed) is gone for good; a second
  # occurrence means some path bypasses the proxy again.
  if ($svc -match 'private static readonly HttpClient') {
    $errors += "LicenseService.cs : a static HttpClient must never appear — the handler depends on the live IP Mode (per-attempt fresh client)"
  }
  $directFalse = ([regex]::Matches($svc, 'UseProxy = false')).Count
  if ($directFalse -ne 1) {
    $errors += "LicenseService.cs : 'UseProxy = false' must appear exactly once (the direct fallback route) — found $directFalse"
  }
  if ($svc -notmatch 'BuildRouteList[\s\S]{0,2000}?UseProxy = false') {
    $errors += "LicenseService.cs : 'UseProxy = false' must sit inside BuildRouteList (the direct fallback route only)"
  }
  if ($svc -notmatch 'RequestTimeout = TimeSpan\.FromSeconds\(30\)') {
    $errors += "LicenseService.cs : RequestTimeout must be 30 s per attempt (15 s was too short on a slow network)"
  }
  if ($svc -notmatch 'SettingsProvider') {
    $errors += "LicenseService.cs : SettingsProvider missing — the client cannot read the app's IP Mode without it"
  }
  if ($svc -notmatch 'settings\?\.IpMode') {
    $errors += "LicenseService.cs : must read the IP Mode from settings (System / Custom / Free)"
  }
  if ($svc -notmatch 'ProxyModes\.Custom' -or $svc -notmatch 'ProxyModes\.Free') {
    $errors += "LicenseService.cs : must handle the Custom AND Free proxy modes (System is the default handler)"
  }
  if ($svc -notmatch 'ProxyService\.NormalizeProxyArg' -or $svc -notmatch 'ProxyService\.BuildProxyArg') {
    $errors += "LicenseService.cs : Custom proxy must be built via ProxyService.NormalizeProxyArg/BuildProxyArg (same format as the browser path)"
  }
  if ($svc -notmatch 'CredentialService\.Read\("Proxy:"') {
    $errors += "LicenseService.cs : Custom proxy credentials must come from Credential Manager (target 'Proxy:<host>:<user>'), never settings/logs"
  }
  if ($svc -notmatch 'ProxyService\.GetWorkingFreeProxyAsync') {
    $errors += "LicenseService.cs : Free mode must use ProxyService.GetWorkingFreeProxyAsync (same tested selection as the browser path)"
  }
  if ($svc -notmatch 'internal static HttpClientHandler BuildHandler\(string\? proxyArg') {
    $errors += "LicenseService.cs : BuildHandler(proxyArg, user, pass) missing (pure handler builder, unit-tested)"
  }
  if ($svc -notmatch 'WebProxy\.Credentials') {
    $errors += "LicenseService.cs : proxy credentials must travel via WebProxy.Credentials (never in the URI — .NET ignores URI userinfo)"
  }
  if ($svc -notmatch 'MapFailureReason') {
    $errors += "LicenseService.cs : MapFailureReason missing — every failure must name its real cause"
  }
  foreach ($reason in @('"timeout"', '"dns"', '"proxy_auth"', '"tls"', '"server"', '"connect_failed"', '"network"', '"offline"')) {
    if ($svc -notmatch [regex]::Escape($reason)) { $errors += "LicenseService.cs : failure reason $reason missing from MapFailureReason" }
  }
  if ($svc -notmatch 'SocketError\.HostNotFound') {
    $errors += "LicenseService.cs : MapFailureReason must map SocketError.HostNotFound to dns"
  }
  if ($svc -notmatch 'HttpStatusCode\.ProxyAuthenticationRequired') {
    $errors += "LicenseService.cs : MapFailureReason must map HTTP 407 to proxy_auth"
  }
  if ($svc -notmatch 'HasNetworkInterface') {
    $errors += "LicenseService.cs : HasNetworkInterface missing — 'offline' is only true when no interface is up"
  }
  if ($svc -notmatch 'IsTransientReason') {
    $errors += "LicenseService.cs : IsTransientReason missing (retry set)"
  }
  if ($svc -notmatch 'maxAttempts' -or $svc -notmatch 'Task\.Delay\(1000\)') {
    $errors += "LicenseService.cs : TryRoutesAsync must retry once on transient failures (maxAttempts, 1 s pause)"
  }
  if ($svc -notmatch 'ReasonI18nKey') {
    $errors += "LicenseService.cs : ReasonI18nKey missing (one reason -> i18n key map for the window + the log)"
  }
  if ($actCs -notmatch 'ReasonI18nKey') {
    $errors += "ActivationWindow.xaml.cs : ReasonText must use LicenseService.ReasonI18nKey (same text as the log)"
  }
  if ($cs -notmatch 'License check failed') {
    $errors += "MainWindow.xaml.cs : a failed license check must be logged with its real reason ('License check failed (...)')"
  }
  if ($cs -notmatch '_license\.SettingsProvider = \(\) => _settings\.Current;') {
    $errors += "MainWindow.xaml.cs : must wire _license.SettingsProvider to the live settings (or the client never sees the IP Mode)"
  }

  # 12. Multi-route fallback + sanitized detail + connection test
  # (v0.22 — his 0.21 live test STILL failed with "Network error":
  # one route is not enough when VPN / proxy / local IP all behave
  # differently, and the real exception was still hidden. His
  # evidence: VPN on failed, VPN off on local IP ALSO failed — so
  # it is not the VPN, it is the app's request path (or Firewall /
  # antivirus blocking the app while the browser is allowed).
  if ($svc -notmatch 'BuildRouteHandlersAsync') { $errors += "LicenseService.cs : BuildRouteHandlersAsync missing (configured + system + direct routes)" }
  if ($svc -notmatch 'internal static List<RouteHandler> BuildRouteList') { $errors += "LicenseService.cs : BuildRouteList missing (pure route list, unit-tested)" }
  if ($svc -notmatch 'internal async Task<string> TryRoutesAsync') { $errors += "LicenseService.cs : TryRoutesAsync missing (fallback loop, unit-tested)" }
  if ($svc -notmatch 'LastAllRoutesFailed') { $errors += "LicenseService.cs : LastAllRoutesFailed missing (all-routes-failed flag for the firewall hint)" }
  if ($svc -notmatch 'LastFailureDetail') { $errors += "LicenseService.cs : LastFailureDetail missing (sanitized detail for the window + log)" }
  if ($svc -notmatch 'internal static string SanitizeDetail') { $errors += "LicenseService.cs : SanitizeDetail missing (proxy credentials must never reach the UI or logs)" }
  if ($svc -notmatch 'public async Task<List<RouteTestResult>> TestConnectionAsync') { $errors += "LicenseService.cs : TestConnectionAsync missing (per-route connection test)" }
  if ($svc -notmatch 'ConnectionTestTimeout = TimeSpan\.FromSeconds\(10\)') { $errors += "LicenseService.cs : ConnectionTestTimeout must be 10 s per route" }
  if ($svc -notmatch 'RouteI18nKey') { $errors += "LicenseService.cs : RouteI18nKey missing (route -> i18n key map)" }
  if ($svc -notmatch 'IpModeI18nKey') { $errors += "LicenseService.cs : IpModeI18nKey missing (IP Mode -> label key map for the test header)" }
  if ($svc -notmatch 'maxAttempts') { $errors += "LicenseService.cs : the Free configured route must get ONE attempt only (a dead free proxy must not hold the chain up)" }
  if ($actXaml -notmatch 'x:Name="TestConnBtn"') { $errors += "ActivationWindow.xaml : TestConnBtn (connection test) missing" }
  if ($actXaml -notmatch 'x:Name="DetailText"') { $errors += "ActivationWindow.xaml : DetailText missing (sanitized failure detail)" }
  if ($actCs -notmatch 'TestConnBtn_Click') { $errors += "ActivationWindow.xaml.cs : TestConnBtn_Click missing" }
  if ($actCs -notmatch 'result\.Detail') { $errors += "ActivationWindow.xaml.cs : ActivateAsync must show result.Detail (the real failure text)" }
  if ($actCs -notmatch 'Lic_FirewallHint') { $errors += "ActivationWindow.xaml.cs : the firewall hint (Lic_FirewallHint) must show when all routes fail" }
  if ($actCs -notmatch 'IpModeI18nKey') { $errors += "ActivationWindow.xaml.cs : connection test must show the CURRENT IP Mode (IpModeI18nKey)" }
  if ($cs -notmatch 'LastAllRoutesFailed') { $errors += "MainWindow.xaml.cs : the license log must note LastAllRoutesFailed (firewall hint in the log too)" }

  # 13. Route order: LOCAL IP first, settings proxy LAST (v0.23 —
  # his explicit instruction after the 0.22 test: the connection test
  # showed his Apni Proxy returning 402 while System + Direct
  # reached the server, so the settings proxy must NEVER be tried
  # before the IP he is sitting on).
  $brl = [regex]::Match($svc, 'internal static List<RouteHandler> BuildRouteList[\s\S]*?\n    \}').Value
  if ([string]::IsNullOrEmpty($brl)) {
    $errors += "LicenseService.cs : BuildRouteList missing (route order cannot be pinned)"
  }
  else {
    $iSys = $brl.IndexOf('"system"'); $iDir = $brl.IndexOf('"direct"'); $iCfg = $brl.IndexOf('"configured"')
    if ($iSys -lt 0 -or $iDir -lt 0 -or $iCfg -lt 0 -or -not ($iSys -lt $iDir -and $iDir -lt $iCfg)) {
      $errors += "LicenseService.cs : BuildRouteList order must be system -> direct -> configured (local IP first, settings proxy last)"
    }
    if ($brl -notmatch 'if \(configured\.Proxy != null\)') {
      $errors += "LicenseService.cs : BuildRouteList must add the configured route only when it is a real proxy (Proxy != null)"
    }
  }
  # "Invalid key" guidance (v0.23 — his 0.22 test: server reached,
  # activation still said Invalid key, even after he deleted +
  # re-created it): the window shows the 3-step guidance
  # (Lic_InvalidHelp) + the attempted key exactly as sent
  # (Lic_AttemptedKey, NormalizeKey).
  if ($svc -notmatch 'internal static bool ShowsInvalidHelp\(string reason\)') { $errors += "LicenseService.cs : ShowsInvalidHelp missing (invalid-guidance trigger)" }
  if ($actCs -notmatch 'ShowsInvalidHelp\(result\.Reason\)') { $errors += "ActivationWindow.xaml.cs : must use LicenseService.ShowsInvalidHelp(result.Reason) for the invalid guidance" }
  if ($actCs -notmatch 'Lic_InvalidHelp') { $errors += "ActivationWindow.xaml.cs : must show Lic_InvalidHelp (3-step guidance) on an invalid key" }
  if ($actCs -notmatch 'Lic_AttemptedKey') { $errors += "ActivationWindow.xaml.cs : must show Lic_AttemptedKey (the key exactly as sent) on an invalid key" }
  if ($actCs -notmatch 'NormalizeKey\(key\)') { $errors += "ActivationWindow.xaml.cs : attempted key must be LicenseService.NormalizeKey(key) (exactly as sent)" }
  # The attempted key must NEVER reach the service or the logs: the
  # MainWindow license log prints result.Detail, so the key is built
  # in the window only. "AttemptedKey" (camelCase) must not appear in
  # LicenseService.cs at all.
  if ($svc -match 'AttemptedKey') { $errors += "LicenseService.cs : the attempted key must never pass through the service (logs stay key-free — window only)" }

  # 14. Key field rebuild + live sent-key preview (v0.24 — his 0.23
  # live test: the key rendered ~7 rows tall and the caret was a tiny
  # line, so he could not read what he pasted and could not tell WHY
  # activation said Invalid key). Under the field: a format hint
  # (Lic_KeyFormatHint) + a live preview (KeyPreviewText) of the key
  # exactly as it will be sent (NormalizeKey — trim + upper-case),
  # updated on every keystroke (KeyBox_TextChanged), so he can compare
  # it character-by-character with the dashboard BEFORE activating.
  # The preview is window-only screen text — it never reaches the
  # service or the logs (same standing rule as the attempted key).
  if ($actXaml -notmatch 'x:Name="KeyPreviewText"') { $errors += "ActivationWindow.xaml : KeyPreviewText missing (live preview of the key exactly as it will be sent)" }
  if ($actXaml -notmatch 'Lic_KeyFormatHint') { $errors += "ActivationWindow.xaml : format hint missing (Lic_KeyFormatHint under the field)" }
  if ($actCs -notmatch 'KeyBox_TextChanged') { $errors += "ActivationWindow.xaml.cs : KeyBox_TextChanged missing (preview must update on every keystroke)" }
  if ($actCs -notmatch 'Lic_KeyPreview') { $errors += "ActivationWindow.xaml.cs : preview must show Lic_KeyPreview (label for the key exactly as it will be sent)" }
  if ($actCs -notmatch 'NormalizeKey\(KeyBox\.Text\)') { $errors += "ActivationWindow.xaml.cs : preview must be LicenseService.NormalizeKey(KeyBox.Text) (exactly as sent)" }

  # 15. Empty status/detail lines collapse (v0.25 — his 0.24 live
  # test: ~65px of dead space between "Test connection" and the
  # "Without a key" note. An empty TextBlock still takes a full line
  # height in WPF, so StatusText + DetailText each held a line open
  # even with no text. Both carry an inline Style trigger: Text ""
  # -> Visibility Collapsed, so the note sits right under the
  # buttons until a real message appears.
  foreach ($tb in 'StatusText','DetailText') {
    $blk = [regex]::Match($actXaml, 'x:Name="' + $tb + '"[\s\S]*?</TextBlock>').Value
    if ([string]::IsNullOrEmpty($blk)) { $errors += "ActivationWindow.xaml : $tb block not found" }
    elseif ($blk -notmatch '<Trigger Property="Text" Value="">[\s\S]*?<Setter Property="Visibility" Value="Collapsed"/>') {
      $errors += "ActivationWindow.xaml : $tb must collapse when empty (Style trigger Text '' -> Visibility Collapsed, v0.25 — empty lines held ~65px of dead space)"
    }
  }

  # 16. Key deactivation (v0.50 item 3 — his 12:02 EST order: the user
  # deactivates BEFORE reinstalling Windows, otherwise the old hardware
  # id stays bound and re-activation fails "limit_reached"). Server:
  # migration 3 RPC deactivate_license(p_key, p_hwid) SECURITY DEFINER
  # deletes the matching devices row; the app wipes the local cached
  # activation ONLY after the server confirms (DeleteLicense runs after
  # result.Ok — never before, never on failure). Server unreachable /
  # RPC missing (migration never run — Postgres 42883) → loud message,
  # everything stays as-is. The key itself is never deleted — only this
  # device's binding row.
  if ([string]::IsNullOrEmpty($migration)) { $errors += "docs/supabase-migration-deactivate-license.sql missing (migration 3 — the deactivate_license RPC; Shoaib runs it in the Supabase SQL Editor like migration 2)" }
  else {
    if ($migration -notmatch 'deactivate_license\(p_key text, p_hwid text\)') { $errors += "migration 3 : deactivate_license(p_key text, p_hwid text) missing" }
    if ($migration -notmatch 'security definer') { $errors += "migration 3 : deactivate_license must be SECURITY DEFINER (anon cannot delete from devices directly — RLS)" }
    if ($migration -notmatch 'delete from public\.devices where public\.devices\.license_id') { $errors += "migration 3 : must delete the matching devices row (public.devices.license_id qualified — migration 2 lesson, Postgres 42702)" }
    if ($migration -notmatch "not_bound") { $errors += "migration 3 : must return 'not_bound' when no device row matches (nothing to free)" }
  }
  if ($svc -notmatch 'public async Task<DeactivateResult> DeactivateAsync\(\)') { $errors += "LicenseService.cs : DeactivateAsync() missing (v0.50 item 3)" }
  if ($svc -notmatch 'CallRpcAsync\("deactivate_license"') { $errors += "LicenseService.cs : DeactivateAsync must call the deactivate_license RPC" }
  if ($svc -notmatch 'internal static DeactivateResult ParseDeactivateResponse') { $errors += "LicenseService.cs : ParseDeactivateResponse missing (one-row ok/reason parser, unit-tested)" }
  if ($svc -notmatch 'DeactivateResult\(bool Ok, string Reason') { $errors += "LicenseService.cs : DeactivateResult record missing" }
  $deact = ([regex]::Match($svc, 'public async Task<DeactivateResult> DeactivateAsync\(\)[\s\S]*?\n    \}')).Value
  if ([string]::IsNullOrEmpty($deact)) { $errors += "LicenseService.cs : DeactivateAsync body not found" }
  else {
    if ($deact -notmatch 'not_activated') { $errors += "LicenseService.cs : DeactivateAsync must return 'not_activated' when nothing is stored" }
    $okIdx = $deact.IndexOf('if (result.Ok)')
    $delIdx = $deact.IndexOf('CredentialService.DeleteLicense()')
    if ($okIdx -lt 0 -or $delIdx -lt 0) { $errors += "LicenseService.cs : DeactivateAsync must wipe the local cache (DeleteLicense) only after the server confirms (if (result.Ok))" }
    elseif ($delIdx -lt $okIdx) { $errors += "LicenseService.cs : DeleteLicense must come AFTER the server-ok check — wiping before confirmation would strand the user with a bound key and no local key" }
    if ($deact -notmatch 'MapFailureReason') { $errors += "LicenseService.cs : DeactivateAsync must map network failures to their real reason (MapFailureReason — server unreachable is not silent)" }
  }
  $aboutIdx = $xaml.IndexOf('SettingsTabAbout')
  if ($aboutIdx -lt 0) { $errors += "MainWindow.xaml : SettingsTabAbout not found (Deactivate button lives there)" }
  else {
    $about = $xaml.Substring($aboutIdx)
    if ($about -notmatch 'x:Name="LicenseDeactivateKeyBtn"') { $errors += "MainWindow.xaml : LicenseDeactivateKeyBtn missing from About (v0.50 item 3 — next to Change Key)" }
    if ($about -notmatch 'Content="\{DynamicResource Lic_Deactivate\}"') { $errors += "MainWindow.xaml : Deactivate button must show Lic_Deactivate (i18n, not a hardcoded label)" }
    if ($about -notmatch 'Click="LicenseDeactivateKeyBtn_Click"') { $errors += "MainWindow.xaml : Deactivate button must wire Click=LicenseDeactivateKeyBtn_Click" }
  }
  if ($cs -notmatch 'private async void LicenseDeactivateKeyBtn_Click') { $errors += "MainWindow.xaml.cs : LicenseDeactivateKeyBtn_Click handler missing" }
  else {
    if ($cs -notmatch 'DialogService\.Confirm\(L\.T\("Lic_DeactivateConfirm"\)') { $errors += "MainWindow.xaml.cs : deactivation must ask first (DialogService.Confirm, Lic_DeactivateConfirm)" }
    if ($cs -notmatch '_license\.DeactivateAsync\(\)') { $errors += "MainWindow.xaml.cs : handler must call _license.DeactivateAsync()" }
    if ($cs -notmatch '_licenseActivated = false;[\s\S]{0,200}?RefreshLicenseStatus\(\)') { $errors += "MainWindow.xaml.cs : on deactivate success the app must become unlicensed again (_licenseActivated = false + RefreshLicenseStatus)" }
    if ($cs -notmatch 'DialogService\.ShowError\(failText, L\.T\("Lic_DeactivateTitle"\)\)') { $errors += "MainWindow.xaml.cs : a failed deactivation must show a loud error (ShowError + Lic_DeactivateTitle) — nothing changes silently" }
    if ($cs -notmatch 'LicenseDeactivateKeyBtn\.IsEnabled = stored != null') { $errors += "MainWindow.xaml.cs : Deactivate must be disabled while no key is active (RefreshLicenseStatus sets IsEnabled = stored != null)" }
    if ($cs -notmatch 'Lic_DeactivateNotBound') { $errors += "MainWindow.xaml.cs : the not_bound outcome must show Lic_DeactivateNotBound (the device row was already gone)" }
  }

  return $errors
}

function Read-File([string]$p) { if (Test-Path $p) { return Get-Content -Raw $p } return '' }

$svcPath = Join-Path $src 'Services\LicenseService.cs'
$svc = Read-File $svcPath
$cred = Read-File (Join-Path $src 'Services\CredentialService.cs')
$models = Read-File (Join-Path $src 'Models\Models.cs')
$xaml = Read-File (Join-Path $src 'MainWindow.xaml')
$cs = Read-File (Join-Path $src 'MainWindow.xaml.cs')
$actXaml = Read-File (Join-Path $src 'Views\ActivationWindow.xaml')
$actCs = Read-File (Join-Path $src 'Views\ActivationWindow.xaml.cs')
$allSrc = (Get-ChildItem -Recurse -File $src -Include *.cs, *.xaml |
  Where-Object { $_.FullName -notmatch '[\\/]bin[\\/]' -and $_.FullName -notmatch '[\\/]obj[\\/]' } |
  ForEach-Object { Get-Content -Raw $_.FullName }) -join "`n"
$dicts = @{}
foreach ($lang in 'en', 'ur', 'bn', 'es') { $dicts[$lang] = Get-Content -Raw (Join-Path $src "Strings\Strings.$lang.xaml") }
$migration = Read-File (Join-Path $Root 'docs\supabase-migration-deactivate-license.sql')

if ($Negative) {
  # Mutate IN-MEMORY copies and run the SAME checks — the gate must
  # catch every mutation (>= 3 errors). Disk is never touched.
  $negSvc = $svc -replace 'AnonKey = "sb_publishable_[^"]*"', 'AnonKey = ""'
  # Injected as CODE (a string literal), not a comment — rule 2
  # checks comment-stripped code, so a comment injection would be
  # stripped and the negative would prove nothing.
  $negAll = $allSrc + "`nvar leaked = `"service_role`";"
  $negDicts = @{}
  foreach ($lang in 'en', 'ur', 'bn', 'es') { $negDicts[$lang] = $dicts[$lang] }
  $negDicts['en'] = $dicts['en'] -replace '  <system:String x:Key="Lic_Title">[^<]*</system:String>\r?\n', ''
  # v0.23: a PasswordBox injected into the activation window (masked
  # mode is gone — the key is always plain text).
  $negActXaml = $actXaml + "`n<PasswordBox x:Name=`"KeyPassBox`" Visibility=`"Collapsed`" />"
  # v0.24: the KeyBox font shrunk back to 15 (the 0.23 failure — the
  # field must pin FontSize 18 in its own local Style).
  $negActXaml = $negActXaml -replace 'FontSize" Value="18"', 'FontSize" Value="15"'
  $negSvc = $negSvc -replace 'UseProxy = true', 'UseProxy = false'
  # v0.22: a real SelectAll call injected into the activation
  # code-behind (the Loaded focus line) + the fallback route builder
  # renamed so the multi-route pin has nothing to hold on to.
  $negActCs = $actCs -replace 'KeyBox\.Focus\(\);', 'KeyBox.Focus(); KeyBox.SelectAll();'
  $negSvc = $negSvc -replace 'BuildRouteHandlersAsync', 'BuildRouteHandlerAsync'
  # v0.25: the empty-text collapse trigger broken (StatusText no
  # longer collapses when empty — the dead space comes back).
  $negActXaml = $negActXaml -replace '<Trigger Property="Text" Value="">', '<Trigger Property="Text" Value="NEVER">'
  # v0.50 item 3: DeactivateAsync renamed away (the RPC call is gone)
  # + the Deactivate button renamed away from About.
  $negSvc = $negSvc -replace 'DeactivateAsync', 'DeactivateAsyncX'
  $negXaml = $xaml -replace 'x:Name="LicenseDeactivateKeyBtn"', 'x:Name="LicenseDeactivateKeyBtnX"'
  $negErrors = Test-License $negSvc $cred $models $negXaml $cs $negActXaml $negActCs $negAll $negDicts $migration
  $caught = 0
  if ($negErrors -match 'AnonKey must be the publishable') { $caught++ }
  if ($negErrors -match "service_role") { $caught++ }
  if ($negErrors -match "key 'Lic_Title' missing") { $caught++ }
  if ($negErrors -match "PasswordBox must never appear") { $caught++ }
  if ($negErrors -match "UseProxy = false") { $caught++ }
  if ($negErrors -match "SelectAll") { $caught++ }
  if ($negErrors -match "BuildRouteHandlersAsync") { $caught++ }
  if ($negErrors -match "KeyBox FontSize") { $caught++ }
  if ($negErrors -match "collapse when empty") { $caught++ }
  if ($negErrors -match "DeactivateAsync\(\) missing") { $caught++ }
  if ($negErrors -match "LicenseDeactivateKeyBtn missing from About") { $caught++ }
  if ($caught -ne 11) {
    Write-Host "check-license NEGATIVE FAILED: only $caught/11 mutations caught"
    $negErrors | ForEach-Object { Write-Host "  - $_" }
    exit 1
  }
  Write-Host "check-license NEGATIVE OK: all 11 mutations caught (AnonKey removal, service_role injection, Lic_Title removal, PasswordBox injection, UseProxy flipped to false, SelectAll injection, BuildRouteHandlersAsync rename, KeyBox FontSize shrunk to 15, empty-text collapse trigger broken, DeactivateAsync renamed away, Deactivate button renamed away)"
  exit 0
}

$errors = Test-License $svc $cred $models $xaml $cs $actXaml $actCs $allSrc $dicts $migration

# 9. LicenseTest runs green (real service code, not a duplicate).
$testOut = & dotnet run --project (Join-Path $Root 'tests\LicenseTest\LicenseTest.csproj') -c Release 2>&1 | Out-String
if ($LASTEXITCODE -ne 0) { $errors += "tests/LicenseTest FAILED (see output above)`n$testOut" }
elseif ($testOut -notmatch 'LicenseTest OK') { $errors += "tests/LicenseTest did not report OK`n$testOut" }

# 9b. Deactivate JS test runs green (v0.50 item 3 — pins the migration,
# the service order (wipe-after-confirm), the About button + handler
# and the 7 new i18n keys; fail-before proven on the v0.49 tree).
$jsOut = & node (Join-Path $Root 'scripts\test-v050-deactivate.js') 2>&1 | Out-String
if ($LASTEXITCODE -ne 0) { $errors += "scripts/test-v050-deactivate.js FAILED (see output above)`n$jsOut" }
elseif ($jsOut -notmatch 'ALL PASS') { $errors += "scripts/test-v050-deactivate.js did not print ALL PASS`n$jsOut" }

if ($errors.Count -gt 0) {
  Write-Host "check-license FAILED:"
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-license OK (service + no service_role + RPC-only (4 incl. deactivate_license) + CredMan target + activation gate + HWID hash + 7-day grace + heartbeat + i18n 826x4 + LicenseTest green + key always plain text, no masked mode, no eye toggle + rebuilt key field (FontSize 18, local Style, no hover tip) + live sent-key preview + empty status/detail lines collapse + explicit key-box brushes + no SelectAll + proxy-aware client with real failure reasons + one retry + 30 s timeout + multi-route fallback + sanitized detail + connection test + firewall hint + route order system/direct/configured + invalid-key guidance + attempted key window-only + key deactivation (migration 3 RPC, wipe-after-confirm, confirm dialog, loud failure))"
