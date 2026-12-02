# Post-creation steps audit (v0.40, Item 4 + v0.25 Items 7-9,
# part of the local-first gate). Catches regressions in the steps
# that run AFTER an account is created, at build time instead of
# on the user's PC. Verified trace (0.39 tree, stub-DOM
# reproduction):
#   - The bug was in detectStep: for account.microsoft.com '/' it
#     returned 'done' BEFORE the notice/passkey/stay-signed-in
#     heading checks — the notice is a MODAL on the account home
#     page, so the engine reported 'done' and never ran the notice
#     branch ("A quick note about your Microsoft account" + OK was
#     never clicked). Same shape for the passkey prompt on that
#     page. The heading fallback used the FULL phrase only
#     ("a quick note about your microsoft account") — a short
#     "A quick note" heading missed too.
#   - The fix: the overlay check (notice / passkey / stay-signed-in)
#     runs BEFORE the 'done' return on account.microsoft.com, and
#     the notice regex is broadened to /a quick note/i in both
#     places. A plain account home page (no overlay text) still
#     reports 'done' — the negative case pins that.
# v0.42 (Edge live): the overlay check is now postCreationOverlay()
# (ALL headings + the notice's exact title phrase in body text —
# the old first-heading-only read missed a modal behind a page h1),
# the outlook.live.com inbox branch asks it too (it returned done
# without ever looking), both C# driver scripts ask the engine
# first on the inbox page, and "Stay signed in?" clicks YES (the
# v0.25 NO issued a session-only cookie, so the login died on
# browser close — the live v0.41 Edge login-persist failure).
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. detectStep checks the overlay (postCreationOverlay) BEFORE
#     returning 'done' on the account home page AND on the
#     outlook.live.com inbox page.
#  2. The notice regex is the broad /a quick note/i in the overlay
#     helper (not the full phrase only) — a short heading still
#     detects.
#  3. fillStep('notice') clicks the OK button (findButtonByText
#     ok/okay/got it); fillStep('passkey') clicks Cancel/Skip/Not
#     now (page-level only — a native Windows Hello dialog is
#     outside the page); fillStep('staysignedin') clicks YES (v0.42:
#     the session must persist — the v0.25 NO is reversed).
#  4. Node tests exist and cover the cases (post-creation steps +
#     v0.42 Edge CDP repros).
#  5. Both C# driver scripts (CDP + built-in) ask the engine first
#     on the outlook.live.com inbox page (no blind done).
#  6. v0.50 (Item 9 — the 12:22 live report: the "A quick note"
#     notice after recovery mail + OTP is not auto-clicked): the
#     notice modal's heading is not the page's first h1/h2, the OK
#     button can carry its label in aria-label/title only, and the
#     notice can sit in an iframe. findButtonByText matches
#     aria-label/title; fillStep('notice') reports noticeNoButton +
#     noticeDiag when no OK is found; both manifests run content
#     scripts in all frames; test-v050-notice.js runs green.
# Negative test: run with -Negative to verify the script FAILS on
# the old pattern - the overlay call removed (notice returns
# 'done'), the staysignedin Yes back to No, and the driver-script
# engine-first check removed.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$errors = @()

$engine = Get-Content -Raw (Join-Path $Root 'extension/fill-engine.js')
$cdp = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/Services/CdpBrowserService.cs')
$bwcs = Get-Content -Raw (Join-Path $Root 'src/OutlookAccountManager/Views/BrowserWindow.xaml.cs')
$man = Get-Content -Raw (Join-Path $Root 'extension/manifest.json')
$manFf = Get-Content -Raw (Join-Path $Root 'extension/manifest.firefox.json')

