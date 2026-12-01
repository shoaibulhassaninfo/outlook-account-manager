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
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. detectStep checks the notice/passkey/stay-signed-in headings
#     BEFORE returning 'done' on the account home page.
#  2. The notice regex is the broad /a quick note/i (not the full
#     phrase only) — a short heading still detects.
#  3. fillStep('notice') clicks the OK button (findButtonByText
#     ok/okay/got it); fillStep('passkey') clicks Cancel/Skip/Not
#     now (page-level only — a native Windows Hello dialog is
#     outside the page); fillStep('staysignedin') clicks No.
#  4. Node test: scripts/test-post-creation-steps.js exists and
#     covers the notice on the account home page (full + short
#     heading), the passkey Cancel, the stay-signed-in No, and the
#     plain-home-page negative.
# Negative test: run with -Negative to verify the script FAILS on
# the old pattern - the overlay check removed (notice returns
# 'done') and the notice regex narrowed back to the full phrase.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$errors = @()

$engine = Get-Content -Raw (Join-Path $Root 'extension/fill-engine.js')

if ($Negative) {
  # Simulate the pre-0.40 pattern: the overlay check on the account
  # home page is gone (notice returns 'done') and the notice regex
  # is narrowed back to the full phrase only.
  $engine = $engine.Replace("if (/a quick note/i.test(hb)) return 'notice';", "if (/a quick note about your microsoft account/i.test(hb)) return 'notice';")
}

# 1. The overlay check runs BEFORE the 'done' return on the account
# home page: inside the account.microsoft.com '/' block, the
# notice/passkey/stay-signed-in tests must come before its
# return 'done'; (scoped to that block — 'done' appears all over
# the engine, so a file-wide IndexOf would false-fail).
$homeIdx = $engine.IndexOf("if (host === 'account.microsoft.com'")
if ($homeIdx -lt 0) { $errors += 'fill-engine: detectStep has no account.microsoft.com home-page block' }
else {
  $homeBlock = $engine.Substring($homeIdx, [Math]::Min(1200, $engine.Length - $homeIdx))
  $doneInBlock = $homeBlock.IndexOf("return 'done';")
  foreach ($pin in @(@{ Name = 'notice'; Text = "if (/a quick note/i.test(hb)) return 'notice';" }, @{ Name = 'stay-signed-in'; Text = "if (/stay signed in/i.test(hb)) return 'staysignedin';" }, @{ Name = 'passkey'; Text = "if (/create a passkey|set up a passkey|passkey/i.test(hb)) return 'passkey';" })) {
    $idx = $homeBlock.IndexOf($pin.Text)
    if ($idx -lt 0) { $errors += "fill-engine: detectStep has no $($pin.Name) check on the account home page (it returns done instead)" }
    elseif ($doneInBlock -ge 0 -and $idx -gt $doneInBlock) { $errors += "fill-engine: the $($pin.Name) check runs AFTER the done return in the account home block (the overlay is never detected)" }
  }
}

# 2. The notice regex is the broad /a quick note/i in BOTH places
# (the early account-home check AND the later heading fallback).
if (-not $engine.Contains("if (/a quick note/i.test(h)) return 'notice';")) { $errors += 'fill-engine: the heading-fallback notice regex is not the broad /a quick note/i (a short heading misses)' }

# 3. The three branches click their buttons.
if (-not $engine.Contains("var okBtn = findButtonByText(/^(ok|okay|got it)$/i);")) { $errors += 'fill-engine: notice branch does not click OK (findButtonByText ok/okay/got it)' }
if (-not $engine.Contains("var cancelBtn = findButtonByText(/^(cancel|skip|not now|no thanks|i.?ll do this later|maybe later)$/i);")) { $errors += 'fill-engine: passkey branch does not click Cancel/Skip (page-level only)' }
if (-not $engine.Contains("var noBtn = findButtonByText(/^no$/i);")) { $errors += 'fill-engine: stay-signed-in branch does not click No' }

# 4. Node test exists and covers the cases.
$postTest = Join-Path $Root 'scripts/test-post-creation-steps.js'
if (-not (Test-Path $postTest)) { $errors += 'scripts/test-post-creation-steps.js missing' }
else {
  $t = Get-Content -Raw $postTest
  foreach ($marker in 'notice on the account home page detects as notice', 'short "A quick note" heading detects as notice', 'passkey prompt detects as passkey', '"Stay signed in?" detects as staysignedin', 'plain account home page still reports done') {
    if (-not $t.Contains($marker)) { $errors += "test-post-creation-steps.js does not cover '$marker'" }
  }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-post-creation NEGATIVE TEST FAILED: script passed on the pre-0.40 pattern'; exit 1 }
  Write-Host "check-post-creation negative test OK (script correctly fails on the pre-0.40 pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-post-creation FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-post-creation OK (notice/passkey/stay-signed-in checked before done on the account home page + broad /a quick note/i in both places + OK/Cancel/No branches + test-post-creation-steps.js).'
