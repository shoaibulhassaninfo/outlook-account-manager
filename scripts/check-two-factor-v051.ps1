# 2FA queue + code-put audit (v0.51, Item 2 — the v0.50 live failure).
#
# ROOT CAUSES (Shoaib, 2026-12-03 00:14-00:21 EST, bulk eviewilson66 +
# eviewilson75 on Edge):
#   (i) 66's 2FA setup never started: the queue is a SINGLE slot and
#       75 held it while its wizard was stuck (notice gap, item 1) and
#       then while the finish-confirm dialog waited for a Close click
#       (the slot frees only in ApplyTwoFactorCompletion / window
#       close / start failure). Nothing logged that 66 was queued or
#       that the slot was held — the wait was silent.
#   (ii) No TOTP code was generated/put for 75 even though its key IS
#       in the export: the code-put outcome (EnterTwoFactorCodeAsync
#       success/failure) was never logged, and the wizard's 'unknown'
#       stall had no watchdog — the 3-minute gap 00:17:44-00:21:02
#       produced no log line at all.
#   (iii) 75's recovery code was "saved" (log 00:21:02) but the export
#       read it empty: no code-level root cause was provable (save
#       path + read path both use the effective email; the save throws
#       on failure), so the fix is a read-back verification right after
#       every save — the next occurrence is loud at save time, not an
#       empty column later.
# FIX (v0.51 item 2): queue-wait + slot-free logging; a code-put event
# per attempt (logged ok/fail); a 90 s 'unknown'-with-progress stall
# watchdog on both drivers; read-back verification after every key /
# recovery-code save (all three save sites).
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Both drivers: TwoFactorCodePut event + raise per code attempt.
#  2. Both drivers: TwoFactorStalled event + 90 s unknown watchdog.
#  3. MainWindow: queue-wait log, slot-free log, code-put + stall
#     subscriptions (both 2FA wirings), read-back verification after
#     every key / recovery-code save.
# Negative test: run with -Negative to verify the script FAILS on the
# pre-v0.51 pattern (code-put raise neutered, stall watchdog neutered,
# queue-wait log neutered).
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
  $cdp = $cdp.Replace("RaiseCodePut(true, _twoFactorCodeAttempts)", "RaiseCodePutX(true, _twoFactorCodeAttempts)")
  $bwcs = $bwcs.Replace("RaiseCodePut(true, _twoFactorCodeAttempts)", "RaiseCodePutX(true, _twoFactorCodeAttempts)")
  $cdp = $cdp.Replace("TotalSeconds >= 90", "TotalSeconds >= 9999")
  $bwcs = $bwcs.Replace("TotalSeconds >= 90", "TotalSeconds >= 9999")
  $main = $main.Replace("2FA queue: ", "2FA queueX: ")
}

# 1. Both drivers: code-put event + raise per attempt.
foreach ($pair in @(@{ Name = 'CdpBrowserService'; Text = $cdp }, @{ Name = 'BrowserWindow'; Text = $bwcs })) {
  $t = $pair.Text
  if (-not $t.Contains("TwoFactorCodePut")) { $errors += "$($pair.Name): no TwoFactorCodePut event (v0.51 Item 2ii — a silent code-put failure is invisible)" }
  if (-not $t.Contains("RaiseCodePut(true, _twoFactorCodeAttempts)")) { $errors += "$($pair.Name): a successful code put is never raised (v0.51 Item 2ii)" }
  if (-not $t.Contains("RaiseCodePut(false, _twoFactorCodeAttempts)")) { $errors += "$($pair.Name): a failed code put is never raised (v0.51 Item 2ii)" }
}

# 2. Both drivers: 90 s unknown stall watchdog.
foreach ($pair in @(@{ Name = 'CdpBrowserService'; Text = $cdp }, @{ Name = 'BrowserWindow'; Text = $bwcs })) {
  $t = $pair.Text
  if (-not $t.Contains("TwoFactorStalled")) { $errors += "$($pair.Name): no TwoFactorStalled event (v0.51 Item 2ii — the 3-minute silent gap)" }
  if (-not $t.Contains("_twoFactorStalledLogged")) { $errors += "$($pair.Name): no stall-once flag (v0.51 Item 2ii)" }
  if (-not $t.Contains("TotalSeconds >= 90")) { $errors += "$($pair.Name): no 90 s unknown-stall threshold (v0.51 Item 2ii)" }
}

# 3. MainWindow: queue-wait + slot-free logs, subscriptions, read-back.
if (-not $main.Contains("2FA queue: ")) { $errors += 'MainWindow: no queue-wait log (v0.51 Item 2i — 66 waited silently)' }
if (-not $main.Contains("ke wizard ka intezaar kar raha hai")) { $errors += 'MainWindow: queue-wait log does not name the running wizard (v0.51 Item 2i)' }
if (-not $main.Contains("2FA slot khula (")) { $errors += 'MainWindow: no slot-free log (v0.51 Item 2i — the next start has no cause in the Logs)' }
if (-not $main.Contains("TOTP code dala gaya (")) { $errors += 'MainWindow: no log for a successful code put (v0.51 Item 2ii)' }
if (-not $main.Contains("TOTP code box mein code NAHI dala gaya (")) { $errors += 'MainWindow: no log for a failed code put (v0.51 Item 2ii)' }
if (-not $main.Contains("2FA wizard atka hua hai (")) { $errors += 'MainWindow: no log for a stalled wizard (v0.51 Item 2ii)' }
if (-not $main.Contains("TwoFactorCodePut +=")) { $errors += 'MainWindow: TwoFactorCodePut is never subscribed (v0.51 Item 2ii)' }
if (-not $main.Contains("TwoFactorStalled +=")) { $errors += 'MainWindow: TwoFactorStalled is never subscribed (v0.51 Item 2ii)' }
# Read-back verification after every save (key + both recovery sites).
if (-not $main.Contains("ReadTwoFactorKey(email)")) { $errors += 'MainWindow: no read-back after a 2FA key save (v0.51 Item 2iii — an empty export column is caught at save time)' }
$recReads = ([regex]::Matches($main, "ReadRecoveryCode\(email\)")).Count
if ($recReads -lt 2) { $errors += "MainWindow: recovery-code read-back present at only $recReads site(s), expected 2 (OnTwoFactorRecoveryCodeFound + OnTwoFactorCompleted) (v0.51 Item 2iii)" }
if (-not $main.Contains("save verification FAILED for")) { $errors += 'MainWindow: no loud log when a save read-back mismatches (v0.51 Item 2iii)' }

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-two-factor-v051 NEGATIVE TEST FAILED: script passed on the pre-v0.51 pattern'; exit 1 }
  Write-Host "check-two-factor-v051 negative test OK (script correctly fails on the pre-v0.51 pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-two-factor-v051 FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-two-factor-v051 OK (code-put event per attempt + 90 s unknown-stall watchdog on both drivers, queue-wait + slot-free logs, code-put + stall subscriptions, read-back verification after every key/recovery save).'
