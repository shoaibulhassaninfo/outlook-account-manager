# Email half-fill + verify-before-Next audit (v0.29, Items 7 + 11,
# part of the local-first gate). Catches regressions in the auto-fill
# verify-before-Next discipline at build time instead of on the user's
# PC. Verified trace (0.29 tree, stub-DOM reproduction):
#   - The bug was the EMAIL branch (~1589): it only typed into an
#     EMPTY field (`if (val && !emailEl.value)`) and reported
#     filled=true on ANY non-empty value — a half-typed address
#     sailed through to Next (the 03:37 screenshot: empty field +
#     "Enter your email address"). Same defect in password, name and
#     recovery. The Next gate (allStepFieldsFilled) asked only "is
#     there ANY value" — the second half of the defect.
#   - The chain died mid-type: typeField killed the running chain
#     with cancelTyping() whenever a new chain started, so a step
#     flip mid-type murdered the email chain and left the address
#     half-typed; a partial value was never retyped.
#   - Item 11 root cause (the 03:47 type->clear loop): after the
#     full address was typed, ensureDomainOutlook() opened the
#     domain selector's custom dropdown — the re-render/blur cleared
#     the typed email; the next tick retyped it, the dropdown
#     cleared it again. The full address already carries the domain
#     and Microsoft picks it from the value, so the domain drive was
#     deleted entirely; dropdown-select is DOB-only now.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. writeVerifiedField + writeFailureText exist and are exported.
#  2. Email/password/name/recovery branches verify with
#     writeVerifiedField (exact value, 3 chains, then writeFailure)
#     — the old empty-only writeTextField calls are gone from them.
#  3. Chain resilience: a chain for ANOTHER field is waited on, never
#     killed; a detached element aborts the chain; retry attempts are
#     counted per ELEMENT (a failure on one page must not refuse the
#     same value on the next page).
#  4. Passwords never appear in a write-failure reason.
#  5. Next gate: email/password/name/recovery verify the EXACT wanted
#     value (retry mode accepts the bare username, rejects the full
#     address); the old `return e && !!e.value;` is gone.
#  6. Drivers surface writeFailure on the dobFailure pattern: both
#     FillDriverScript copies carry it, both drivers raise a
#     FillWriteFailed event after a 3-tick streak, MainWindow logs it
#     at all 4 fill sites, the extension mirrors it (content.js
#     banner + background.js forward), the built-in browser banners
#     it with Bw_WriteBannerFmt.
#  7. Item 11: the domain drive is DELETED (no ensureDomainOutlook /
#     findDomainSelect / domainShowsOutlook anywhere); fillCustom-
#     Dropdown is called ONLY for month/day/year; the country is set
#     from a native <select> only (a custom country dropdown is left
#     alone, with the reason noted); the dob branch never clicks Next
#     on an empty country.
#  8. Node test: scripts/test-email-fill.js exists and covers the
#     partial-value gate, the truncating-field exhaustion, the
#     chain-kill scenario, the detached-element abort, the retry-fill
#     bare username, the domain/country dropdown cuts and the DOB
#     dropdowns still working.
#  9. Neighbours untouched: DOB writeYearField + its verify/retry
#     still present; the DOB custom dropdowns (month/day/year) still
#     driven; the pause rule (CAPTCHA/phone/OTP only) unchanged.
# 10. v0.32 (React desync, the 07:17 screenshot): the typing chain
#     writes every character through the NATIVE prototype setter
#     (setNativeValueOnly) — a direct el.value = assign updates
#     React's value tracker but NOT the component state, so the
#     field looks filled while React's state stays empty and Next
#     fails with "Enter your email address" + the field clears.
#     writeVerifiedField + writeYearField run a BLUR test before
#     trusting a value (blur makes React re-render; a desynced
#     field clears and the retry repairs it). The Node test covers
#     it with a React-tracker stub (mkReactInput).
# Negative test: run with -Negative to verify the script FAILS on the
# old pattern - writeVerifiedField renamed back to writeTextField,
# the exact-value email gate removed, the domain drive re-added, the
# native-setter typing step replaced by a direct assignment, and the
# blur tests stripped.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$engine = Get-Content -Raw (Join-Path $Root 'extension/fill-engine.js')
$bw = Get-Content -Raw (Join-Path $src 'Views/BrowserWindow.xaml.cs')
$cdp = Get-Content -Raw (Join-Path $src 'Services/CdpBrowserService.cs')
$content = Get-Content -Raw (Join-Path $Root 'extension/content.js')
$bg = Get-Content -Raw (Join-Path $Root 'extension/background.js')
$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')

