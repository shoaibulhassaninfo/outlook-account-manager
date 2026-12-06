# v0.52 audit: framed 2FA pages, recovery Next, pause-log dedupe,
# diagnostics in Logs (the v0.51 live failure, 2026-12-03 03:02-03:09
# EST, installed Edge, robert.anderson310):
#   1. Notice NOT clicked (OK visible), nothing in the logs.
#   2. 2FA key page: "Secret key:" + 4 groups visible, engine paused
#      "Paused: twofactor-help" — no OTP generated/pasted.
#   3. Recovery page ("Two-step verification is turned on", code
#      visible, Next button) — engine did NOT click Next.
#   4. "Paused: twofactor-help" re-logged every ~4-5 s.
#   5. "logs mein kuch nahi aata" — no reason for any stall in Logs.
#
# Root causes (verified in code, not assumed):
#   (a) The key reader scanned the TOP frame only (CDP
#       Runtime.evaluate is top-frame; content.js runs per frame but
#       the CDP path never iterated frames). If the 2FA content sits
#       in an iframe, the top-frame scan sees nothing.
#   (b) detectTwoFactorStep returns 'qr' when the "I'll scan a bar
#       code instead" link is present — that link is present ON the
#       key page — so the key-read failure was swallowed silently
#       (keyUnreadable/keyDiag only set in the 'key'/'verify-code'
#       branches, never 'qr'), and the engine could click the link
#       and HIDE the key.
#   (c) Recovery Next: the button finder covered button/[role=button]/
#       a/input[type=submit] with EXACT text only — <input
#       type="button"> and "Next →" labels were missed; and the 2FA
#       tick returned early on 'unknown' while paused and NEVER
#       resumed (RunTwoFactorTickAsync resumed on ANY non-identity/
#       signin/unknown step — which re-paused on the next tick).
#   (d) The pause log was double-subscribed (bulk creation wiring +
#       2FA wiring on one session) and PauseForChallenge logged on
#       every tick.
#   (e) keyDiag only reached the extension console (content.js log),
#       never the app Logs panel — so the user saw nothing.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Engine: frame-aware readers (collectDocs / *_In(doc) wrappers),
#     "Secret key:"-anchored read, qr guard (never click CantScan
#     while key text is visible; keyUnreadable + keyDiag on the qr
#     path), widened wizard-advance button finder (input[type=button]
#     + text-contains fallback), noAdvanceButton + diag on the
#     twoFactorStep result.
#  2. Both drivers: noAdvanceButton + diag passthrough in the driver
#     scripts, events + raises, pause dedupe in PauseForChallenge,
#     resume only on genuine progress.
#  3. MainWindow: LogPauseOnce used by all 4 FillChallenge handlers,
#     TwoFactorNoAdvanceButton + TwoFactorDiag subscriptions in both
#     2FA wirings, startup version + exe-path log.
#  4. i18n: the 3 new keys exist in all 4 languages (814 x 4).
#  5. Node test test-v052-2fa.js passes (16/16) — it reproduces the
#     three live pages and must FAIL on the v0.51 tree.
# Negative test: run with -Negative to verify the script FAILS on the
# pre-v0.52 pattern (frame helpers neutered, qr guard neutered,
# noAdvanceButton passthrough neutered, LogPauseOnce neutered).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$errors = @()

$engine = Get-Content -Raw (Join-Path $Root 'extension/fill-engine.js')
$cdp = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/Services/CdpBrowserService.cs')
$bwcs = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/Views/BrowserWindow.xaml.cs')
$main = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/MainWindow.xaml.cs')
$content = Get-Content -Raw (Join-Path $Root 'extension/content.js')

if ($Negative) {
  $engine = $engine.Replace("function collectDocs()", "function collectDocsX()")
  $engine = $engine.Replace("twoFactorReadKeyLabeled(doc)", "twoFactorReadKeyLabeledX(doc)")
  $cdp = $cdp.Replace("R.noAdvanceButton=!!o.noAdvanceButton;R.diag=o.diag||'';", "R.noAdvanceButton=false;R.diag='';")
  $bwcs = $bwcs.Replace("R.noAdvanceButton=!!o.noAdvanceButton;R.diag=o.diag||'';", "R.noAdvanceButton=false;R.diag='';")
  $main = $main.Replace("LogPauseOnce(", "LogPauseOnceX(")
  $main = $main.Replace("TwoFactorNoAdvanceButton +=", "TwoFactorNoAdvanceButtonX +=")
}

