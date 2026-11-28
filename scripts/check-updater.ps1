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
# Negative test: run with -Negative to verify the script FAILS on the
# old (v0.09) pattern — a direct File.OpenRead inside DownloadUpdateAsync —
# and on the old (v0.11) pattern — no proxy Credentials, no sanitizer.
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

if ($errors.Count -gt 0) {
  Write-Host "check-updater FAILED:"; $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-updater OK (updater flow: self-lock fixed, hash-open retried, helper waits for file-free, failed-version suppression + installed check + X-close-as-Later present; proxy Credentials set, direct fallback after proxy failure, credential sanitizer on display/log paths)."
