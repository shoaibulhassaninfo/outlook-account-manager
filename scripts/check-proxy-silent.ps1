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

if ($Negative) {
  # Simulate the pre-0.18 pattern: no reason/target on the record,
  # generic dialog text, no browser-time event.
  $proxy = $proxy.Replace('FailedReason', 'FailedReasonX')
  $proxy = $proxy.Replace('FailedTarget', 'FailedTargetX')
  $mw = $mw.Replace('ProxyFailDialogText', 'ProxyFailDialogTextOff')
  $mw = $mw.Replace('FillProxyFailed', 'FillProxyFailedOff')
  $bw = $bw.Replace('FillProxyFailed', 'FillProxyFailedOff')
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

# 4. Custom pre-test probes signup.live.com; TestProxyAsync takes a probeUrl.
if (-not $mw.Contains('probeUrl: "https://signup.live.com/"')) { $errors += 'MainWindow: Custom proxy is not pre-tested against signup.live.com' }
if ($proxy -notmatch 'TestProxyAsync\(ProxyEndpoint endpoint, string\? user = null, string\? password = null, CancellationToken ct = default, string\? probeUrl = null\)') { $errors += 'ProxyService: TestProxyAsync does not take an optional probeUrl' }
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
if (($mw.Split('FillProxyFailed +=') | Measure-Object).Count -lt 3) { $errors += 'MainWindow: FillProxyFailed is not wired on both window paths (single + bulk)' }
if (-not $mw.Contains('Built-in browser proxy failed for {ev.Email}: {ev.ProxyArg}')) { $errors += 'MainWindow: browser-time proxy fallback is not logged' }

# 7. Update check logs a failed proxy.
if (-not $mw.Contains('Update check: ')) { $errors += 'MainWindow: update check does not log a failed proxy (it silently goes direct)' }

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
