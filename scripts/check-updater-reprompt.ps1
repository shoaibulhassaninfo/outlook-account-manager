# Updater re-prompt audit (v0.13, Task 6, part of the local-first gate).
# Catches the "dismiss once, never reminded again" bug at build time
# instead of on the user's PC. Verified cause (0.12 tree):
#   - CheckForUpdatesAsync stamped LastUpdateCheckUtc on EVERY check
#     (even when an update was found and dismissed) AND throttled
#     automatic checks on LastUpdateReminderUtc (stamped on "Baad Mein"
#     / X) — so after one dismiss, every startup/timer check silently
#     returned for 6h as if "already checked", while the update was
#     never installed. The UpdateWindow doc comment even promised a
#     reminder "on next startup" — the code did the opposite.
#   - The manual button already bypassed the throttle (force=true), so
#     the silence the user hit was the automatic path.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. The automatic (non-force) throttle consults ONLY LastUpdateCheckUtc
#     — no early return on LastUpdateReminderUtc anywhere in the check.
#  2. LastUpdateCheckUtc is stamped ONLY when the check found NO update
#     (inside `if (!info.Available)`) — never unconditionally after the
#     check call. A pending update leaves the stamp alone.
#  3. Failed-version suppression is bypassed by a MANUAL check
#     (`!force && _failedUpdateVersions.Contains(...)`) — the user asking
#     to check again gets the popup and can retry the download — while
#     AUTOMATIC checks in the same session still do not re-prompt a
#     failed version (no failed-popup loop). Dismiss never adds a
#     version to the set (failed != dismissed).
#  4. Dismiss still records the reminder (onLater stamps
#     LastUpdateReminderUtc) — audit trail kept, throttle removed.
#  5. The up-to-date message (Msg_UpdateLatest toast) fires only on a
#     manual check that genuinely found no update — never as the answer
#     when an update is pending.
# Negative test: run with -Negative to verify the script FAILS on the old
# (v0.12) pattern — unconditional stamp + reminder throttle + failed
# suppression on every check.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$main = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')

if ($Negative) {
  # Simulate the v0.12 bug: stamp on every check, throttle on the
  # reminder, suppress failed versions on manual checks too.
  $main = $main -replace '(?s)if \(!info\.Available\)\s*\{\s*s\.LastUpdateCheckUtc = DateTime\.UtcNow;\s*try \{ _settings\.Save\(\); \} catch \{ \}\s*\}',
    's.LastUpdateCheckUtc = DateTime.UtcNow; try { _settings.Save(); } catch { }'
  $main = $main -replace 'if \(s\.LastUpdateCheckUtc != default && DateTime\.UtcNow - s\.LastUpdateCheckUtc < interval\) return;',
    'if (s.LastUpdateCheckUtc != default && DateTime.UtcNow - s.LastUpdateCheckUtc < interval) return; if (s.LastUpdateReminderUtc != default && DateTime.UtcNow - s.LastUpdateReminderUtc < interval) return;'
  $main = $main -replace 'else if \(!force && _failedUpdateVersions\.Contains',
    'else if (_failedUpdateVersions.Contains'
}

# 1. No reminder throttle anywhere in the check.
if ($main -match 'LastUpdateReminderUtc != default && DateTime\.UtcNow - s\.LastUpdateReminderUtc < interval') { $errors += "MainWindow: automatic update check still throttles on LastUpdateReminderUtc (a dismiss must never suppress a re-prompt)" }
# 2. The check-time stamp lives ONLY in the no-update branch.
if ($main -notmatch '(?s)if \(!info\.Available\)\s*\{.{0,300}?LastUpdateCheckUtc = DateTime\.UtcNow;') { $errors += "MainWindow: LastUpdateCheckUtc is not stamped only when no update was found (throttle must apply to the up-to-date case only)" }
if ($main -match '(?s)CheckForUpdateAsync\(\);\s*s\.LastUpdateCheckUtc = DateTime\.UtcNow;') { $errors += "MainWindow: LastUpdateCheckUtc is stamped unconditionally after every check (a pending update would throttle the next check)" }
# 3. Failed suppression is manual-bypassed, automatic-kept.
if ($main -notmatch '!force && _failedUpdateVersions\.Contains\(info\.LatestVersion\)') { $errors += "MainWindow: failed-version suppression does not bypass on manual checks (the user asking to check again must get the popup and a retry)" }
if ($main -notmatch '_failedUpdateVersions\.Contains\(info\.LatestVersion\)') { $errors += "MainWindow: failed-version suppression missing (automatic checks must not loop a failed popup in one session)" }
# 4. Dismiss still records the reminder (audit trail).
if ($main -notmatch 'LastUpdateReminderUtc = DateTime\.UtcNow') { $errors += "MainWindow: dismiss no longer records LastUpdateReminderUtc (the reminder timestamp is the audit trail)" }
# 5. Up-to-date message only when genuinely up-to-date (manual check).
if ($main -notmatch '(?s)if \(info\.Available\).*?else if \(force\)\s*\{[^}]*?Msg_UpdateLatest') { $errors += "MainWindow: Msg_UpdateLatest (up-to-date) toast is not confined to the no-update branch of a manual check" }

if ($errors.Count -gt 0) {
  Write-Host "check-updater-reprompt FAILED:"; $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-updater-reprompt OK (throttle only when up-to-date; dismiss never suppresses a pending update; manual check retries a failed version, automatic checks do not loop it; up-to-date message only when genuinely up-to-date)."
