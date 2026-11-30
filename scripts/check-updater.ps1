# Updater flow audit (v0.10, part of the local-first gate).
# Catches the 0.09 file-lock at build time instead of on the user's PC:
#   the download's write FileStream (File.Create = FileShare.None) stayed
#   open while the SHA256 check did File.OpenRead(dest) — the app locked
#   its OWN file ("being used by another process" — the other process was
#   this app). Every in-app update with a hash failed at exactly this point.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. File.OpenRead must appear EXACTLY ONCE in UpdateService.cs and only
#     inside the retry helper OpenForHashWithRetryAsync — never in
#     DownloadUpdateAsync's write path.
#  2. The write stream is flushed (FlushAsync) before the hash/size checks.
#  3. File.Create is retried (5 attempts) and the hash open is retried
#     (5 attempts, OpenForHashWithRetryAsync).
#  4. The helper .bat waits until the installer file itself is free
#     (PowerShell IO.File open test) before running it.
#  5. Failed-version suppression exists: MainWindow keeps a
#     _failedUpdateVersions set, UpdateWindow reports failures via
#     onFailed, and the already-installed check (lv <= cv) is present.
#  6. UpdateWindow X-close counts as Later (Closed handler calls
#     MarkLaterHandled) so the dismiss is recorded — v0.13 (Task 6):
#     the record is an audit trail only; a dismiss NEVER throttles a
#     re-prompt of a pending update (see check-updater-reprompt.ps1).
#  7. (v0.12, 407 fix) CreateDownloadClient sets WebProxy.Credentials
#     (new NetworkCredential) when a proxy user is supplied — .NET ignores
#     userinfo in a proxy URI, so without Credentials EVERY download
#     through an authenticated proxy fails with 407.
#  8. (v0.12) A proxy HttpRequestException is retried ONCE direct
#     (AttemptAsync(DownloadHttp)) and the friendly keys
#     Upd_ProxyAuthFailed / Upd_NetworkFailed are used.
#  9. (v0.12, password leak) SanitizeProxyMessage is defined in
#     UpdateService.cs and used on BOTH exception paths in
#     UpdateWindow.xaml.cs (popup status + log) — a proxy password must
#     never reach the popup or the logs.
# 10. (v0.15, Task 11 — check used the SYSTEM proxy) CheckForUpdateAsync
#     takes the app's proxy (same args as the download) and builds its
#     client via CreateApiClient — direct (UseProxy = false) when no
#     proxy is configured, the user's proxy otherwise; the old static
#     HttpClient with the DEFAULT handler (system proxy) must be gone.
#     A proxy failure (407 / refused / timeout) falls back to direct,
#     exactly like the download. MainWindow passes ResolveProxyArg(null)
#     into the check.
# 11. (v0.15, Task 11 — timeout misreported as user-cancel) An HttpClient
#     timeout throws TaskCanceledException (OperationCanceledException,
#     NOT HttpRequestException): the proxy attempt catches it (when the
#     user's token is NOT cancelled) and falls through to the direct
#     retry, and the direct attempt maps it to Upd_NetworkFailed — never
#     to Upd_Cancelled. A real user cancel (token cancelled) still
#     propagates as cancel (UpdateWindow's OperationCanceledException
#     catch + Upd_Cancelled stay).
# 12. (v0.26 — "Update check failed (GitHub returned 403)") The check
#     READS the failure body: a GitHub rate-limit 403 carries "API rate
#     limit exceeded" + an X-RateLimit-Reset header (Unix epoch) and
#     throws UpdateRateLimitException (ResetAt); any other 403 keeps the
#     old bare message. A proxy HTTP error (e.g. the proxy's own 403 on
#     api.github.com) is the PROXY's verdict, not GitHub's — the proxy
#     attempt catches InvalidOperationException and retries direct.
#     MainWindow SOFT-fails a rate limit: a friendly Toast (never an
#     error dialog), no check-time stamp, so the next check retries.
# 13. (v0.29, Item 2 + Item 9 — "auto-update pop-up khud nahi aata") The old
#     6h cadence let a release sit unannounced: a manual no-update
#     check stamped 6h of silence, so the next startup/timer auto
#     check returned silently. Now: the startup check ALWAYS runs
#     (CheckForUpdatesAsync(false, startup: true) — the throttle
#     covers timer checks only); the background timer follows the
#     USER's interval setting (About -> Updates, 1-24h, default 1h —
#     Item 9 restored the field Item 2 had retired, because the 0.28
#     screenshot proves it belongs on the About tab); the throttle
#     window is one hour (AutoUpdateCheckIntervalHours = 1 — the
#     const is the THROTTLE now, not the timer); a throttled timer
#     tick is LOGGED (never silently skipped); a dismiss ("Baad Mein"
#     / X) still never throttles a re-prompt (LastUpdateReminderUtc is
#     an audit record only — the throttle reads LastUpdateCheckUtc).
# Negative test: run with -Negative to verify the script FAILS on the
# old (v0.09) pattern — a direct File.OpenRead inside DownloadUpdateAsync —
# and on the old (v0.11) pattern — no proxy Credentials, no sanitizer —
# and on the old (v0.14) patterns — a parameterless CheckForUpdateAsync
# (system-proxy check, no fallback) and no timeout catch (hanging proxy
# kills the update and is misreported as "cancelled") — and on the old
# (v0.25) patterns — no body read on a failed check, no rate-limit
# exception, no proxy InvalidOperationException catch, no soft-fail —
# and on the old (v0.28) patterns — startup check throttled like a
# timer tick, 6h timer from the user setting, throttled tick
# silently skipped with no log line.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$upd = Get-Content -Raw (Join-Path $src 'Services/UpdateService.cs')
$main = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')
$uw = Get-Content -Raw (Join-Path $src 'Views/UpdateWindow.xaml.cs')
$models = Get-Content -Raw (Join-Path $src 'Models/Models.cs')
$xaml = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')

