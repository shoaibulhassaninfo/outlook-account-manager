# Proxy silent-fallback audit (v0.18, Item 7, part of the local-first gate).
# The bug: a Custom proxy that never applied fell back to System IP
# with NO dialog and NO log — the not-configured / catch-all paths
# returned FailedMode=null, and the dialog text named the WRONG reason
# ("connection test failed" for a format rejection). The browser-time
# fallback was silent in the Logs too (BrowserWindow has no logger and
# the in-window label was transient — the fill tick overwrote it).
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. ResolvedProxy carries FailedReason (code) + FailedTarget
#     ("host:port") alongside FailedMode; ProxyFailReasons names the
#     codes (not-configured / bad-format / connection-test-failed /
#     resolution-error / no-working-free-proxy).
#  2. Async resolver: not-configured -> Custom + NotConfigured + log;
#     bad format -> Custom + BadFormat + log; test fail -> Custom +
#     ConnectionTestFailed + log; catch-all -> ResolutionError + log
#     (never a bare FailedMode=null return on a wanted proxy).
#  3. Null-safe settings reads: no bare _settings.Current.ProxyHost
#     / ProxyUsername / LastFreeProxy .Trim() (a null from an old
#     settings file must not throw inside the resolver).
#  4. Custom pre-test probes the ACTUAL signup host
#     (signup.live.com), not only ipify; TestProxyAsync takes a
#     probeUrl and counts any HTTP answer there (except 407).
#  5. Dialogs name the proxy + the reason: all call sites use
#     ProxyFailDialogText (no Ip_CustomFailedOpen dialog text left in
#     code); the bulk summary names the first Custom failure.
#  6. Browser-time fallback is logged: BrowserWindow raises
#     FillProxyFailed (proxy arg + WebErrorStatus + failed URL) at
#     the fallback call site, and MainWindow wires it (single +
#     bulk window) into the Logs.
#  7. Update check logs a failed proxy instead of silently going
#     direct (the check itself still goes direct by design).
#  8. SOCKS5 type end to end (v0.25, Item 12): the app assumed HTTP
#     everywhere — a live SOCKS5 proxy always failed the pre-flight
#     test (HTTP CONNECT to a SOCKS port) and fell back to System IP.
#     The type is a setting + a UI selector; the flag carries
#     socks5://; the test does a real SOCKS5 handshake + CONNECT.
#  9. Slow-proxy retry (v0.25, Item 12): the connectivity test
#     retries ONCE on a timeout only — a fast refusal / 407 is still
#     a real failure, not slowness.
# 10. Credential carry-over + Firefox proxy (v0.25, Item 12): saving
#     a new host without re-typing the password carries the old
#     host's credential forward (and warns when none exists);
#     Firefox gets the proxy in user.js (replace semantics, cleared
#     on System IP) on both launch paths; the updater/license
#     HttpClient skips a SOCKS5 configured proxy (direct instead);
#     GetVisibleIpAsync never builds "http://socks5://...".
# Negative test: run with -Negative to verify the script FAILS on the
# old pattern - no FailedReason, generic dialog text, no browser-time
# event.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$proxy = Get-Content -Raw (Join-Path $src 'Services/ProxyService.cs')
$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')
$bw = Get-Content -Raw (Join-Path $src 'Views/BrowserWindow.xaml.cs')
$bs = Get-Content -Raw (Join-Path $src 'Services/BrowserService.cs')
$cdp = Get-Content -Raw (Join-Path $src 'Services/CdpBrowserService.cs')
$lic = Get-Content -Raw (Join-Path $src 'Services/LicenseService.cs')
$models = Get-Content -Raw (Join-Path $src 'Models/Models.cs')
$xaml = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')