if ($Negative) {
  # Simulate the pre-0.29 pattern: no verify helper (branches fall
  # back to the empty-only writeTextField), no exact-value email
  # gate, and the domain drive back on the email step.
  $engine = $engine.Replace('writeVerifiedField', 'writeTextField')
  $engine = $engine.Replace('e.value !== want', 'e.value')
  # v0.32 negative: the old direct-assignment typing step (no native
  # setter) + the blur tests stripped. NOTE: the renames must NOT
  # leave the old name as a substring (e.g. 'blurTestedForX' still
  # Contains 'blurTestedFor') — use short names instead.
  $engine = $engine.Replace('if (!setNativeValueOnly(chain.el,', 'if (false) { // v0.32-neg')
  $engine = $engine.Replace('blurTestedFor', 'blurX')
  $engine = $engine.Replace('yearBlurTestedFor', 'yearBlurX')
  $engine = $engine + "`nvar _negDomain = fillCustomDropdown('domain', 'outlook.com');`n"
  $engine = $engine + "`nvar _negCountry = fillCustomDropdown('country', 'United States');`n"
  $engine = $engine + "`nfunction ensureDomainOutlook() { return 'done'; }`n"
}

# 1. Verify helpers exist and are exported.
foreach ($marker in 'function writeVerifiedField(', 'function writeFailureText(', 'writeVerifiedField: writeVerifiedField,', 'writeFailureText: writeFailureText,') {
  if (-not $engine.Contains($marker)) { $errors += "fill-engine: '$marker' missing (verify-before-Next helper lost)" }
}

# 2. All four text branches verify with writeVerifiedField.
foreach ($call in "writeVerifiedField(emailEl, val, true, 'email')", "writeVerifiedField(pwEl, data.password, true, 'password')", "writeVerifiedField(f, data.firstName, true, 'first name')", "writeVerifiedField(l, data.lastName, true, 'last name')", "writeVerifiedField(recEl, rec, true, 'recovery email')") {
  if (-not $engine.Contains($call)) { $errors += "fill-engine: branch does not verify with $call" }
}
if ($engine.Contains('writeTextField(emailEl, val, true)')) { $errors += 'fill-engine: email branch still uses the old empty-only writeTextField (partial value trusted)' }
if ($engine.Contains('writeTextField(pwEl, data.password, true)')) { $errors += 'fill-engine: password branch still uses the old empty-only writeTextField (partial value trusted)' }
# Exact post-checks after each write (a wrong value never counts).
foreach ($post in 'if (val && emailEl.value !== val) return res;', 'if (data.password && pwEl.value !== data.password) return res;', "if (f && data.firstName && f.value !== data.firstName) return res;", "if (!recEl.value || recEl.value !== rec) return res;") {
  if (-not $engine.Contains($post)) { $errors += "fill-engine: exact post-check missing: $post" }
}

# 3. Chain resilience: wait (never kill) another field's chain,
# abort on a detached element, attempts counted per element.
if (-not $engine.Contains('if (typingChain && typingChain.el !== el) return ''typing'';')) { $errors += 'fill-engine: typeField still kills another field''s running chain (half-type regression)' }
if (-not $engine.Contains('document.contains(chain.el)')) { $errors += 'fill-engine: typing chain has no detached-element abort (re-rendered page types into a dead node)' }
if (-not $engine.Contains('entry.el === el')) { $errors += 'fill-engine: verify attempts are not counted per element (a failure on one page refuses the same value on the next)' }

# 4. Passwords never appear in a write-failure reason.
if (-not $engine.Contains("if (fieldName === 'password') return 'password: 3 attempts, could not complete the password field';")) { $errors += 'fill-engine: writeFailureText does not withhold the password value' }

# 5. Next gate verifies the EXACT wanted value; the old any-value gate is gone.
if ($engine.Contains('return e && !!e.value;')) { $errors += 'fill-engine: email Next gate still uses the old any-value check (half-typed email passes)' }
foreach ($gate in 'e.value !== want', 'p.value !== data.password', 'f.value !== data.firstName', 'r.value !== String(data.recoveryEmail)') {
  if (-not $engine.Contains($gate)) { $errors += "fill-engine: Next gate does not verify the exact value ($gate)" }
}
if (-not $engine.Contains('usernameValueForRetry(data)')) { $errors += 'fill-engine: email Next gate does not accept the bare retry username' }

