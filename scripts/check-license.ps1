# License system gate (v0.20 — Shoaib, 2026-11-29: license-key
# activation + web dashboard, Supabase free tier, FORAN LOCK).
#
# Design: the app talks to Supabase ONLY through the three SECURITY
# DEFINER RPCs (activate_license / validate_license / heartbeat)
# with the publishable (anon) key. Direct table reads are BLOCKED by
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
#  3. Only the three RPC names are called (activate_license /
#     validate_license / heartbeat); no direct table REST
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
#  8. i18n: all 24 Lic_* keys exist in all 4 languages; key counts
#     equal across en/ur/bn/es (729 each for v0.21 — 722 + 7 new
#     failure-reason keys for Item 4 below).
#  9. tests/LicenseTest runs green (dotnet run --project).
# 10. Activation key field is VISIBLE by default (v0.21 — Shoaib's 0.20
#     live test: the pasted key showed only as a thin dashed line, he
#     could not read what he pasted). Eye toggle (KeyEyeBtn, drawn
#     GeoEye / GeoEyeSlash Paths — never a font glyph) swaps a visible
#     TextBox (KeyBox, default) with a masked PasswordBox (KeyPassBox,
#     collapsed by default); code-behind reads via GetKey() and
#     toggles via ToggleKeyVisibility().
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
#
# Negative test: run with -Negative. It mutates in-memory copies (the
# AnonKey line removed, a service_role string injected, the English
# Lic_Title key removed, the activation eye toggle renamed, UseProxy
# flipped to false) and expects the gate to catch every one (5
# errors). If the mutated copy passes, the gate is blind and the
# negative test itself FAILS (exit 1).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'

$licKeys = @('Lic_Title', 'Lic_Prompt', 'Lic_Activate', 'Lic_Invalid',
  'Lic_Revoked', 'Lic_Expired', 'Lic_LimitReached', 'Lic_Offline',
  'Lic_NotBound', 'Lic_Activating', 'Lic_StatusLabel', 'Lic_StatusActive',
  'Lic_StatusInactive', 'Lic_ChangeKey', 'Lic_CloseNote',
  'Lic_ShowKey', 'Lic_HideKey',
  'Lic_Timeout', 'Lic_Dns', 'Lic_ProxyAuth', 'Lic_Tls', 'Lic_Server',
  'Lic_ConnectFailed', 'Lic_Network')

function Test-License([string]$svc, [string]$cred, [string]$models,
  [string]$xaml, [string]$cs, [string]$actXaml, [string]$actCs,
  [string]$allSrc, [hashtable]$dicts)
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
  foreach ($rpc in 'activate_license', 'validate_license', 'heartbeat') {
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
  if ($counts['en'] -ne 729) { $errors += "i18n en count is $($counts['en']), expected 729 (703 + 24 Lic_* keys + 2 Bw_Setup* keys)" }

  # 10. Activation key field: visible by default + eye toggle (v0.21).
  if ($actXaml -notmatch 'x:Name="KeyEyeBtn"') { $errors += "ActivationWindow.xaml : KeyEyeBtn (eye toggle) missing" }
  if ($actXaml -notmatch 'Data="\{StaticResource GeoEye\}"') { $errors += "ActivationWindow.xaml : GeoEye path missing on the eye toggle" }
  if ($actXaml -notmatch 'Data="\{StaticResource GeoEyeSlash\}"') { $errors += "ActivationWindow.xaml : GeoEyeSlash path missing on the eye toggle" }
  if ($actXaml -notmatch 'x:Name="KeyPassBox"') { $errors += "ActivationWindow.xaml : KeyPassBox (masked) missing" }
  if ($actXaml -match 'x:Name="KeyBox"[^>]*Visibility="Collapsed"') {
    $errors += "ActivationWindow.xaml : KeyBox must be VISIBLE by default (the pasted key must be readable)"
  }
  if ($actXaml -notmatch 'x:Name="KeyPassBox"[^>]*Visibility="Collapsed"') {
    $errors += "ActivationWindow.xaml : KeyPassBox must be Collapsed by default (masked only after an eye tap)"
  }
  if ($actCs -notmatch 'ToggleKeyVisibility\(\)') { $errors += "ActivationWindow.xaml.cs : ToggleKeyVisibility missing" }
  if ($actCs -notmatch 'var key = GetKey\(\)') { $errors += "ActivationWindow.xaml.cs : ActivateAsync must read the key via GetKey() (visible box or masked box)" }

  # 11. Proxy-aware client + real failure reasons (v0.21, Item 4).
  # The old `UseProxy = false` static client is gone: it bypassed
  # the user's proxy and every failure looked like "No internet".
  if ($svc -match 'UseProxy = false') {
    $errors += "LicenseService.cs : 'UseProxy = false' must never appear — the license client must follow the app proxy setting (system proxy by default)"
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
  if ($svc -notmatch 'attempt <= 2' -or $svc -notmatch 'Task\.Delay\(1000\)') {
    $errors += "LicenseService.cs : CallRpcAsync must retry once on transient failures (attempt <= 2, 1 s pause)"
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
  $negActXaml = $actXaml -replace 'x:Name="KeyEyeBtn"', 'x:Name="KeyEyeBtnX"'
  $negSvc = $negSvc -replace 'UseProxy = true', 'UseProxy = false'
  $negErrors = Test-License $negSvc $cred $models $xaml $cs $negActXaml $actCs $negAll $negDicts
  $caught = 0
  if ($negErrors -match 'AnonKey must be the publishable') { $caught++ }
  if ($negErrors -match "service_role") { $caught++ }
  if ($negErrors -match "key 'Lic_Title' missing") { $caught++ }
  if ($negErrors -match "KeyEyeBtn \(eye toggle\) missing") { $caught++ }
  if ($negErrors -match "UseProxy = false") { $caught++ }
  if ($caught -ne 5) {
    Write-Host "check-license NEGATIVE FAILED: only $caught/5 mutations caught"
    $negErrors | ForEach-Object { Write-Host "  - $_" }
    exit 1
  }
  Write-Host "check-license NEGATIVE OK: all 5 mutations caught (AnonKey removal, service_role injection, Lic_Title removal, KeyEyeBtn removal, UseProxy flipped to false)"
  exit 0
}

$errors = Test-License $svc $cred $models $xaml $cs $actXaml $actCs $allSrc $dicts

# 9. LicenseTest runs green (real service code, not a duplicate).
$testOut = & dotnet run --project (Join-Path $Root 'tests\LicenseTest\LicenseTest.csproj') -c Release 2>&1 | Out-String
if ($LASTEXITCODE -ne 0) { $errors += "tests/LicenseTest FAILED (see output above)`n$testOut" }
elseif ($testOut -notmatch 'LicenseTest OK') { $errors += "tests/LicenseTest did not report OK`n$testOut" }

if ($errors.Count -gt 0) {
  Write-Host "check-license FAILED:"
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-license OK (service + no service_role + RPC-only + CredMan target + activation gate + HWID hash + 7-day grace + heartbeat + i18n 729x4 + LicenseTest green + key visible by default with eye toggle + proxy-aware client with real failure reasons + one retry + 30 s timeout)"