# 1. Engine: frame-aware readers + labeled key read + qr guard.
if (-not $engine.Contains("function collectDocs()")) { $errors += 'fill-engine.js: no collectDocs() (v0.52 Item 2 — top-frame-only scan misses framed 2FA content)' }
if (-not $engine.Contains("function twoFactorReadKeyIn(doc)")) { $errors += 'fill-engine.js: no doc-scoped twoFactorReadKeyIn (v0.52 Item 2)' }
if (-not $engine.Contains("function twoFactorReadRecoveryCodeIn(doc)")) { $errors += 'fill-engine.js: no doc-scoped twoFactorReadRecoveryCodeIn (v0.52 Item 3)' }
if (-not $engine.Contains("function postCreationOverlayIn(doc)")) { $errors += 'fill-engine.js: no doc-scoped postCreationOverlayIn (v0.52 Item 1 — framed notice)' }
if (-not $engine.Contains("function findWizardAdvanceButtonIn(doc)")) { $errors += 'fill-engine.js: no doc-scoped findWizardAdvanceButtonIn (v0.52 Item 3)' }
if (-not $engine.Contains("function twoFactorReadKeyLabeled(doc)")) { $errors += 'fill-engine.js: no "Secret key:"-anchored read (v0.52 Item 2 — the live page shows the label + key)' }
if (-not $engine.Contains("input[type=`"button`"]")) { $errors += 'fill-engine.js: wizard-advance finder does not cover input[type="button"] (v0.52 Item 3 — the live recovery Next)' }
if (-not $engine.Contains("noAdvanceButton = true")) { $errors += 'fill-engine.js: no noAdvanceButton flag on recovery/finishing pages (v0.52 Item 3 — a missing Next must be loud)' }
if (-not $engine.Contains("setDiagOnce(out, 'step='")) { $errors += 'fill-engine.js: no diag on stuck 2FA steps (v0.52 Item 4 — "logs mein kuch nahi aata")' }
# v0.54 (Item 5): the pin used to be "out.diag = 'step='" — the diag is
# still built with the 'step=' prefix, now routed through setDiagOnce
# so an identical consecutive diag logs once instead of every tick.
# qr guard: key visible => keyUnreadable + keyDiag, never click CantScan.
if (-not $engine.Contains("if (anyDocBodyMatches(/secret key/i))")) { $errors += 'fill-engine.js: no qr-path guard for visible key text (v0.52 Item 2 — the engine clicked CantScan and hid the key)' }
if (-not $engine.Contains("keyUnreadable = true;")) { $errors += 'fill-engine.js: qr path never reports keyUnreadable (v0.52 Item 2)' }

# 2. Both drivers: passthrough, events, dedupe, resume-on-progress.
foreach ($pair in @(@{ Name = 'CdpBrowserService'; Text = $cdp }, @{ Name = 'BrowserWindow'; Text = $bwcs })) {
  $t = $pair.Text
  if (-not $t.Contains("R.noAdvanceButton=!!o.noAdvanceButton;R.diag=o.diag||'';")) { $errors += "$($pair.Name): driver script does not pass noAdvanceButton + diag through (v0.52 Items 3-4)" }
  if (-not $t.Contains("TwoFactorNoAdvanceButton")) { $errors += "$($pair.Name): no TwoFactorNoAdvanceButton event (v0.52 Item 3)" }
  if (-not $t.Contains("TwoFactorDiag")) { $errors += "$($pair.Name): no TwoFactorDiag event (v0.52 Item 4)" }
  if (-not $t.Contains("_twoFactorNoAdvanceButtonLogged")) { $errors += "$($pair.Name): no once-per-episode flag for noAdvanceButton (v0.52 Item 3)" }
  if (-not $t.Contains("_twoFactorLastDiag")) { $errors += "$($pair.Name): no once-per-value flag for diag (v0.52 Item 4)" }
  if (-not $t.Contains("RaiseTwoFactorNoAdvanceButton(step)")) { $errors += "$($pair.Name): noAdvanceButton is never raised (v0.52 Item 3)" }
  if (-not $t.Contains("RaiseTwoFactorDiag(diag)")) { $errors += "$($pair.Name): diag is never raised (v0.52 Item 4)" }
  if (-not $t.Contains("if (_challengePaused && _pausedKind == kind) return;")) { $errors += "$($pair.Name): PauseForChallenge has no same-kind early return (v0.52 Item 4 — the 4-5 s log spam)" }
  if (-not $t.Contains("var progressStep = step is `"key`" or `"recovery`"")) { $errors += "$($pair.Name): 2FA resume does not check for genuine progress (v0.52 Item 3 — resume-on-any-step re-paused every tick)" }
  if (-not $t.Contains("var clickedSomething = !string.IsNullOrEmpty(Text(`"action`"))")) { $errors += "$($pair.Name): 2FA resume does not treat a driver click as progress (v0.52 Item 3)" }
  if (-not $t.Contains("var codeReady = step == `"verify-code`"")) { $errors += "$($pair.Name): 2FA resume does not treat a key now available on verify-code as progress (v0.52 Item 3)" }
}
# Event arg classes (defined once, in BrowserWindow.xaml.cs).
if (-not $bwcs.Contains("class TwoFactorNoAdvanceButtonEventArgs")) { $errors += 'BrowserWindow.xaml.cs: no TwoFactorNoAdvanceButtonEventArgs (v0.52 Item 3)' }
if (-not $bwcs.Contains("class TwoFactorDiagEventArgs")) { $errors += 'BrowserWindow.xaml.cs: no TwoFactorDiagEventArgs (v0.52 Item 4)' }
# Test-project mirrors: the CdpAttachStage test links CdpBrowserService.cs
# (which raises both events) but cannot link BrowserWindow.xaml.cs —
# without mirrors the test compile fails CS0246 (caught by
# check-cdp-attach-logging.ps1 in the full build.ps1 run).
$stubs = Get-Content -Raw (Join-Path $Root 'tests/CdpAttachStage/Stubs.cs')
if (-not $stubs.Contains("class TwoFactorNoAdvanceButtonEventArgs")) { $errors += 'tests/CdpAttachStage/Stubs.cs: no TwoFactorNoAdvanceButtonEventArgs mirror (v0.52 Item 3 — test compile fails CS0246)' }
if (-not $stubs.Contains("class TwoFactorDiagEventArgs")) { $errors += 'tests/CdpAttachStage/Stubs.cs: no TwoFactorDiagEventArgs mirror (v0.52 Item 4 — test compile fails CS0246)' }
# content.js: noAdvanceButton reaches the help banner like codeInputMissing.
if (-not $content.Contains("res.noAdvanceButton")) { $errors += 'content.js: twoFactorTick ignores noAdvanceButton (v0.52 Item 3 — the extension path would stay silent)' }

# 3. MainWindow: LogPauseOnce everywhere, subscriptions, startup log.
$pauseSites = ([regex]::Matches($main, "LogPauseOnce\(`"")).Count
if ($pauseSites -lt 4) { $errors += "MainWindow: LogPauseOnce used at only $pauseSites site(s), expected 4 (2 creation + 2 2FA FillChallenge handlers) (v0.52 Item 4 — the double-subscription log spam)" }
if (-not $main.Contains("TwoFactorNoAdvanceButton +=")) { $errors += 'MainWindow: TwoFactorNoAdvanceButton is never subscribed (v0.52 Item 3)' }
if (-not $main.Contains("TwoFactorDiag +=")) { $errors += 'MainWindow: TwoFactorDiag is never subscribed (v0.52 Item 4)' }
if (-not $main.Contains("Log_StartedFmt")) { $errors += 'MainWindow: startup log does not use Log_StartedFmt (v0.52 Item 5 — the running version + exe path must be in the Logs)' }
if (-not $main.Contains("Environment.ProcessPath")) { $errors += 'MainWindow: startup log does not include the exe path (v0.52 Item 5 — a stale copy elsewhere is invisible without it)' }

# 4. i18n: the 3 new keys in all 4 languages (814 x 4).
foreach ($lang in @('en', 'ur', 'bn', 'es')) {
  $x = Get-Content -Raw (Join-Path $Root "src/OutlookAccountManager/Strings/Strings.$lang.xaml")
  foreach ($key in @('Log_StartedFmt', 'Log_TwoFactorNoButtonFmt', 'Log_TwoFactorDiagFmt')) {
    if (-not $x.Contains("x:Key=`"$key`"")) { $errors += "Strings.$lang.xaml: missing $key (v0.52 — i18n must stay 814 x 4)" }
  }
}

# 5. Node test passes on this tree.
$node = Get-Command node -ErrorAction SilentlyContinue
if ($node) {
  $testOut = & node (Join-Path $Root 'scripts/test-v052-2fa.js') 2>&1
  $last = ($testOut | Select-Object -Last 1)
  if ($LASTEXITCODE -ne 0 -or $last -notmatch '16 passed, 0 failed') {
    $errors += "test-v052-2fa.js did not pass 16/16 on this tree (last line: $last) (v0.52 — the live-page repro must pass)"
  }
} else {
  Write-Host 'check-v052: node not found — SKIPPING the node-test rule (CI has node; a local skip is loud, not silent).'
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-v052 NEGATIVE TEST FAILED: script passed on the pre-v0.52 pattern'; exit 1 }
  Write-Host "check-v052 negative test OK (script correctly fails on the pre-v0.52 pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-v052 FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-v052 OK (frame-aware 2FA readers + Secret-key read + qr guard, recovery Next widened + noAdvanceButton, pause dedupe + resume-on-progress, diag in Logs, startup version log, i18n 814x4, node test 16/16).'
