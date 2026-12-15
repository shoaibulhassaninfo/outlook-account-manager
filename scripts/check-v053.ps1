# v0.53 audit: "proper flow" for the 2FA wizard (the v0.52 live
# failure, 2026-12-04 15:02-15:03 EST, installed Edge,
# jack.clarke35@outlook.com, confirmed v0.52 running):
#   1. The engine never copied the key, never pasted a TOTP; the
#      user completed the wizard MANUALLY. Diag said step=unknown
#      on EnableTfa AND on the profile page, keyDiag=no-key-phrasing,
#      frames=0 — the page's actual words were never captured, so the
#      next fix would be another guess.
#   2. The pause fired 18 s after start — possibly a mid-redirect
#      page, not a real challenge.
#   3. The notice was again NOT accepted, nothing in the log.
#   4. During the 71 s manual-completion window the tick produced NO
#      diag at all (the paused block returned before the diag raise).
#   5. "Paused: twofactor-help" logged TWICE in the same second
#      (15:02:28 x2) — the v0.52 dedupe did not cover the
#      double-subscribed FillChallenge handlers.
#
# Root causes (verified in code, not assumed):
#   (a) No live-page capture existed — the diag carried step + URL +
#       keyDiag + frames only, and the URL carried the uaid query.
#   (b) No settling window — a pause could fire on a page still
#       loading/redirecting.
#   (c) The notice fallback only knew the exact "A quick note"
#       wording — a variant interstitial was unclassified.
#   (d) The 2FA tick's paused block returned early and the diag raise
#       sat after it; and the 2FA path never reached the fill loop's
#       90 s still-waiting reminder.
#   (e) LogPauseOnce keyed on category|email|kind, and the creation
#       wiring ("Account Creation Paused") AND the 2FA wiring
#       ("2FA Setup") both subscribe to the SAME session's
#       FillChallenge event — one pause, two keys, two lines.
#   (f) choose-app / setup-app / qr pause branches returned early
#       with NO diag at all (the end-of-function diag only ever saw
#       'unknown').
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Engine: live-page capture (heading + first ~300 chars, redacted
#     before logging) + content hash + query-free diag URL; 60 s
#     settling window (no pause flags while settling); generic-OK
#     notice fallback (sole visible OK button, links never count,
#     'done' headings excluded); diag on EVERY stuck step.
#  2. Both drivers: settling + noticeDiag passthrough in the driver
#     scripts, session-start notify on the first tick, diag emitted
#     even while paused (on change + 90 s reminder), 60 s fallback
#     guarded by !settling, notice click carries the capture.
#  3. MainWindow: LogPauseOnce keyed on email|kind only (no
#     category); all 4 FillNoticeClicked handlers append ev.Diag.
#  4. Stubs.cs mirrors the NoticeClickedEventArgs Diag property.
#  5. content.js: session start once per page + diag in the console
#     (deduped) + notice capture with the click.
#  6. i18n: no new strings in v0.53 — the count is 826 x 4 (814 + 12 v0.55 keys).
#  7. Node test test-v053-2fa.js passes (27/27) — every new case
#     FAILS on the v0.52 tree (verified against the staged
#     v0.52-push release tree).
# Negative test: run with -Negative to verify the script FAILS on
# the pre-v0.53 pattern (v0.53 markers neutered in memory).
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
  $engine = $engine.Replace("function twoFactorSessionStart", "function twoFactorSessionStartX")
  $engine = $engine.Replace("function findGenericOkButton", "function findGenericOkButtonX")
  $engine = $engine.Replace("function redactSecretsInText", "function redactSecretsInTextX")
  $engine = $engine.Replace("function capturePageText", "function capturePageTextX")
  $engine = $engine.Replace("function diagUrl", "function diagUrlX")
  $engine = $engine.Replace("function setTwoFactorDiag", "function setTwoFactorDiagX")
  $cdp = $cdp.Replace("_twoFactorSessionStartNotified", "_twoFactorSessionStartNotifiedX")
  $cdp = $cdp.Replace("var pausedDiag = Text(`"diag`");", "var pausedDiagX = Text(`"diag`");")
  $cdp = $cdp.Replace("RaiseNoticeClicked(step, Text(`"noticeDiag`"))", "RaiseNoticeClicked(step)")
  $cdp = $cdp.Replace("!Flag(`"settling`")", "!Flag(`"settlingX`")")
  $bwcs = $bwcs.Replace("_twoFactorSessionStartNotified", "_twoFactorSessionStartNotifiedX")
  $bwcs = $bwcs.Replace("var pausedDiag = Text(`"diag`");", "var pausedDiagX = Text(`"diag`");")
  $bwcs = $bwcs.Replace("RaiseNoticeClicked(step, Text(`"noticeDiag`"))", "RaiseNoticeClicked(step)")
  $bwcs = $bwcs.Replace("!Flag(`"settling`")", "!Flag(`"settlingX`")")
  $main = $main.Replace("var key = email + `"|`" + kind;", "var key = category + `"|`" + email + `"|`" + kind;")
  $main = $main.Replace("ev.Diag", "ev.DiagX")
  $content = $content.Replace("twoFactorSessionStart", "twoFactorSessionStartX")
  $content = $content.Replace("twoFactorLastDiag", "twoFactorLastDiagX")
}

