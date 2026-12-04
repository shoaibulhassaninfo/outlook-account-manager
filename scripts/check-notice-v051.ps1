# Notice driver audit (v0.51, Item 1 — the v0.50 live failure).
# Catches regressions in the notice / passkey / stay-signed-in handling
# at build time instead of on the user's PC.
#
# ROOT CAUSES (Shoaib, 2026-12-03 00:14-00:21 EST, bulk eviewilson66 +
# eviewilson75 on Edge): both accounts reached the "A quick note about
# your Microsoft account" notice and the engine NEVER clicked OK — he
# clicked it by hand (~00:17:40), the flow only then saved (00:17:42/
# 44). No noticeDiag line in the log at all. The v0.50 item-9 fix was
# in the ENGINE, but the DRIVERS never ran it live:
#   (a) WATCH MODE: FillDriverScript returned early when paused
#       (d.watch) without ever calling fillStep for notice/passkey/
#       staysignedin — while paused, the notice branch was dead.
#   (b) CHALLENGE SHADOW: challengePresent() ran BEFORE detectStep,
#       so a challenge marker on the notice page hid the notice.
#   (c) DONE RACE: the first 'done' tick finished the loop before a
#       late-rendering notice appeared.
#   (d) 2FA DRIVER: TwoFactorDriverScript only ran twoFactorStep(),
#       which returns 'unknown' on a notice page — the wizard stalled
#       silently (the 3-minute gap 00:17:44-00:21:02).
#   (e) SILENT SUCCESS: even a working OK click logged nothing.
# FIX (v0.51 item 1): the driver scripts handle the post-creation step
# FIRST (before the challenge check and before the watch return) and
# report noticeClicked; the 2FA driver script clicks the notice via
# detectStep + fillStep and reports action 'postcreation'; the C#
# drivers require TWO consecutive 'done' ticks and log every notice
# click; content.js has the same done-streak + 2FA preamble + a
# paused-block notice check. test-v051-notice.js reproduces (a), (b)
# and (d) against the REAL driver script text (fail-before on the
# v0.50 tree: 14/17 fail, incl. OK-not-clicked in watch mode and the
# 'phone' challenge shadow).
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. FillDriverScript (both drivers): notice-first block before the
#     challenge check, reporting noticeClicked; R init carries it.
#  2. TwoFactorDriverScript (both drivers): detectStep preamble with
#     action 'postcreation' on a post-creation step.
#  3. Both C# drivers: two-tick done confirmation + FillNoticeClicked
#     event + raise on the click.
#  4. MainWindow logs the notice click (creation + 2FA wirings).
#  5. content.js: done-streak, 2FA preamble, paused-block notice check.
#  6. Node test test-v051-notice.js exists and runs green.
# Negative test: run with -Negative to verify the script FAILS on the
# pre-v0.51 pattern (notice-first block neutered, 2FA preamble neutered,
# done-confirmation neutered, content.js streak neutered).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$errors = @()

$cdp = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/Services/CdpBrowserService.cs')
$bwcs = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/Views/BrowserWindow.xaml.cs')
$main = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/MainWindow.xaml.cs')
$content = Get-Content -Raw (Join-Path $Root 'extension/content.js')

if ($Negative) {
  $cdp = $cdp.Replace("R.noticeClicked=!!_nr.waiting", "R.noticeClicked=false")
  $bwcs = $bwcs.Replace("R.noticeClicked=!!_nr.waiting", "R.noticeClicked=false")
  $cdp = $cdp.Replace("R.action='postcreation'", "R.action=''")
  $bwcs = $bwcs.Replace("R.action='postcreation'", "R.action=''")
  $cdp = $cdp.Replace("if (_doneConfirmTicks < 1) { _doneConfirmTicks++; return; }", "if (_doneConfirmTicks < 0) { _doneConfirmTicks++; return; }")
  $bwcs = $bwcs.Replace("if (_doneConfirmTicks < 1) { _doneConfirmTicks++; return; }", "if (_doneConfirmTicks < 0) { _doneConfirmTicks++; return; }")
  $content = $content.Replace("doneStreak++;", "doneStreak += 2;")
}

# 1. FillDriverScript (both drivers): notice-first, before challenge.
foreach ($pair in @(@{ Name = 'CdpBrowserService'; Text = $cdp }, @{ Name = 'BrowserWindow'; Text = $bwcs })) {
  $t = $pair.Text
  if (-not $t.Contains("var _pc=E.detectStep();")) { $errors += "$($pair.Name): FillDriverScript has no notice-first detectStep (v0.51 Item 1a — the notice branch is dead while paused)" }
  if (-not $t.Contains("if(_pc==='notice'||_pc==='passkey'||_pc==='staysignedin'){var _nr=E.fillStep(_pc,d);R.step=_pc;R.noticeClicked=!!_nr.waiting;")) { $errors += "$($pair.Name): FillDriverScript has no notice-first fillStep block reporting noticeClicked (v0.51 Item 1a/b)" }
  if (-not $t.Contains("noticeClicked:false")) { $errors += "$($pair.Name): FillDriverScript R init lacks noticeClicked (v0.51 Item 1e)" }
  $pcIdx = $t.IndexOf("var _pc=E.detectStep();")
  $chIdx = $t.IndexOf("var ch=E.challengePresent();")
  if ($pcIdx -ge 0 -and $chIdx -ge 0 -and $pcIdx -gt $chIdx) { $errors += "$($pair.Name): the notice-first block runs AFTER challengePresent (v0.51 Item 1b — a challenge marker shadows the notice)" }
}

