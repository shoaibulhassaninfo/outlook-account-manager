# Bulk stall visibility audit (v0.51, Item 3 — the v0.50 live failure).
#
# ROOT CAUSE (Shoaib, 2026-12-03 00:14-00:21 EST, bulk eviewilson66):
# after manual DOB + Next + recovery mail, the engine did nothing
# until he intervened — and the Logs showed nothing for minutes. The
# resume path itself works (paused branch resumes when the step
# advances), but every pause kind except dobnext/notice was SILENT in
# the Logs: the FillChallenge handler logged only dobnext + notice, so
# an OTP / phone / captcha pause left no line at all, and a long pause
# on one kind never re-logged. A stall was indistinguishable from a
# dead engine.
# FIX (v0.51 item 3): log EVERY pause kind (Log_WaitingForFmt, all
# four FillChallenge wirings) and remind the Logs at most once per
# 90 s while still paused on the same kind (FillStillWaiting, both
# drivers, clock set at pause start).
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Both drivers: FillStillWaiting event + 90 s clock + raise in
#     the paused branch; PauseForChallenge starts the clock.
#  2. MainWindow: Log_WaitingForFmt used in all FillChallenge wirings
#     (creation built-in + CDP, 2FA built-in + CDP) and the key exists
#     in all four language files; FillStillWaiting subscribed on both
#     creation drivers.
# Negative test: run with -Negative to verify the script FAILS on the
# pre-v0.51 pattern (reminder threshold neutered, generic pause log
# neutered).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$errors = @()

$cdp = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/Services/CdpBrowserService.cs')
$bwcs = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/Views/BrowserWindow.xaml.cs')
$main = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/MainWindow.xaml.cs')

if ($Negative) {
  $cdp = $cdp.Replace("TotalMinutes >= 1.5", "TotalMinutes >= 9999")
  $bwcs = $bwcs.Replace("TotalMinutes >= 1.5", "TotalMinutes >= 9999")
  $main = $main.Replace('L.T("Log_WaitingForFmt"', 'L.T("Log_WaitingForFmtX"')
  $main = $main.Replace('LogPauseOnce("', 'LogPauseOnceX("')
}

# 1. Both drivers: still-waiting reminder.
foreach ($pair in @(@{ Name = 'CdpBrowserService'; Text = $cdp }, @{ Name = 'BrowserWindow'; Text = $bwcs })) {
  $t = $pair.Text
  if (-not $t.Contains("FillStillWaiting")) { $errors += "$($pair.Name): no FillStillWaiting event (v0.51 Item 3 — a minutes-long pause is invisible)" }
  if (-not $t.Contains("_lastStillWaitingUtc")) { $errors += "$($pair.Name): no still-waiting clock (v0.51 Item 3)" }
  if (-not $t.Contains("TotalMinutes >= 1.5")) { $errors += "$($pair.Name): no 90 s still-waiting threshold (v0.51 Item 3)" }
  if (-not $t.Contains("RaiseStillWaiting(_pausedKind, step)")) { $errors += "$($pair.Name): the still-waiting reminder is never raised in the paused branch (v0.51 Item 3)" }
  if (-not $t.Contains("_lastStillWaitingUtc = DateTime.UtcNow;")) { $errors += "$($pair.Name): PauseForChallenge does not start the still-waiting clock (v0.51 Item 3)" }
}

# 2. MainWindow: every pause kind logged + still-waiting subscribed.
# v0.52 (Item 4): the 4 handlers log through the LogPauseOnce dedupe
# wrapper (2 s window — the double-subscription log spam), so count
# the wrapper's call sites; the wrapper itself must still use
# Log_WaitingForFmt, so the pause text is unchanged.
$waitingUses = ([regex]::Matches($main, 'LogPauseOnce\("')).Count
if ($waitingUses -lt 4) { $errors += "MainWindow: LogPauseOnce used at only $waitingUses site(s), expected 4 (creation built-in + CDP, 2FA built-in + CDP) (v0.51 Item 3 — a silent pause kind leaves the Logs dead; v0.52 Item 4 — the dedupe wrapper)" }
if (-not $main.Contains('L.T("Log_WaitingForFmt", email, kind)')) { $errors += 'MainWindow: LogPauseOnce does not log via Log_WaitingForFmt (v0.52 Item 4 — the pause text must stay the same)' }
if (-not $main.Contains("Abhi bhi '")) { $errors += 'MainWindow: no still-waiting reminder log (v0.51 Item 3)' }
if (-not $main.Contains("FillStillWaiting +=")) { $errors += 'MainWindow: FillStillWaiting is never subscribed (v0.51 Item 3)' }
foreach ($lang in @('en', 'ur', 'bn', 'es')) {
  $strings = Get-Content -Raw (Join-Path $Root "src/OutlookAccountManager/Strings/Strings.$lang.xaml")
  if (-not $strings.Contains('x:Key="Log_WaitingForFmt"')) { $errors += "Strings.$lang.xaml: Log_WaitingForFmt missing (v0.51 Item 3 — i18n must stay 814x4)" }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-bulk-stall-v051 NEGATIVE TEST FAILED: script passed on the pre-v0.51 pattern'; exit 1 }
  Write-Host "check-bulk-stall-v051 negative test OK (script correctly fails on the pre-v0.51 pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-bulk-stall-v051 FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-bulk-stall-v051 OK (90 s still-waiting reminder on both drivers, clock set at pause start, every pause kind logged via Log_WaitingForFmt in all 4 wirings, key present x4).'