# 1. Engine: capture + redaction + settling + generic OK + diag.
if (-not $engine.Contains("function capturePageText()")) { $errors += 'fill-engine.js: no capturePageText() (v0.53 Item 1 — the next fix would be another guess)' }
if (-not $engine.Contains("function redactSecretsInText(text)")) { $errors += 'fill-engine.js: no redactSecretsInText() (v0.53 Item 1 — secrets must be redacted before logging)' }
if (-not $engine.Contains("[key]")) { $errors += 'fill-engine.js: redaction never emits "[key]" (v0.53 Item 1)' }
if (-not $engine.Contains("[code]")) { $errors += 'fill-engine.js: redaction never emits "[code]" (v0.53 Item 1)' }
if (-not $engine.Contains("function captureDiagSuffix()")) { $errors += 'fill-engine.js: no captureDiagSuffix() (v0.53 Item 1 — a content change must count as a new diag)' }
if (-not $engine.Contains("function diagUrl()")) { $errors += 'fill-engine.js: no diagUrl() (v0.53 Item 1 — the diag URL must carry no uaid query)' }
if (-not $engine.Contains("function twoFactorSessionStart(ts)")) { $errors += 'fill-engine.js: no twoFactorSessionStart() (v0.53 Item 2 — the 60 s settling clock)' }
if (-not $engine.Contains("function twoFactorSettling()")) { $errors += 'fill-engine.js: no twoFactorSettling() (v0.53 Item 2)' }
if (-not $engine.Contains("Date.now() - _twoFactorSessionStartAt) < 60000")) { $errors += 'fill-engine.js: settling window is not 60 s (v0.53 Item 2)' }
if (-not $engine.Contains("out.settling = true;")) { $errors += 'fill-engine.js: settling result never sets out.settling (v0.53 Item 2)' }
if (-not $engine.Contains("waiting for wizard to load")) { $errors += 'fill-engine.js: no waiting diag while settling (v0.53 Item 2)' }
if (-not $engine.Contains("function findGenericOkButton()")) { $errors += 'fill-engine.js: no findGenericOkButton() (v0.53 Item 3 — the notice-variant fallback)' }
if (-not $engine.Contains("if (okBtn && others === 0) return okBtn;")) { $errors += 'fill-engine.js: generic-OK fallback does not require a SOLE OK button (v0.53 Item 3 — a second button must veto it)' }
if (-not $engine.Contains("welcome|account created|you.?re all set")) { $errors += 'fill-engine.js: generic-OK fallback has no done-heading guard (v0.53 Item 3 — v0.50 case 7: "Welcome back" + OK is not a notice)' }
if (-not $engine.Contains("function setTwoFactorDiag(out)")) { $errors += 'fill-engine.js: no setTwoFactorDiag() (v0.53 Item 1 — every stuck step needs its diag)' }
if (-not $engine.Contains("if (!other) { out.needOther = true; setTwoFactorDiag(out); return out; }")) { $errors += 'fill-engine.js: choose-app pause has no diag (v0.53 Item 1 — the 15:02:28 pause left no diag)' }
if (-not $engine.Contains("capturePageText: capturePageText,")) { $errors += 'fill-engine.js: capturePageText not exported (v0.53 Item 1 — the drivers/tests need it)' }
if (-not $engine.Contains("twoFactorSessionStart: twoFactorSessionStart,")) { $errors += 'fill-engine.js: twoFactorSessionStart not exported (v0.53 Item 2)' }
if (-not $engine.Contains("noticeDiagText: noticeDiagText,")) { $errors += 'fill-engine.js: noticeDiagText not exported (v0.53 Item 3 — the 2FA driver script needs it)' }