# 6. Drivers surface writeFailure on the dobFailure pattern.
foreach ($pair in @(@{ Name = 'CdpBrowserService FillDriverScript'; Text = $cdp }, @{ Name = 'BrowserWindow FillDriverScript'; Text = $bw })) {
  if (-not $pair.Text.Contains("writeFailure:''")) { $errors += "$($pair.Name): R literal has no writeFailure field (driver drops the reason)" }
  if (-not $pair.Text.Contains("R.writeFailure=res.writeFailure||'';")) { $errors += "$($pair.Name): R.writeFailure is not surfaced from the engine result" }
}
foreach ($pair in @(@{ Name = 'CdpBrowserService'; Text = $cdp }, @{ Name = 'BrowserWindow'; Text = $bw })) {
  if (-not $pair.Text.Contains('FillWriteFailedEventArgs')) { $errors += "$($pair.Name): FillWriteFailedEventArgs missing" }
  if (-not $pair.Text.Contains('_writeFailStreak')) { $errors += "$($pair.Name): no 3-tick write-failure streak (reason never reported once)" }
  if (-not $pair.Text.Contains('FillWriteFailed?.Invoke')) { $errors += "$($pair.Name): FillWriteFailed event never raised" }
}
if (-not $bw.Contains('L.T("Bw_WriteBannerFmt", writeFailure)')) { $errors += 'BrowserWindow: write failure is not bannered with Bw_WriteBannerFmt' }
$subs = ([regex]::Matches($mw, 'FillWriteFailed \+=')).Count
if ($subs -ne 4) { $errors += "MainWindow: FillWriteFailed subscribed at $subs site(s), expected 4 (window single, CDP single, window bulk, CDP bulk)" }
if (-not $content.Contains("type: 'writeFailed'")) { $errors += 'content.js: writeFailed is not sent to the extension background' }
if (-not $content.Contains("writeFailureTitle")) { $errors += 'content.js: write-failure banner title missing (no writeFailureTitle in the t() table)' }
if (-not $bg.Contains("msg.type === 'writeFailed'")) { $errors += 'background.js: writeFailed message is not forwarded to the app' }

# 7. Item 11: the domain drive is DELETED; dropdowns are DOB-only;
# the country is native-select only; the dob branch never clicks
# Next on an empty country.
foreach ($gone in 'function ensureDomainOutlook', 'function findDomainSelect', 'function domainShowsOutlook', 'ensureDomainOutlook:', 'findDomainSelect:', 'domainShowsOutlook:') {
  if ($engine.Contains($gone)) { $errors += "fill-engine: domain drive not deleted ('$gone' still present — the type->clear loop can return)" }
}
if ($engine.Contains("fillCustomDropdown('domain'")) { $errors += "fill-engine: fillCustomDropdown('domain', ...) still called (domain dropdown touched on some step)" }
if ($engine.Contains("fillCustomDropdown('country'")) { $errors += "fill-engine: fillCustomDropdown('country', ...) still called (country custom dropdown opened)" }
foreach ($dobKind in "fillCustomDropdown('month'", "fillCustomDropdown('day'", "fillCustomDropdown('year'") {
  if (-not $engine.Contains($dobKind)) { $errors += "fill-engine: DOB dropdown drive missing: $dobKind (dropdown-select is DOB-only — it must still work there)" }
}
if (-not $engine.Contains("noteDobFailure('country', 'control-not-found'")) { $errors += 'fill-engine: fillCountryField does not note the custom-dropdown reason (country failure goes silent)' }
if (-not $engine.Contains('if (!countryOk)')) { $errors += 'fill-engine: dob branch has no countryOk guard (Next clicks on an empty country)' }

# 8. Node test exists and covers the fixed cases.
$emailTest = Join-Path $Root 'scripts/test-email-fill.js'
if (-not (Test-Path $emailTest)) { $errors += 'scripts/test-email-fill.js missing' }
else {
  $t = Get-Content -Raw $emailTest
  foreach ($marker in 'half-typed email', 'truncat', 'chain', 'detached', 'bare username', 'domain dropdown NEVER touched', 'custom country', 'DOB custom dropdowns still fill', 'writeFailure') {
    if (-not $t.Contains($marker)) { $errors += "test-email-fill.js does not cover '$marker'" }
  }
}