if ($Negative) {
  # Simulate the v0.09 bug: inject a direct File.OpenRead into the
  # download path and expect the checks below to fail.
  $upd = $upd -replace 'await using var f = await OpenForHashWithRetryAsync\(dest, log, ct\)',
    'await using var f = File.OpenRead(dest)'
  # Simulate the v0.11 bugs: strip the proxy Credentials assignment and
  # the sanitizer (definition + display-site uses) — Rules 7 and 9 must
  # then fail.
  $upd = $upd -replace 'proxy\.Credentials = new NetworkCredential\(proxyUser, proxyPass \?\? ""\);',
    '// credentials removed (v0.11 bug)'
  $upd = $upd -replace 'public static string SanitizeProxyMessage\(',
    'public static string SanitizeProxyMessage_REMOVED('
  $uw = $uw -replace 'Upd_FailedFmt", safe\)', 'Upd_FailedFmt", ex.Message)'
  $uw = $uw -replace '": " \+ safe\)', '": " + ex.Message)'
  # Simulate the v0.14 bugs: the check takes no proxy (static default
  # HttpClient = system proxy, no direct fallback) and the download has
  # no timeout catch — Rules 10 and 11 must then fail.
  $upd = $upd -replace 'public async Task<UpdateInfo> CheckForUpdateAsync\(string\? proxyArg = null, string\? proxyUser = null, string\? proxyPass = null\)',
    'public async Task<UpdateInfo> CheckForUpdateAsync()'
  $upd = $upd -replace 'catch \(OperationCanceledException\) when \(!ct\.IsCancellationRequested\)',
    '// timeout catch removed (v0.14 bug)'
  # Simulate the v0.25 bugs: the check never reads the failure body,
  # has no rate-limit exception, the proxy attempt never retries an
  # HTTP error direct, and MainWindow has no rate-limit soft-fail —
  # Rule 12 must then fail.
  $upd = $upd -replace 'body\.Contains\("rate limit", StringComparison\.OrdinalIgnoreCase\)', 'false'
  $upd = $upd -replace 'X-RateLimit-Reset', 'X-RateLimit-Reset_REMOVED'
  $upd = $upd -replace 'throw new UpdateRateLimitException\("Update check rate-limited by GitHub \(403\)\.", reset\);',
    'throw new InvalidOperationException("Update check failed (GitHub returned 403).");'
  $upd = $upd -replace 'catch \(InvalidOperationException\) \{ /\* v0\.26', '// proxy HTTP-error catch removed (v0.25 bug)'
  $main = $main -replace 'catch \(UpdateRateLimitException ex\)', 'catch (Exception ex) /* rate-limit soft-fail removed (v0.25 bug) */'
  # Simulate the v0.28 bugs: startup check throttled again, the 6h
  # throttle window back, the timer ignoring the user setting, and
  # the throttled tick silently skipped (no log line) — Rule 13 must
  # then fail.
  $main = $main -replace 'CheckForUpdatesAsync\(false, startup: true\)', 'CheckForUpdatesAsync(false)'
  $main = $main -replace 'private const double AutoUpdateCheckIntervalHours = 1;', 'private const double AutoUpdateCheckIntervalHours = 6;'
  $main = $main -replace 'Math\.Clamp\(_settings\.Current\.UpdateCheckIntervalHours, 1, 24\)', 'AutoUpdateCheckIntervalHours'
  $main = $main -replace 'if \(!force && !startup\)', 'if (!force)'
  $main = $main -replace '_logs\.Log\("Update", "Update check skipped[^"]*"\);', '// skip log removed (v0.28 bug)'
}

