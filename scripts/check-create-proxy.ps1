# Create-path proxy audit (v0.13, Task 3, part of the local-first gate).
# Catches the "Create Account windows always show System IP" bug at build
# time instead of on the user's PC. Verified trace (0.12 tree):
#   - the resolver + plumbing were CORRECT: single create
#     (OpenSignupBtn_Click -> StartSignupAsync -> OpenAccountAsync ->
#     ResolveProxyArgAsync) and bulk (BulkStartBtn_Click pre-resolves per
#     entry -> StartBulkEntry -> StartSignupAsync with proxyResolved=true)
#     both hand the resolved proxy to `new BrowserWindow(...)`, and the
#     env folder is per-proxy-config (EnvProfileDir -px hash).
#   - the drop was the v0.09 auto-fallback in BrowserWindow:
#     NavigationCompleted dropped the proxy on the FIRST failed
#     navigation — any blip (a slow proxy, N bulk windows hitting one
#     proxy at the same instant, the heavy signup page) turned the
#     window into "System IP" for good, and the message was transient
#     (the fill tick overwrote the status), so the user only ever saw
#     "System IP". Standalone (one window, light inbox page) rarely
#     tripped it, which is why the same proxy "worked" there.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Create plumbing still passes the proxy: StartSignupAsync forwards
#     resolvedProxy/proxyResolved to OpenAccountAsync; the BuiltIn branch
#     constructs BrowserWindow with the resolved `proxy`; bulk
#     pre-resolves per entry and StartBulkEntry passes proxyResolved=true.
#     (v0.27 Item 3e: StartBulkEntry also forwards the blocked-retry
#     ipModeOverride (ipModeOverride ?? entry.IpMode) and the
#     freshProfile flag; StartSignupAsync forwards freshProfile to
#     OpenAccountAsync; the BuiltIn branch may pass the `profileDir`
#     variable (fresh vs persistent) instead of the direct call —
#     the proxy argument itself never changes.)
#  2. Retry-before-fallback: the first-navigation failure branch reloads
#     ONCE with the SAME proxy (wv.Reload, guarded by _proxyRetryDone)
#     BEFORE the fallback can run; the fallback itself still requires
#     _proxyFallbackDone and only runs after the retry.
#  3. The fallback is honest: RecreateTabWithoutProxyAsync marks
#     _proxyFailed, and UpdateProxyLabel shows Bw_ProxyFailedSystem for
#     it — never a plain "System IP" that hides why the proxy is gone.
#  4. New keys Bw_ProxyRetryMsg + Bw_ProxyFailedSystem exist in all 4
#     Strings files.
# Negative test: run with -Negative to verify the script FAILS on the old
# (v0.12) pattern — fallback straight after the first failure, no retry.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')
$bw = Get-Content -Raw (Join-Path $src 'Views/BrowserWindow.xaml.cs')

if ($Negative) {
  # Simulate the v0.12 bug: no retry — fallback straight after the first failure.
  $bw = $bw -replace '(?s)if \(!_proxyRetryDone\)\s*\{.*?return;\s*\}\s*', ''
}

# 1. Create plumbing passes the proxy end to end.
# v0.27 Item 3e: the StartBulkEntry call may carry ipModeOverride ??
# entry.IpMode (blocked-retry rotation) + freshProfile; the
# StartSignupAsync -> OpenAccountAsync call may carry freshProfile;
# the BuiltIn BrowserWindow call may pass the `profileDir` variable
# (fresh vs persistent) — the resolved `proxy` argument is what is
# pinned, and it never changes.
if ($mw -notmatch 'StartSignupAsync\(fill, entry\.DisplayName, entry\.Browser, (entry\.IpMode|ipModeOverride \?\? entry\.IpMode), resolvedProxy, proxyResolved, false, isBulk: true, bulkEntry: entry(, freshProfile: freshProfile)?\)') { $errors += "MainWindow: StartBulkEntry does not forward the pre-resolved proxy (resolvedProxy/proxyResolved) to StartSignupAsync" }
if ($mw -notmatch '(?s)StartSignupAsync\(BrowserFillData fill.*?OpenAccountAsync\(temp, BrowserService\.MicrosoftSignupUrl, fill, ipModeOverride, false, resolvedProxy, proxyResolved, warnOnFreeFailure(, freshProfile: freshProfile)?\)') { $errors += "MainWindow: StartSignupAsync does not forward resolvedProxy/proxyResolved to OpenAccountAsync" }
if ($mw -notmatch 'new BrowserWindow\(a, (_browsers\.ProfileDirFor\(a\)|profileDir), url, fill, proxy(, twoFactorSetup)?\)') { $errors += "MainWindow: OpenAccountAsync BuiltIn branch does not pass the resolved proxy to BrowserWindow" }
if ($mw -notmatch 'GetWorkingFreeProxiesAsync\(country, freeEntries\.Count\)') { $errors += "MainWindow: bulk batch does not pre-resolve one working free proxy per Free entry" }
if ($mw -notmatch '(?s)foreach \(var entry in batch\).*?ResolveProxyArgAsync\((entry\.IpMode|modeForEntry)\)') { $errors += "MainWindow: bulk batch does not resolve a proxy per non-Free entry (per-account override)" }