# 9. Neighbours untouched: DOB verify/retry + dropdowns, pause rule.
if (-not $engine.Contains('writeYearField')) { $errors += 'fill-engine: year verify+retry lost (writeYearField missing — DOB regression)' }
if (-not $engine.Contains('STEP_RULES')) { $errors += 'fill-engine: STEP_RULES pause table missing' }
if (-not $content.Contains('pausedForWrite')) { $errors += 'content.js: write-failure pause/watch-mode state missing (pausedForWrite)' }

# 10. v0.32 React desync: native-setter typing + blur tests.
if (-not $engine.Contains('function setNativeValueOnly(')) { $errors += 'fill-engine: setNativeValueOnly missing (native prototype setter helper lost)' }
if (-not $engine.Contains("Object.getOwnPropertyDescriptor(proto, 'value').set")) { $errors += 'fill-engine: native setter lookup missing (setNativeValueOnly does not use the prototype setter)' }
$typeStart = $engine.IndexOf('function typeField(')
$typeEnd = $engine.IndexOf('function writeTextField(', $typeStart)
if ($typeStart -lt 0 -or $typeEnd -le $typeStart) { $errors += 'fill-engine: typeField span not found (cannot audit the typing step)' }
else {
  $typeSpan = $engine.Substring($typeStart, $typeEnd - $typeStart)
  if (-not $typeSpan.Contains('setNativeValueOnly(chain.el,')) { $errors += 'fill-engine: typing step does not write through the native setter (React desync returns — the 07:17 bug)' }
  # Every per-char direct assignment must be the stub-DOM fallback
  # guarded by the native setter — never a bare step write.
  $typeLines = $typeSpan -split "`n"
  for ($li = 0; $li -lt $typeLines.Count; $li++) {
    if ($typeLines[$li] -match 'chain\.el\.value\s*=') {
      $guarded = ($typeLines[$li] -match 'setNativeValueOnly') -or ($li -gt 0 -and $typeLines[$li - 1] -match 'setNativeValueOnly')
      if (-not $guarded) { $errors += "fill-engine: typing step has an UNGUARDED direct assignment (line $($li + 1) of typeField — React desync)" }
    }
  }
}
foreach ($blur in 'blurTestedFor', 'el.blur()', "return 'typing'; // re-check on the next tick") {
  if (-not $engine.Contains($blur)) { $errors += "fill-engine: writeVerifiedField blur test missing ('$blur' — a desynced value would pass the Next gate)" }
}
foreach ($yblur in 'yearBlurTestedFor', 'yearBlurFails') {
  if (-not $engine.Contains($yblur)) { $errors += "fill-engine: writeYearField blur test missing ('$yblur' — a desynced year would pass)" }
}
# NOTE: the fallback line itself (`try { chain.el.value = ... }`)
# still exists, guarded by `if (!setNativeValueOnly(...))` — it is
# the stub-DOM path (Node has no prototype setter) and the
# line-by-line guard check above is what pins it; do NOT add a bare
# Contains check for it here or the gate fails on its own fallback.
$emailTest10 = Join-Path $Root 'scripts/test-email-fill.js'
if (Test-Path $emailTest10) {
  $t10 = Get-Content -Raw $emailTest10
  foreach ($marker in 'mkReactInput', '_reactState', 'React STATE holds the full email', 'blur test catches the desync') {
    if (-not $t10.Contains($marker)) { $errors += "test-email-fill.js does not cover the React desync ('$marker')" }
  }
} else { $errors += 'scripts/test-email-fill.js missing (React desync cases live there)' }

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-email-fill NEGATIVE TEST FAILED: script passed on the old (pre-0.29) pattern'; exit 1 }
  Write-Host "check-email-fill negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-email-fill FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-email-fill OK (verify-before-Next on email/password/name/recovery + exact Next gate + chain wait/detached-abort/per-element attempts + password secrecy + writeFailure surfaced on both drivers + 4 MainWindow subscriptions + extension mirror + Item 11 domain drive deleted + dropdowns DOB-only + country native-only + no Next on empty country + test-email-fill.js; DOB + pause rule untouched + v0.32 React desync: native-setter typing + blur tests on writeVerifiedField/writeYearField + React-tracker stub cases).'