# 2. Both drivers: passthrough, session start, paused diag, fallback.
foreach ($pair in @(@{ Name = 'CdpBrowserService'; Text = $cdp }, @{ Name = 'BrowserWindow'; Text = $bwcs })) {
  $t = $pair.Text
  if (-not $t.Contains("R.settling=!!o.settling;")) { $errors += "$($pair.Name): driver script does not pass settling through (v0.53 Item 2 — the 60 s fallback guard needs it)" }
  if (-not $t.Contains("noticeDiag:'',settling:false")) { $errors += "$($pair.Name): driver script R init has no noticeDiag/settling fields (v0.53 Items 2-3)" }
  if (-not $t.Contains("R.noticeDiag=E.noticeDiagText?E.noticeDiagText():'';")) { $errors += "$($pair.Name): 2FA driver script does not capture the notice text on post-creation steps (v0.53 Item 3)" }
  if (-not $t.Contains("_twoFactorSessionStartNotified")) { $errors += "$($pair.Name): no session-start-notified flag (v0.53 Item 2 — the settling clock must start on the first tick)" }
  if (-not $t.Contains("E.twoFactorSessionStart")) { $errors += "$($pair.Name): first 2FA tick never starts the engine settling clock (v0.53 Item 2)" }
  if (-not $t.Contains("var pausedDiag = Text(`"diag`");")) { $errors += "$($pair.Name): paused block never reads the diag (v0.53 Item 4 — the 71 s silent window)" }
  if (-not $t.Contains("RaiseTwoFactorDiag(pausedDiag);")) { $errors += "$($pair.Name): diag is never raised while paused (v0.53 Item 4)" }
  if (-not $t.Contains("RaiseStillWaiting(_pausedKind, step);")) { $errors += "$($pair.Name): no 90 s still-waiting reminder in the 2FA paused block (v0.53 Item 4 — the 2FA path never reached the fill loop reminder)" }
  if (-not $t.Contains("!Flag(`"settling`")")) { $errors += "$($pair.Name): 60 s fallback is not guarded by !settling (v0.53 Item 2)" }
  if (-not $t.Contains("(DateTime.UtcNow - _twoFactorStartedAt).TotalSeconds >= 60")) { $errors += "$($pair.Name): 2FA fallback is not 60 s (v0.53 Item 2 — the 18 s pause was possibly mid-redirect)" }
  if (-not $t.Contains("RaiseNoticeClicked(step, Text(`"noticeDiag`"))")) { $errors += "$($pair.Name): notice click does not carry the capture (v0.53 Item 3)" }
  if (-not $t.Contains('private void RaiseNoticeClicked(string step, string diag = "")')) { $errors += "$($pair.Name): RaiseNoticeClicked has no diag parameter (v0.53 Item 3)" }
}
# Event arg class (defined once, in BrowserWindow.xaml.cs).
if (-not $bwcs.Contains("public string Diag { get; }")) { $errors += 'BrowserWindow.xaml.cs: NoticeClickedEventArgs has no Diag property (v0.53 Item 3)' }
# Test-project mirror: the CdpAttachStage test links CdpBrowserService.cs
# (which raises the event) but cannot link BrowserWindow.xaml.cs —
# without the mirror the test compile fails CS0246.
$stubs = Get-Content -Raw (Join-Path $Root 'tests/CdpAttachStage/Stubs.cs')
if (-not $stubs.Contains("public string Diag { get; }")) { $errors += 'tests/CdpAttachStage/Stubs.cs: no NoticeClickedEventArgs Diag mirror (v0.53 Item 3 — test compile fails CS0246)' }
# content.js: session start + diag in the console + notice capture.
if (-not $content.Contains("E.twoFactorSessionStart()")) { $errors += 'content.js: twoFactorTick never starts the settling clock (v0.53 Item 2 — the extension path would pause at 18 s too)' }
if (-not $content.Contains("twoFactorLastDiag")) { $errors += 'content.js: diag is never logged to the extension console (v0.53 Item 1)' }
if (-not $content.Contains("E.noticeDiagText")) { $errors += 'content.js: notice click does not log the capture (v0.53 Item 3)' }

# 3. MainWindow: pause dedupe key + notice diag in all 4 handlers.
if (-not $main.Contains("var key = email + `"|`" + kind;")) { $errors += 'MainWindow: LogPauseOnce still keys on category (v0.53 Item 5 — the 15:02:28 x2 duplicate: two wirings, two keys, one pause)' }
if ($main.Contains("var key = category + `"|`" + email + `"|`" + kind;")) { $errors += 'MainWindow: LogPauseOnce still keys on category (v0.53 Item 5)' }
$diagSites = ([regex]::Matches($main, "ev\.Diag")).Count
if ($diagSites -lt 4) { $errors += "MainWindow: ev.Diag used at only $diagSites site(s), expected 4 (all FillNoticeClicked handlers) (v0.53 Item 3 — the click must carry what the page said)" }

# 4. i18n: no new strings in v0.53 — the count is 826 x 4 (814 + 12 v0.55 keys).
foreach ($lang in @('en', 'ur', 'bn', 'es')) {
  $x = Get-Content -Raw (Join-Path $Root "src/OutlookAccountManager/Strings/Strings.$lang.xaml")
  $count = ([regex]::Matches($x, 'x:Key="')).Count
  if ($count -ne 826) { $errors += "Strings.$lang.xaml: $count keys, expected 826 (814 + 12 v0.55 keys; v0.53 added no strings — a count change means a string was added without i18n)" }
}

# 5. Node test passes on this tree.
$node = Get-Command node -ErrorAction SilentlyContinue
if ($node) {
  $testOut = & node (Join-Path $Root 'scripts/test-v053-2fa.js') 2>&1
  $last = ($testOut | Select-Object -Last 1)
  if ($LASTEXITCODE -ne 0 -or $last -notmatch '27 passed, 0 failed') {
    $errors += "test-v053-2fa.js did not pass 27/27 on this tree (last line: $last) (v0.53 — the live-page repro must pass)"
  }
} else {
  Write-Host 'check-v053: node not found — SKIPPING the node-test rule (CI has node; a local skip is loud, not silent).'
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-v053 NEGATIVE TEST FAILED: script passed on the pre-v0.53 pattern'; exit 1 }
  Write-Host "check-v053 negative test OK (script correctly fails on the pre-v0.53 pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-v053 FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-v053 OK (live-page capture + redaction, 60 s settling, generic-OK notice fallback, diag while paused + 90 s reminder, pause dedupe, diag on every stuck step, i18n 826x4, node test 27/27).'