if ($Negative) {
  # Simulate the pre-v0.42 pattern: the overlay calls are gone
  # (notice returns 'done'), stay-signed-in is back to No, and the
  # driver scripts short-circuit done on the inbox page.
  $engine = $engine.Replace("var _ov0 = postCreationOverlay();", "var _ov0 = '';")
  $engine = $engine.Replace("var _ovH = postCreationOverlay();", "var _ovH = '';")
  $engine = $engine.Replace("var yesBtn = findButtonByText(/^yes$/i);", "var noBtn = findButtonByText(/^no$/i);")
  $cdp = $cdp.Replace("var _os=E.detectStep();if(_os!=='notice'&&_os!=='passkey'&&_os!=='staysignedin')", "var _os='done';if(true)")
  $bwcs = $bwcs.Replace("var _os=E.detectStep();if(_os!=='notice'&&_os!=='passkey'&&_os!=='staysignedin')", "var _os='done';if(true)")
  # v0.50 (Item 9): simulate the pre-0.50 notice handling — OK found
  # by visible text only, no loud diagnostic, framed notices unseen.
  $engine = $engine.Replace("el.getAttribute('aria-label') || el.getAttribute('title')", "''")
  $engine = $engine.Replace('res.noticeNoButton = true;', 'res.noticeNoButton = false;')
  $man = $man.Replace('"all_frames": true', '"all_frames": false')
  $manFf = $manFf.Replace('"all_frames": true', '"all_frames": false')
}

# 1. The overlay check runs BEFORE the 'done' return on the account
# home page AND on the outlook.live.com inbox page (scoped blocks —
# 'done' appears all over the engine, so a file-wide IndexOf would
# false-fail).
$homeIdx = $engine.IndexOf("if (host === 'account.microsoft.com'")
if ($homeIdx -lt 0) { $errors += 'fill-engine: detectStep has no account.microsoft.com home-page block' }
else {
  $homeBlock = $engine.Substring($homeIdx, [Math]::Min(1500, $engine.Length - $homeIdx))
  $doneInBlock = $homeBlock.IndexOf("return 'done';")
  $ovInBlock = $homeBlock.IndexOf('postCreationOverlay()')
  if ($ovInBlock -lt 0) { $errors += 'fill-engine: the account home block never calls postCreationOverlay() (the overlay is never detected)' }
  elseif ($doneInBlock -ge 0 -and $ovInBlock -gt $doneInBlock) { $errors += 'fill-engine: the overlay check runs AFTER the done return in the account home block (the overlay is never detected)' }
}
$mailIdx = $engine.IndexOf("if (host === 'outlook.live.com'")
if ($mailIdx -lt 0) { $errors += 'fill-engine: detectStep has no outlook.live.com branch' }
else {
  $mailBlock = $engine.Substring($mailIdx, [Math]::Min(600, $engine.Length - $mailIdx))
  if ($mailBlock.IndexOf('postCreationOverlay()') -lt 0) { $errors += 'fill-engine: the outlook.live.com branch never calls postCreationOverlay() (a notice modal on the inbox page reports done)' }
}
if (-not $engine.Contains('function postCreationOverlay()')) { $errors += 'fill-engine: postCreationOverlay() missing (v0.42: ALL headings + body-text title phrase)' }

# 2. The notice regex is the broad /a quick note/i in the overlay
# helper (not the full phrase only) — a short heading still detects.
if (-not $engine.Contains("if (/a quick note/i.test(heads)) return 'notice';")) { $errors += 'fill-engine: postCreationOverlay does not use the broad /a quick note/i on headings (a short heading misses)' }

# 3. The three branches click their buttons.
if (-not $engine.Contains("var okBtn = findButtonByText(/^(ok|okay|got it)$/i);")) { $errors += 'fill-engine: notice branch does not click OK (findButtonByText ok/okay/got it)' }
if (-not $engine.Contains("var cancelBtn = findButtonByText(/^(cancel|skip|not now|no thanks|i.?ll do this later|maybe later)$/i);")) { $errors += 'fill-engine: passkey branch does not click Cancel/Skip (page-level only)' }
if (-not $engine.Contains("var yesBtn = findButtonByText(/^yes$/i);")) { $errors += 'fill-engine: stay-signed-in branch does not click YES (v0.42: the session must persist — NO is the live login-persist failure)' }