# 1. File.OpenRead exactly once, inside the retry helper only.
$opens = [regex]::Matches($upd, 'File\.OpenRead\(')
if ($opens.Count -ne 1) { $errors += "UpdateService: File.OpenRead appears $($opens.Count)x (expected exactly 1, inside OpenForHashWithRetryAsync)" }
if ($upd -notmatch '(?s)OpenForHashWithRetryAsync\(string path.*?File\.OpenRead\(path\)') {
  $errors += "UpdateService: File.OpenRead is not inside OpenForHashWithRetryAsync"
}
# 2. Flush before re-open.
if ($upd -notmatch 'FlushAsync') { $errors += "UpdateService: write stream is never flushed before the hash check" }
$flushIdx = $upd.IndexOf('FlushAsync')
$hashIdx = $upd.IndexOf('OpenForHashWithRetryAsync(dest')
if ($flushIdx -lt 0 -or $hashIdx -lt 0 -or $flushIdx -gt $hashIdx) { $errors += "UpdateService: FlushAsync must come before the hash re-open" }
# 3. Retries.
if ($upd -notmatch 'attempt < 5') { $errors += "UpdateService: File.Create / hash-open retry is not 5 attempts" }
if ($upd -notmatch 'OpenForHashWithRetryAsync') { $errors += "UpdateService: OpenForHashWithRetryAsync helper missing" }
# 4. Helper bat waits for the file to be free.
if ($upd -notmatch 'IO\.File\]::Open') { $errors += "UpdateService: helper .bat has no file-free wait (PowerShell IO.File open test)" }
if ($upd -notmatch 'Start-Sleep -Milliseconds 500') { $errors += "UpdateService: helper .bat file-free wait has no retry sleep" }
# 5. Failed-version suppression + installed check.
if ($main -notmatch '_failedUpdateVersions') { $errors += "MainWindow: _failedUpdateVersions set missing" }
if ($main -notmatch 'onFailed:') { $errors += "MainWindow: UpdateWindow onFailed callback not wired" }
if ($main -notmatch 'alreadyInstalled') { $errors += "MainWindow: already-installed (lv <= cv) check missing" }
if ($uw -notmatch 'onFailed') { $errors += "UpdateWindow: onFailed callback missing" }
# 6. X-close counts as Later.
if ($uw -notmatch 'Closed \+=') { $errors += "UpdateWindow: no Closed handler (X-close must count as Later)" }
if ($uw -notmatch 'MarkLaterHandled\(\)') { $errors += "UpdateWindow: MarkLaterHandled missing" }
# 7. Proxy credentials via WebProxy.Credentials (v0.12 407 fix).
if ($upd -notmatch 'proxy\.Credentials\s*=\s*new NetworkCredential') { $errors += "UpdateService: CreateDownloadClient never sets WebProxy.Credentials — authenticated-proxy downloads will 407" }
if ($upd -notmatch 'CreateDownloadClient\(string\? proxyArg, string\? proxyUser') { $errors += "UpdateService: CreateDownloadClient does not take proxyUser/proxyPass" }
# 8. Direct fallback after a proxy failure (v0.12).
if ($upd -notmatch 'catch \(HttpRequestException') { $errors += "UpdateService: no HttpRequestException catch around the proxy attempt (no direct fallback)" }
if ($upd -notmatch 'AttemptAsync\(DownloadHttp\)') { $errors += "UpdateService: no direct retry (AttemptAsync(DownloadHttp)) after a proxy failure" }
if ($upd -notmatch 'Upd_ProxyAuthFailed') { $errors += "UpdateService: Upd_ProxyAuthFailed message not used" }
if ($upd -notmatch 'Upd_NetworkFailed') { $errors += "UpdateService: Upd_NetworkFailed message not used" }
# 9. Credential sanitizer on every shown/logged updater error (v0.12).
# The exception is sanitized ONCE into `safe` and both the popup status
# and the log line use `safe` — so ex.Message must appear exactly once
# in UpdateWindow.xaml.cs (inside the SanitizeProxyMessage call).
if ($upd -notmatch 'public static string SanitizeProxyMessage\(') { $errors += "UpdateService: SanitizeProxyMessage helper missing" }
if ($uw -notmatch 'UpdateService\.SanitizeProxyMessage\(ex\.Message\)') { $errors += "UpdateWindow: exception message is not passed through SanitizeProxyMessage" }
$rawUses = ([regex]::Matches($uw, 'ex\.Message')).Count
if ($rawUses -ne 1) { $errors += "UpdateWindow: ex.Message must appear exactly once (inside SanitizeProxyMessage) — found $rawUses, expected 1" }
# 10. Check uses the app proxy, never the system proxy (v0.15 Task 11).
if ($upd -notmatch 'public async Task<UpdateInfo> CheckForUpdateAsync\(string\? proxyArg') { $errors += "UpdateService: CheckForUpdateAsync takes no proxy args — the check falls back to the system proxy (v0.14 bug)" }
if ($upd -notmatch 'CreateApiClient\(') { $errors += "UpdateService: CreateApiClient missing — the check has no proxy-aware client factory" }
if ($upd -match 'private static readonly HttpClient Http = new\(\)') { $errors += "UpdateService: static default-handler HttpClient still present — the check would use the SYSTEM proxy again" }
$checkStart = $upd.IndexOf('public async Task<UpdateInfo> CheckForUpdateAsync')
$downloadStart = $upd.IndexOf('public async Task<string> DownloadUpdateAsync')
if ($checkStart -lt 0 -or $downloadStart -lt 0 -or $downloadStart -le $checkStart) { $errors += "UpdateService: CheckForUpdateAsync / DownloadUpdateAsync methods not found in expected order" }
else {
  $checkBody = $upd.Substring($checkStart, $downloadStart - $checkStart)
  if ($checkBody -notmatch 'CreateApiClient\(null\)') { $errors += "UpdateService: check has no direct client (CreateApiClient(null)) — a proxy failure has no direct fallback" }
  if ($checkBody -notmatch 'catch \(HttpRequestException\)') { $errors += "UpdateService: check does not catch a proxy HttpRequestException — no direct retry after a proxy failure" }
  if ($checkBody -notmatch 'catch \(OperationCanceledException\)') { $errors += "UpdateService: check does not catch a proxy timeout (OperationCanceledException) — a hanging proxy blocks the check" }
}
if ($main -notmatch 'CheckForUpdateAsync\(proxy\.Arg, proxy\.User, proxy\.Pass\)') { $errors += "MainWindow: CheckForUpdateAsync is not passed the resolved app proxy (proxy.Arg, proxy.User, proxy.Pass)" }
# 11. HttpClient timeout is a network failure, never "cancelled" (v0.15 Task 11).
$timeoutCatches = ([regex]::Matches($upd, 'catch \(OperationCanceledException\) when \(!ct\.IsCancellationRequested\)')).Count
if ($timeoutCatches -lt 2) { $errors += "UpdateService: timeout catch (OperationCanceledException when !ct.IsCancellationRequested) appears $timeoutCatches x — expected 2 (proxy fall-through to direct + direct mapping to Upd_NetworkFailed)" }
if ($upd -notmatch '(?s)catch \(OperationCanceledException\) when \(!ct\.IsCancellationRequested\)\s*\{[^}]*Upd_NetworkFailed') { $errors += "UpdateService: direct-attempt timeout is not mapped to Upd_NetworkFailed — a stalled download would surface as 'cancelled'" }
if ($uw -notmatch 'catch \(OperationCanceledException\)') { $errors += "UpdateWindow: user-cancel catch missing — a real user cancel must still show Upd_Cancelled" }
if ($uw -notmatch 'Upd_Cancelled') { $errors += "UpdateWindow: Upd_Cancelled missing — a real user cancel must still be reported as cancelled" }
# 12. (v0.26, 403 fix) A GitHub rate limit is told apart from a proxy block.
if ($upd -notmatch 'class UpdateRateLimitException : InvalidOperationException') { $errors += "UpdateService: UpdateRateLimitException missing — a GitHub rate limit cannot soft-fail (v0.26)" }
if ($upd -notmatch 'DateTimeOffset\? ResetAt') { $errors += "UpdateService: UpdateRateLimitException has no ResetAt — the reset time never reaches the user (v0.26)" }
if ($checkStart -lt 0 -or $downloadStart -le $checkStart) { $errors += "UpdateService: CheckForUpdateAsync body not found for the rate-limit checks (v0.26)" }
else {
  $checkBody12 = $upd.Substring($checkStart, $downloadStart - $checkStart)
  if ($checkBody12 -notmatch 'ReadAsStringAsync') { $errors += "UpdateService: failed check never reads the response body — a rate limit and a proxy block look identical (v0.26)" }
  if ($checkBody12 -notmatch 'rate limit') { $errors += "UpdateService: failed check never looks for 'rate limit' in the body (v0.26)" }
  if ($checkBody12 -notmatch 'X-RateLimit-Reset') { $errors += "UpdateService: rate-limit reset header (X-RateLimit-Reset) never read (v0.26)" }
  if ($checkBody12 -notmatch 'throw new UpdateRateLimitException') { $errors += "UpdateService: rate-limit 403 does not throw UpdateRateLimitException (v0.26)" }
  if ($checkBody12 -notmatch 'catch \(InvalidOperationException\)') { $errors += "UpdateService: proxy attempt does not catch InvalidOperationException — a proxy 403 never retries direct (v0.26)" }
}
$rlStart = $main.IndexOf('catch (UpdateRateLimitException ex)')
if ($rlStart -lt 0) { $errors += "MainWindow: no UpdateRateLimitException catch — a rate-limited check shows the scary error dialog (v0.26)" }
else {
  $rlEnd = $main.IndexOf('catch (Exception ex)', $rlStart)
  if ($rlEnd -lt 0) { $errors += "MainWindow: rate-limit catch block not found (v0.26)" }
  else {
    $rlBlock = $main.Substring($rlStart, $rlEnd - $rlStart)
    if ($rlBlock -notmatch 'DialogService\.Toast') { $errors += "MainWindow: rate-limit soft-fail must use a Toast, not a dialog (v0.26)" }
    if ($rlBlock -match 'DialogService\.Show') { $errors += "MainWindow: rate-limit soft-fail must never show an error dialog (v0.26)" }
    if ($rlBlock -notmatch 'Upd_RateLimited') { $errors += "MainWindow: rate-limit soft-fail does not use the Upd_RateLimited message (v0.26)" }
  }
}