# 2. Retry-before-fallback in BrowserWindow.
if ($bw -notmatch 'private bool _proxyRetryDone;') { $errors += "BrowserWindow: _proxyRetryDone flag missing (no retry-before-fallback)" }
if ($bw -notmatch '(?s)NavigationCompleted.*?if \(!_proxyRetryDone\)') { $errors += "BrowserWindow: first-navigation failure branch has no retry step before the fallback" }
if ($bw -notmatch '(?s)if \(!_proxyRetryDone\)[^}]*?wv\.Reload\(\)') { $errors += "BrowserWindow: retry does not reload with the SAME proxy (wv.Reload) — the env/proxy must be kept, not recreated" }
if ($bw -notmatch '(?s)if \(!_proxyRetryDone\)[^}]*?await Task\.Delay') { $errors += "BrowserWindow: retry does not pause before reloading (a slow proxy needs a moment to answer)" }
if ($bw -notmatch '(?s)if \(!_proxyFallbackDone\)\s*\{\s*_proxyFallbackDone = true;') { $errors += "BrowserWindow: fallback no longer gated on _proxyFallbackDone after the retry" }
# The retry must come BEFORE the fallback in the handler, and the fallback
# must not be reachable while the retry has not run yet.
$retryPos = $bw.IndexOf('if (!_proxyRetryDone)')
$fallbackPos = $bw.IndexOf('if (!_proxyFallbackDone)')
if ($retryPos -lt 0 -or $fallbackPos -lt 0 -or $retryPos -gt $fallbackPos) { $errors += "BrowserWindow: retry step is not ordered before the fallback step" }

# 3. Fallback is honest: failed flag + distinct label.
if ($bw -notmatch '(?s)RecreateTabWithoutProxyAsync.*?_proxyFailed = true;') { $errors += "BrowserWindow: RecreateTabWithoutProxyAsync does not mark _proxyFailed" }
if ($bw -notmatch '(?s)UpdateProxyLabel\(\).*?if \(_proxyFailed\)') { $errors += "BrowserWindow: UpdateProxyLabel does not show a distinct failed-proxy state" }
if ($bw -notmatch 'Bw_ProxyFailedSystem') { $errors += "BrowserWindow: failed-proxy label key Bw_ProxyFailedSystem not used" }
if ($bw -notmatch 'Bw_ProxyRetryMsg') { $errors += "BrowserWindow: retry status key Bw_ProxyRetryMsg not used" }

# 4. New keys exist in all 4 languages.
foreach ($lang in 'en', 'ur', 'bn', 'es') {
  $sx = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
  if ($sx -notmatch 'Bw_ProxyRetryMsg') { $errors += "Strings.${lang}: Bw_ProxyRetryMsg key missing" }
  if ($sx -notmatch 'Bw_ProxyFailedSystem') { $errors += "Strings.${lang}: Bw_ProxyFailedSystem key missing" }
}

if ($errors.Count -gt 0) {
  Write-Host "check-create-proxy FAILED:"; $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-create-proxy OK (Create single+bulk pass the proxy to BrowserWindow; first-nav failure retries once with the same proxy before falling back; a failed proxy shows as failed, never as plain System IP)."