# 2. TwoFactorDriverScript (both drivers): preamble with postcreation.
foreach ($pair in @(@{ Name = 'CdpBrowserService'; Text = $cdp }, @{ Name = 'BrowserWindow'; Text = $bwcs })) {
  $t = $pair.Text
  if (-not $t.Contains("var _ps=E.detectStep();")) { $errors += "$($pair.Name): TwoFactorDriverScript has no detectStep preamble (v0.51 Item 1d — the wizard stalls on 'unknown' at a notice)" }
  if (-not $t.Contains("R.action='postcreation'")) { $errors += "$($pair.Name): TwoFactorDriverScript does not report action postcreation (v0.51 Item 1d)" }
}

# 3. Both C# drivers: two-tick done confirmation + notice-click event.
foreach ($pair in @(@{ Name = 'CdpBrowserService'; Text = $cdp }, @{ Name = 'BrowserWindow'; Text = $bwcs })) {
  $t = $pair.Text
  if (-not $t.Contains("_doneConfirmTicks")) { $errors += "$($pair.Name): no _doneConfirmTicks field (v0.51 Item 1c — the first 'done' tick finishes the loop before a late notice renders)" }
  if (-not $t.Contains("if (_doneConfirmTicks < 1) { _doneConfirmTicks++; return; }")) { $errors += "$($pair.Name): no two-tick done confirmation (v0.51 Item 1c)" }
  if (-not $t.Contains("FillNoticeClicked")) { $errors += "$($pair.Name): no FillNoticeClicked event (v0.51 Item 1e — a working click is invisible in the Logs)" }
  if (-not $t.Contains("RaiseNoticeClicked(step, Text(`"noticeDiag`"))")) { $errors += "$($pair.Name): the notice click is never raised (v0.51 Item 1e) — v0.53: the click carries the page capture (noticeDiag)" }
}

# 4. MainWindow logs the notice click (creation + 2FA wirings).
if (-not $main.Contains("button click kar diya, aage barh rahe hain.")) { $errors += 'MainWindow: no log for a notice click on the creation driver (v0.51 Item 1e)' }
if (-not $main.Contains("button click kar diya, wizard aage badhega.")) { $errors += 'MainWindow: no log for a notice click on the 2FA driver (v0.51 Item 1e)' }

# 5. content.js: done-streak, 2FA preamble, paused-block notice check.
if (-not $content.Contains("var doneStreak = 0;")) { $errors += 'content.js: no doneStreak (v0.51 Item 1c — extension path finishes on the first done poll)' }
if (-not $content.Contains("doneStreak++;")) { $errors += 'content.js: done-streak never increments (v0.51 Item 1c)' }
if (-not $content.Contains("var _ps = E.detectStep();")) { $errors += 'content.js: twoFactorTick has no detectStep preamble (v0.51 Item 1d — extension wizard stalls on a notice)' }
if (-not $content.Contains("!pausedForNotice")) { $errors += 'content.js: paused block has no notice check (v0.51 Item 1a — extension path)' }

# 6. Node test exists and runs green.
$noticeTest = Join-Path $Root 'scripts/test-v051-notice.js'
if (-not (Test-Path $noticeTest)) { $errors += 'scripts/test-v051-notice.js missing' }
else {
  $tn = Get-Content -Raw $noticeTest
  foreach ($marker in 'notice in watch mode: OK clicked', 'notice + challenge marker: OK clicked', '2FA driver on notice page: action is postcreation', 'plain inbox still reports done', 'no OK button: noticeNoButton reported') {
    if (-not $tn.Contains($marker)) { $errors += "test-v051-notice.js does not cover '$marker'" }
  }
  if (-not $Negative) {
    & node $noticeTest
    if ($LASTEXITCODE -ne 0) { $errors += 'node scripts/test-v051-notice.js FAILED (see output above)' }
  }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-notice-v051 NEGATIVE TEST FAILED: script passed on the pre-v0.51 pattern'; exit 1 }
  Write-Host "check-notice-v051 negative test OK (script correctly fails on the pre-v0.51 pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-notice-v051 FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-notice-v051 OK (notice-first driver block before challenge + watch return on both drivers, 2FA postcreation preamble on both, two-tick done confirmation + FillNoticeClicked on both drivers, MainWindow logs, content.js streak + preamble + paused check, test-v051-notice.js green).'