# 13. (v0.29, Item 2 + Item 9 — auto-update pop-up must come on its own)
# Startup always checks, timer follows the user's interval setting
# (1-24h, default 1h), throttle is 1h and timer-only, a throttled
# tick is logged, dismiss never throttles.
if ($main -notmatch 'private const double AutoUpdateCheckIntervalHours = 1;') { $errors += "MainWindow: AutoUpdateCheckIntervalHours is not 1 — the throttle window is not 1h (v0.29 Item 2)" }
$atiStart = $main.IndexOf('private void ApplyUpdateTimerInterval()')
$atiEnd = $main.IndexOf('private async void CheckUpdatesBtn_Click', $atiStart)
if ($atiStart -lt 0 -or $atiEnd -le $atiStart) { $errors += "MainWindow: ApplyUpdateTimerInterval body not found" }
elseif ($main.Substring($atiStart, $atiEnd - $atiStart) -notmatch 'Math\.Clamp\(_settings\.Current\.UpdateCheckIntervalHours, 1, 24\)') { $errors += "MainWindow: ApplyUpdateTimerInterval does not use the user's UpdateCheckIntervalHours (1-24h, default 1h) — the interval field must drive the timer (v0.29 Item 9)" }
if ($models -notmatch 'public int UpdateCheckIntervalHours \{ get; set; \} = 1;') { $errors += "Models: UpdateCheckIntervalHours default is not 1h (v0.29 Item 9)" }
if ($xaml -notmatch 'x:Name="SetUpdateInterval"') { $errors += "MainWindow.xaml : SetUpdateInterval field missing from the About Updates section (v0.29 Item 9 — the 0.28 screenshot proves it belongs there)" }
if ($main -notmatch 'SetUpdateInterval\.Text = s\.UpdateCheckIntervalHours\.ToString\(\)') { $errors += "MainWindow: SetUpdateInterval is not loaded from settings (v0.29 Item 9)" }
if ($main -notmatch 'st\.UpdateCheckIntervalHours = Math\.Clamp\(uiv, 1, 24\)') { $errors += "MainWindow: SetUpdateInterval is not saved with a 1-24h clamp (v0.29 Item 9)" }
if ($main -notmatch 'private async Task CheckForUpdatesAsync\(bool force, bool startup = false\)') { $errors += "MainWindow: CheckForUpdatesAsync has no startup bypass parameter (v0.29 Item 2)" }
if ($main -notmatch 'CheckForUpdatesAsync\(false, startup: true\)') { $errors += "MainWindow: startup check does not pass startup: true — a manual no-update check still silences the next launch (v0.29 Item 2)" }
if ($main -notmatch 'if \(!force && !startup\)') { $errors += "MainWindow: throttle does not exempt the startup check (!startup missing) (v0.29 Item 2)" }
$thrStart = $main.IndexOf('if (!force && !startup)')
if ($thrStart -lt 0) { $errors += "MainWindow: throttle block not found (no 'if (!force && !startup)')" }
else {
$thrEnd = $main.IndexOf('_updateCheckRunning = true;', $thrStart)
if ($thrEnd -le $thrStart) { $errors += "MainWindow: throttle block not found" }
else {
  $thrBlock = $main.Substring($thrStart, $thrEnd - $thrStart)
  if ($thrBlock -notmatch 'LastUpdateCheckUtc') { $errors += "MainWindow: throttle does not read LastUpdateCheckUtc (v0.29 Item 2)" }
  # The throttle CONDITION (not the comment above it, which names
  # LastUpdateReminderUtc as the audit record) must read ONLY the
  # check stamp — a dismiss must never gate the re-prompt.
  if ($thrBlock -notmatch 'if \(s\.LastUpdateCheckUtc != default && DateTime\.UtcNow - s\.LastUpdateCheckUtc < interval\)') { $errors += "MainWindow: throttle condition does not read only LastUpdateCheckUtc — a dismiss could suppress the re-prompt (v0.13 rule, v0.29 Item 2)" }
  if ($thrBlock -notmatch 'Update check skipped') { $errors += "MainWindow: throttled timer tick is not logged — the silence is invisible in Logs (v0.29 Item 2)" }
}
}

if ($errors.Count -gt 0) {
  Write-Host "check-updater FAILED:"; $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-updater OK (updater flow: self-lock fixed, hash-open retried, helper waits for file-free, failed-version suppression + installed check + X-close-as-Later present; proxy Credentials set, direct fallback after proxy failure, credential sanitizer on display/log paths; check uses the app proxy with direct fallback, never the system proxy; timeout is a network failure, never 'cancelled'; 403 body is read, rate limit soft-fails with reset time, proxy 403 retries direct; startup check always runs, timer follows the user interval (default 1h), throttle is 1h timer-only and logged, dismiss never throttles)."