if ($Negative) {
  # Simulate the pre-0.18 pattern: no reason/target on the record,
  # generic dialog text, no browser-time event.
  $proxy = $proxy.Replace('FailedReason', 'FailedReasonX')
  $proxy = $proxy.Replace('FailedTarget', 'FailedTargetX')
  $mw = $mw.Replace('ProxyFailDialogText', 'ProxyFailDialogTextOff')
  $mw = $mw.Replace('FillProxyFailed', 'FillProxyFailedOff')
  $bw = $bw.Replace('FillProxyFailed', 'FillProxyFailedOff')
  # Simulate the pre-0.25 pattern: no proxy type anywhere, no
  # SOCKS test, no retry, no carry-over, no Firefox proxy prefs.
  $proxy = $proxy.Replace('ProxyTypes', 'ProxyTypesX')
  $proxy = $proxy.Replace('TestSocks5ProxyAsync', 'TestSocks5ProxyAsyncX')
  $proxy = $proxy.Replace('BuildSocks5ConnectRequest', 'BuildSocks5ConnectRequestX')
  $proxy = $proxy.Replace('IsTimeoutLike', 'IsTimeoutLikeX')
  $mw = $mw.Replace('SelectedProxyType', 'SelectedProxyTypeX')
  $mw = $mw.Replace('Proxy password carried over from', 'Proxy password carried over fromX')
  $bs = $bs.Replace('WriteFirefoxProxyPrefs', 'WriteFirefoxProxyPrefsX')
  $cdp = $cdp.Replace('WriteFirefoxProxyPrefs', 'WriteFirefoxProxyPrefsX')
  $lic = $lic.Replace('ProxyTypes.Socks5', 'ProxyTypes.Socks5X')
}

# 1. Record carries reason + target; reason codes exist.
if ($proxy -notmatch 'record ResolvedProxy\(string\? Arg, string\? User, string\? Pass, string\? Country, string\? FailedMode, string\? FailedReason = null, string\? FailedTarget = null\)') { $errors += 'ProxyService: ResolvedProxy does not carry FailedReason + FailedTarget (optional params)' }
foreach ($code in 'NotConfigured = "not-configured"', 'BadFormat = "bad-format"', 'ConnectionTestFailed = "connection-test-failed"', 'ResolutionError = "resolution-error"', 'NoWorkingFreeProxy = "no-working-free-proxy"') {
  if (-not $proxy.Contains($code)) { $errors += "ProxyService: ProxyFailReasons code missing ($code)" }
}

# 2. Async resolver: every failure returns a reason + logs it.
foreach ($marker in 'ProxyFailReasons.NotConfigured', 'ProxyFailReasons.BadFormat', 'ProxyFailReasons.ConnectionTestFailed', 'ProxyFailReasons.ResolutionError', 'ProxyFailReasons.NoWorkingFreeProxy') {
  if (-not $mw.Contains($marker)) { $errors += "MainWindow: async resolver never returns $marker" }
}
foreach ($marker in 'Custom proxy is not configured', 'has a bad format', 'failed the connection test', 'Proxy check failed with an error', 'No working free proxy found') {
  if (-not $mw.Contains($marker)) { $errors += "MainWindow: proxy failure is not logged ($marker)" }
}
if ($mw -match '(?s)private async Task<ResolvedProxy> ResolveProxyArgAsync.*?catch \{\s*return new ResolvedProxy\(null, null, null, null, null\);') { $errors += 'MainWindow: async resolver catch-all still returns a bare silent fallback' }

# 3. Null-safe settings reads in both resolvers.
foreach ($bad in '_settings.Current.ProxyHost.Trim()', '_settings.Current.ProxyUsername.Trim()', '_settings.Current.LastFreeProxy.Trim()') {
  if ($mw.Contains($bad)) { $errors += "MainWindow: unguarded settings read ($bad) — a null from an old settings file throws" }
}

# 4. Custom pre-test probes signup.live.com; TestProxyAsync takes a probeUrl + proxyType.
if (-not $mw.Contains('probeUrl: "https://signup.live.com/"')) { $errors += 'MainWindow: Custom proxy is not pre-tested against signup.live.com' }
if ($proxy -notmatch 'TestProxyAsync\(ProxyEndpoint endpoint, string\? user = null, string\? password = null, CancellationToken ct = default, string\? probeUrl = null, string\? proxyType = null\)') { $errors += 'ProxyService: TestProxyAsync does not take optional probeUrl + proxyType' }
if (-not $proxy.Contains('HttpStatusCode.ProxyAuthenticationRequired')) { $errors += 'ProxyService: signup probe counts a 407 as alive (a proxy demanding auth the user did not provide is not carrying traffic)' }