# 4. Node tests exist and cover the cases.
$postTest = Join-Path $Root 'scripts/test-post-creation-steps.js'
if (-not (Test-Path $postTest)) { $errors += 'scripts/test-post-creation-steps.js missing' }
else {
  $t = Get-Content -Raw $postTest
  foreach ($marker in 'notice on the account home page detects as notice', 'short "A quick note" heading detects as notice', 'passkey prompt detects as passkey', '"Stay signed in?" detects as staysignedin', '"Stay signed in?" Yes is clicked', 'plain account home page still reports done') {
    if (-not $t.Contains($marker)) { $errors += "test-post-creation-steps.js does not cover '$marker'" }
  }
}
$edgeTest = Join-Path $Root 'scripts/test-v042-edge-cdp.js'
if (-not (Test-Path $edgeTest)) { $errors += 'scripts/test-v042-edge-cdp.js missing (v0.42 Edge CDP repros)' }
else {
  $te = Get-Content -Raw $edgeTest
  foreach ($marker in 'Fluent containers + pre-selected country: Next clicked', 'notice modal behind page h1 detected as notice', 'notice on outlook.live.com/mail detected as notice', 'Stay signed in? YES is clicked', 'plain inbox still reports done') {
    if (-not $te.Contains($marker)) { $errors += "test-v042-edge-cdp.js does not cover '$marker'" }
  }
}

# 5. Both C# driver scripts ask the engine first on the inbox page.
foreach ($pair in @(@{ Name = 'CdpBrowserService'; Text = $cdp }, @{ Name = 'BrowserWindow'; Text = $bwcs })) {
  if (-not $pair.Text.Contains("var _os=E.detectStep();if(_os!=='notice'&&_os!=='passkey'&&_os!=='staysignedin')")) { $errors += "$($pair.Name) : the FillDriverScript must ask the engine first on outlook.live.com (v0.42: a notice modal on the inbox page must not report done)" }
}

# 6. v0.50 (Item 9): notice OK hardening.
if (-not $engine.Contains("el.getAttribute('aria-label') || el.getAttribute('title')")) { $errors += 'fill-engine: findButtonByText does not match aria-label/title (v0.50 Item 9 — an icon-only OK button is missed)' }
if (-not $engine.Contains('res.noticeNoButton = true;')) { $errors += 'fill-engine: notice branch does not report noticeNoButton (v0.50 Item 9 — a missing OK ticks silently instead of a loud diagnostic)' }
if (-not $engine.Contains('res.noticeDiag = noticeDiagText();')) { $errors += 'fill-engine: notice branch does not report noticeDiag (v0.50 Item 9)' }
if (-not $engine.Contains('function noticeDiagText()')) { $errors += 'fill-engine: noticeDiagText() missing (v0.50 Item 9 — what the engine saw on the notice page)' }
if (-not $man.Contains('"all_frames": true')) { $errors += 'extension/manifest.json : content_scripts must set all_frames (v0.50 Item 9 — a framed notice is unseen)' }
if (-not $manFf.Contains('"all_frames": true')) { $errors += 'extension/manifest.firefox.json : content_scripts must set all_frames (v0.50 Item 9 — a framed notice is unseen)' }
$noticeTest = Join-Path $Root 'scripts/test-v050-notice.js'
if (-not (Test-Path $noticeTest)) { $errors += 'scripts/test-v050-notice.js missing' }
else {
  $tn = Get-Content -Raw $noticeTest
  foreach ($marker in 'notice detected when it is not the first heading', 'aria-label-only OK button is found and clicked', 'no OK button reports noticeNoButton', 'diag names the MS-host iframe') {
    if (-not $tn.Contains($marker)) { $errors += "test-v050-notice.js does not cover '$marker' (v0.50 Item 9 pin)" }
  }
  if (-not $Negative) {
    & node $noticeTest
    if ($LASTEXITCODE -ne 0) { $errors += 'node scripts/test-v050-notice.js FAILED (see output above)' }
  }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-post-creation NEGATIVE TEST FAILED: script passed on the pre-v0.42 pattern'; exit 1 }
  Write-Host "check-post-creation negative test OK (script correctly fails on the pre-v0.42 pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-post-creation FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-post-creation OK (postCreationOverlay before done on account home + inbox, broad /a quick note/i, OK/Cancel/YES branches, post-creation + v0.42 Edge tests, engine-first inbox check on both drivers; v0.50 Item 9: aria-label/title OK match + noticeNoButton/noticeDiag + all_frames manifests + test-v050-notice.js green).'