# 5. Dialogs name the proxy + the reason.
if ($mw -match 'L\.T\("Ip_CustomFailedOpen"\)') { $errors += 'MainWindow: a dialog still uses the generic Ip_CustomFailedOpen text (use ProxyFailDialogText)' }
if (-not $mw.Contains('private string ProxyFailDialogText(ResolvedProxy proxy)')) { $errors += 'MainWindow: ProxyFailDialogText helper missing' }
if (-not $mw.Contains('ProxyFailDialogText(proxy)')) { $errors += 'MainWindow: single-create dialog does not use ProxyFailDialogText' }
if (-not $mw.Contains('ProxyFailDialogText(resolved)')) { $errors += 'MainWindow: bulk-retry dialog does not use ProxyFailDialogText' }
if (-not $mw.Contains('firstCustomFailure')) { $errors += 'MainWindow: bulk summary does not keep the first Custom failure (it can only say the mode failed)' }
if (-not $mw.Contains('ProxyFailDialogText(firstCustomFailure)')) { $errors += 'MainWindow: bulk summary dialog does not name the failed proxy + reason' }
foreach ($key in 'Ip_CustomFailedFmt', 'Ip_CustomFailedNoTargetFmt', 'Ip_ProxyReasonNotConfigured', 'Ip_ProxyReasonBadFormat', 'Ip_ProxyReasonTestFailed', 'Ip_ProxyReasonError') {
  foreach ($lang in 'en', 'ur', 'bn', 'es') {
    $sx = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
    if (-not $sx.Contains("x:Key=`"$key`"")) { $errors += "Strings.$lang.xaml: $key missing" }
  }
}

# 6. Browser-time fallback is logged (event + wiring).
if (-not $bw.Contains('public event EventHandler<FillProxyFailedEventArgs>? FillProxyFailed;')) { $errors += 'BrowserWindow: FillProxyFailed event missing' }
if (-not $bw.Contains('new FillProxyFailedEventArgs(_originalEmail, _proxyArg ?? "", e.WebErrorStatus.ToString(), failedUrl)')) { $errors += 'BrowserWindow: FillProxyFailed is not raised at the fallback call site (proxy arg + WebErrorStatus + failed URL)' }
# v0.43 (Item 11 — double-log dedupe): FillProxyFailed is wired ONLY
# once, in StartSignupAsync (built-in window path). Bulk calls
# StartSignupAsync(isBulk: true), so the same handler covers bulk too —
# the old bulk re-subscription logged every proxy failure twice.
# check-dob-fill.ps1 Rule 15 pins the exact count.
if (($mw.Split('FillProxyFailed +=') | Measure-Object).Count -ne 2) { $errors += 'MainWindow: FillProxyFailed must be wired exactly once (built-in window path in StartSignupAsync; bulk reuses it — v0.43 Item 11 dedupe)' }
if (-not $mw.Contains('Built-in browser proxy failed for {ev.Email}: {ev.ProxyArg}')) { $errors += 'MainWindow: browser-time proxy fallback is not logged' }

# 7. Update check logs a failed proxy.
if (-not $mw.Contains('Update check: ')) { $errors += 'MainWindow: update check does not log a failed proxy (it silently goes direct)' }

# 8. SOCKS5 type end to end (v0.25, Item 12).
if (-not $proxy.Contains('public static class ProxyTypes')) { $errors += 'ProxyService: ProxyTypes (Http/Socks5) missing' }
if (-not $proxy.Contains('Socks5 = "Socks5"')) { $errors += 'ProxyService: ProxyTypes.Socks5 missing' }
if ($proxy -notmatch 'BuildProxyArg\(string host, int port, string\? proxyType = null\)') { $errors += 'ProxyService: BuildProxyArg does not take proxyType' }
if (-not $proxy.Contains('"socks5://" + host + ":" + port')) { $errors += 'ProxyService: BuildProxyArg does not emit socks5:// for SOCKS5' }
if (-not $proxy.Contains('public static async Task<bool> TestSocks5ProxyAsync')) { $errors += 'ProxyService: SOCKS5 handshake test (TestSocks5ProxyAsync) missing' }
if (-not $proxy.Contains('internal static byte[] BuildSocks5ConnectRequest')) { $errors += 'ProxyService: SOCKS5 CONNECT builder missing (protocol bytes must be factored out for tests, not inline)' }
if (-not $proxy.Contains('internal static bool TryParseSocks5ConnectReply')) { $errors += 'ProxyService: SOCKS5 CONNECT reply parser missing' }
if (-not $proxy.Contains('if (string.Equals(proxyType, ProxyTypes.Socks5, StringComparison.OrdinalIgnoreCase))')) { $errors += 'ProxyService: TestProxyAsync does not dispatch SOCKS5 to the handshake test' }
if (-not $models.Contains('public string ProxyType { get; set; }')) { $errors += 'Models: AppSettings.ProxyType missing' }
if (-not $xaml.Contains('x:Name="IpProxyTypeCombo"')) { $errors += 'MainWindow.xaml: IpProxyTypeCombo selector missing' }
if (-not $xaml.Contains('Content="SOCKS5"')) { $errors += 'MainWindow.xaml: SOCKS5 option missing from the type selector' }
if (-not $mw.Contains('private string SelectedProxyType()')) { $errors += 'MainWindow: SelectedProxyType helper missing' }
if (-not $mw.Contains('IpProxyTypeCombo.SelectedIndex = s.ProxyType == ProxyTypes.Socks5 ? 1 : 0;')) { $errors += 'MainWindow: type selector is not loaded from settings' }
if (-not $mw.Contains('BuildProxyArg(host, port, proxyType)')) { $errors += 'MainWindow: resolver does not pass the type to BuildProxyArg' }
if (-not $mw.Contains('proxyType: proxyType')) { $errors += 'MainWindow: resolver test does not pass the type to TestProxyAsync' }
if (-not $mw.Contains('proxyType: SelectedProxyType()')) { $errors += 'MainWindow: Test button does not pass the selected type' }

# 9. Slow-proxy retry (timeout only, v0.25 Item 12).
if (-not $proxy.Contains('for (var attempt = 0; attempt < 2; attempt++)')) { $errors += 'ProxyService: connectivity test has no retry loop' }
if (-not $proxy.Contains('internal static bool IsTimeoutLike(Exception ex)')) { $errors += 'ProxyService: IsTimeoutLike helper missing' }
if (-not $proxy.Contains('IsTimeoutLike(ex) && !ct.IsCancellationRequested')) { $errors += 'ProxyService: retry is not gated on timeout-only (fast failures must not retry)' }

# 10. Credential carry-over + Firefox proxy + license skip + visible-IP guard (v0.25, Item 12).
if (-not $mw.Contains('Proxy password carried over from')) { $errors += 'MainWindow: saving a new host does not carry the old credential forward' }
if (-not $mw.Contains('L.T("Ip_NoProxyPassWarn")')) { $errors += 'MainWindow: no warning when no credential exists for the proxy host+user' }
if (-not $mw.Contains('L.T("Ip_SocksAuthNote")')) { $errors += 'MainWindow: no SOCKS5-auth guidance (Chromium cannot authenticate SOCKS5)' }
foreach ($key in 'Ip_ProxyType', 'Ip_ProxyPassCarried', 'Ip_NoProxyPassWarn', 'Ip_SocksAuthNote', 'Ip_ProxyReasonUnsupportedType') {
  foreach ($lang in 'en', 'ur', 'bn', 'es') {
    $sx = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
    if (-not $sx.Contains("x:Key=`"$key`"")) { $errors += "Strings.$lang.xaml: $key missing" }
  }
}
if (-not $bs.Contains('public static void WriteFirefoxProxyPrefs(string profileDir, string? proxyArg)')) { $errors += 'BrowserService: WriteFirefoxProxyPrefs missing' }
if (-not $bs.Contains('WriteFirefoxProxyPrefs(profile, proxyArg)')) { $errors += 'BrowserService: OpenAccount does not write Firefox proxy prefs' }
if (-not $bs.Contains('WriteFirefoxProxyPrefs(profile, null)')) { $errors += 'BrowserService: shared Default profile does not clear stale Firefox proxy prefs' }
if (-not $cdp.Contains('WriteFirefoxProxyPrefs(attemptDir, proxyArg)')) { $errors += 'CdpBrowserService: CDP Firefox launch does not write proxy prefs' }
if (-not $bs.Contains('network.proxy.socks_version')) { $errors += 'BrowserService: Firefox SOCKS5 prefs missing' }
if (-not $bs.Contains('network.proxy.type\", 0);')) { $errors += 'BrowserService: Firefox proxy prefs are not cleared on System IP' }
if (-not $lic.Contains('ProxyTypes.Socks5')) { $errors += 'LicenseService: SOCKS5 configured route is not skipped (HttpClient cannot speak SOCKS)' }
if (-not $lic.Contains('arg.StartsWith("socks5://", StringComparison.OrdinalIgnoreCase)')) { $errors += 'LicenseService: BuildHandler does not guard socks5:// args' }
if (-not $proxy.Contains('proxyArg.TrimStart().StartsWith("socks5://"')) { $errors += 'ProxyService: GetVisibleIpAsync does not guard socks5:// args (it built http://socks5://...)' }

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-proxy-silent NEGATIVE TEST FAILED: script passed on the old (silent-fallback) pattern'; exit 1 }
  Write-Host "check-proxy-silent negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-proxy-silent FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-proxy-silent OK (FailedReason + FailedTarget on every failure + logs; null-safe reads; signup.live.com pre-test; dialogs name proxy + reason; bulk summary names first Custom failure; browser-time fallback logged via FillProxyFailed; update check logs).'
