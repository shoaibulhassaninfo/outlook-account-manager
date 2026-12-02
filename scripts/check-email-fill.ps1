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
#   - v0.34 (REBUILD): the chain itself was the bug — it was cut short
#     again (08:36 screenshot: "jamesmcca" + format error -> retype
#     -> loop). The chain is DELETED; writes are one atomic native-
#     setter write per field, and a Microsoft-rejected value is never
#     retyped (loop guard).
#   - Item 11 root cause (the 03:47 type->clear loop): after the
#     full address was typed, ensureDomainOutlook() opened the
#     domain selector's custom dropdown — the re-render/blur cleared
#     the typed email; the next tick retyped it, the dropdown
#     cleared it again. The full address already carries the domain
#     and Microsoft picks it from the value, so the domain drive was
#     deleted entirely; dropdown-select is country-only now (v0.50
#     Item 10 — MANUAL DOB: the month/day/year drive is deleted
#     with fillDobFields; only pickCountryFromListbox drives a
#     dropdown).
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. writeVerifiedField + writeFailureText exist and are exported.
#  2. Email/password/name/recovery branches verify with
#     writeVerifiedField (exact value, 3 sync attempts, then
#     writeFailure) — the old empty-only writeTextField calls are
#     gone from them, and the 4-arg (useTyping) form is gone too.
#  3. v0.34 (REBUILD): the typing chain is DELETED — no setTimeout/
#     setInterval/clearTimeout calls, no typingChain/humanTypingEnabled/
#     setHumanTyping/isTypingActive/typeField/writeTextField identifiers
#     anywhere in the engine; no fillStep typing guard; retry attempts
#     are counted per ELEMENT (a failure on one page must not refuse
#     the same value on the next page).
#  4. Passwords never appear in a write-failure reason.
#  5. Next gate: email/password/name/recovery verify the EXACT wanted
#     value (retry mode accepts the bare username, rejects the full
#     address); the old `return e && !!e.value;` is gone.
#  6. Drivers surface writeFailure on the dobFailure pattern: both
#     FillDriverScript copies carry it, both drivers raise a
#     FillWriteFailed event after a 3-tick streak, MainWindow logs it
#     at both fill sites (single window + single CDP; bulk reuses them
#     — v0.43 Item 11), the extension mirrors it (content.js
#     banner + background.js forward), the built-in browser banners
#     it with Bw_WriteBannerFmt.
#  7. Item 11: the domain drive is DELETED (no ensureDomainOutlook /
#     findDomainSelect / domainShowsOutlook anywhere); fillCustom-
#     Dropdown is called ONLY for month/day/year AND country (v0.43
#     Item 14 — Shoaib YES: the country listbox MAY be opened and the
#     wanted option clicked via pickCountryFromListbox, same machinery
#     as DOB, shown value verified after; the filter input is NEVER
#     typed); the dob branch never clicks Next on an empty country.
#  8. Node test: scripts/test-email-fill.js exists and covers the
#     partial-value gate, the truncating-field exhaustion, the
#     re-rendered element, the retry-fill bare username, the
#     domain/country dropdown cuts and the manual-DOB rules (the
#     engine never fills the DOB, the hand-picked DOB passes the
#     gate).
#  9. Neighbours: v0.50 (Item 10 — MANUAL DOB): writeYearField +
#     its verify/retry + the DOB custom dropdown drives
#     (month/day/year) are DELETED with fillDobFields — the engine
#     never writes the DOB; only the country listbox pick drives a
#     dropdown. The pause rule (CAPTCHA/phone/OTP only, + the
#     manual-DOB pause) unchanged.
# 10. v0.32 (React desync, the 07:17 screenshot) + v0.34 (REBUILD):
#     every write goes through the NATIVE prototype setter
#     (setNativeValueOnly) — a direct el.value = assign updates
#     React's value tracker but NOT the component state, so the
#     field looks filled while React's state stays empty and Next
#     fails with "Enter your email address" + the field clears.
#     writeVerifiedField runs an INLINE BLUR test (blurHolds)
#     before trusting a value (blur makes React re-render; a
#     desynced field clears and the retry repairs it). The sync
#     per-char write (typeTextSync) lives on in writeVerifiedField.
#     (writeYearField + the year sync write are DELETED with
#     fillDobFields in v0.50 Item 10.) The Node test covers it with
#     a React-tracker stub (mkReactInput).
# 11. v0.34 (REBUILD — the 08:36 loop guard): a visible Microsoft
#     validation error + a non-empty field => 'rejected' — the engine
#     NEVER retypes it (retype only if the field is EMPTY); the driver
#     banners the reason (rejectedText) and the user fixes it by hand,
#     and a hand-fixed exact value resumes by itself. A TAKEN error
#     is NOT a rejection (the retry flow still fills). A focused
#     non-empty field (the user is typing) => 'waiting', never
#     rewritten under their keystrokes. No res.typing anywhere.
#     (The DOB year 'waiting' lived in fillDobFields — DELETED
#     v0.50 Item 10; the email/password/recovery 'waiting' paths
#     below are the live ones.)
# Negative test: run with -Negative to verify the script FAILS on the
# old pattern - writeVerifiedField renamed back to writeTextField,
# the exact-value email gate removed, the domain drive re-added, the
# loop guard + findStepError + typeTextSync stripped, and a timer
# re-added (the typing chain coming back).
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
  # v0.34 negative: the loop guard + the sync write stripped, and a
  # timer re-added (the typing chain coming back).
  $engine = $engine.Replace("if ((el.value || '') !== '' && findStepError()) return 'rejected';", 'if (false) { } // v0.34-neg')
  $engine = $engine.Replace('function findStepError()', 'function findStepErrorX()')
  $engine = $engine.Replace('function typeTextSync(', 'function typeTextSyncX(')
  $engine = $engine + "`nvar _negTimer = setTimeout(function () {}, 100);`n"
  $engine = $engine + "`nvar _negDomain = fillCustomDropdown('domain', 'outlook.com');`n"
  $engine = $engine + "`nvar _negCountry = fillCustomDropdown('country', 'United States');`n"
  $engine = $engine + "`nfunction ensureDomainOutlook() { return 'done'; }`n"
}

# 1. Verify helpers exist and are exported.
foreach ($marker in 'function writeVerifiedField(', 'function writeFailureText(', 'writeVerifiedField: writeVerifiedField,', 'writeFailureText: writeFailureText,') {
  if (-not $engine.Contains($marker)) { $errors += "fill-engine: '$marker' missing (verify-before-Next helper lost)" }
}

# 2. All four text branches verify with writeVerifiedField (3-arg form).
foreach ($call in "writeVerifiedField(emailEl, val, 'email')", "writeVerifiedField(pwEl, data.password, 'password')", "writeVerifiedField(f, data.firstName, 'first name')", "writeVerifiedField(l, data.lastName, 'last name')", "writeVerifiedField(recEl, rec, 'recovery email')") {
  if (-not $engine.Contains($call)) { $errors += "fill-engine: branch does not verify with $call" }
}
if ($engine.Contains('writeTextField')) { $errors += 'fill-engine: writeTextField still present (the typing chain is deleted in v0.34 — no text branch may use it)' }
if ($engine.Contains("writeVerifiedField(emailEl, val, true, 'email')")) { $errors += 'fill-engine: email branch still uses the old 4-arg writeVerifiedField (useTyping form — the typing chain is deleted)' }
# Exact post-checks after each write (a wrong value never counts).
foreach ($post in "if (val && !writeMatches('email', emailEl.value, val)) return res;", 'if (data.password && pwEl.value !== data.password) return res;', "if (f && data.firstName && f.value !== data.firstName) return res;", "if (!recEl.value || recEl.value !== rec) return res;") {
  if (-not $engine.Contains($post)) { $errors += "fill-engine: exact post-check missing: $post" }
}

# 3. v0.34: the typing chain is DELETED — no timers, no chain
# identifiers, no fillStep typing guard; attempts per element.
foreach ($timer in 'setTimeout(', 'setInterval(', 'clearTimeout(') {
  if ($engine.Contains($timer)) { $errors += "fill-engine: timer call '$timer' still present (the typing chain is deleted — writes are synchronous)" }
}
foreach ($gone in 'typingChain', 'humanTypingEnabled', 'setHumanTyping', 'isTypingActive', 'typeField', 'writeTextField', 'typingDoneFor', 'yearNativeAttempts', 'blurTestedFor') {
  if ($engine.Contains($gone)) { $errors += "fill-engine: typing-chain identifier '$gone' still present (v0.34 rebuild deleted the chain)" }
}
if ($engine.Contains('res.typing')) { $errors += 'fill-engine: res.typing still set anywhere (no typing state exists anymore)' }
if (-not $engine.Contains('entry.el === el')) { $errors += 'fill-engine: verify attempts are not counted per element (a failure on one page refuses the same value on the next)' }

# 4. Passwords never appear in a write-failure reason.
if (-not $engine.Contains("if (fieldName === 'password') return 'password: 3 attempts, could not complete the password field';")) { $errors += 'fill-engine: writeFailureText does not withhold the password value' }

# 5. Next gate verifies the EXACT wanted value; the old any-value gate is gone.
# v0.40 nuance: the email gate now uses writeMatches — a FIRST fill
# accepts the bare username when the page stripped "@outlook.com"
# (normalised acceptance); a RETRY want is bare, so the full address
# is still rejected there (case 5d).
if ($engine.Contains('return e && !!e.value;')) { $errors += 'fill-engine: email Next gate still uses the old any-value check (half-typed email passes)' }
foreach ($gate in "writeMatches('email', e.value, want)", 'p.value !== data.password', 'f.value !== data.firstName', 'r.value !== String(data.recoveryEmail)') {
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
# v0.43 (Item 11 — double-log dedupe): FillWriteFailed is subscribed
# ONLY twice, in StartSignupAsync (single window + single CDP). Bulk
# calls StartSignupAsync(isBulk: true), so the same two handlers cover
# bulk too. check-dob-fill.ps1 Rule 15 pins the exact counts.
$subs = ([regex]::Matches($mw, 'FillWriteFailed \+=')).Count
if ($subs -ne 2) { $errors += "MainWindow: FillWriteFailed subscribed at $subs site(s), expected exactly 2 (window single + CDP single in StartSignupAsync; bulk reuses them — v0.43 Item 11 dedupe)" }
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
# v0.43 (Item 14 — Shoaib YES): the country listbox MAY be opened —
# but ONLY through pickCountryFromListbox (same DOB listbox machinery),
# exactly one call site, and the shown value verifies after. The old
# "country custom dropdown left alone" ban is overridden by his YES.
# The negative test appends a second direct call, which this count
# catches.
$countryCalls = ([regex]::Matches($engine, "fillCustomDropdown\('country',")).Count
if ($countryCalls -ne 1) { $errors += "fill-engine: fillCustomDropdown('country', ...) must be called exactly once, inside pickCountryFromListbox (v0.43 Item 14) — found $countryCalls" }
if (-not $engine.Contains("fillCustomDropdown('country', want)")) { $errors += "fill-engine: pickCountryFromListbox must call fillCustomDropdown('country', want) (v0.43 Item 14)" }
# v0.50 (Item 10 — MANUAL DOB): the month/day/year dropdown drives
# lived in fillDobFields and are DELETED with it — the engine never
# drives a DOB dropdown. Dropdown-select is country-only now (the
# exactly-once country pin above); check-dob-fill.ps1 pins the
# deletion (fillDobFields absence).
foreach ($dobKind in "fillCustomDropdown('month'", "fillCustomDropdown('day'", "fillCustomDropdown('year'") {
  if ($engine.Contains($dobKind)) { $errors += "fill-engine: DOB dropdown drive still present: $dobKind (v0.50 Item 10 — the engine never drives a DOB dropdown)" }
}
if (-not $engine.Contains("noteDobFailure('country', 'control-not-found'")) { $errors += 'fill-engine: fillCountryField does not note the custom-dropdown reason (country failure goes silent)' }
if (-not $engine.Contains('if (!countryOk)')) { $errors += 'fill-engine: dob branch has no countryOk guard (Next clicks on an empty country)' }

# 8. Node test exists, covers the fixed cases, and RUNS green.
# v0.43: the gate used to marker-check this file only — the stale
# Item-11 country case (11a) failed for a whole build while the gate
# stayed green. It executes now (skipped in -Negative mode, like the
# dob-fill gate's node runs — the negative mutations are in-memory
# only).
$emailTest = Join-Path $Root 'scripts/test-email-fill.js'
if (-not (Test-Path $emailTest)) { $errors += 'scripts/test-email-fill.js missing' }
elseif (-not $Negative) {
  & node $emailTest
  if ($LASTEXITCODE -ne 0) { $errors += 'node scripts/test-email-fill.js FAILED (see output above)' }
}
else {
  $t = Get-Content -Raw $emailTest
  foreach ($marker in 'half-typed email', 'truncat', 're-rendered element', 'bare username', 'domain dropdown NEVER touched', 'custom country', 'DOB custom dropdowns are NEVER filled by the engine', 'writeFailure') {
    if (-not $t.Contains($marker)) { $errors += "test-email-fill.js does not cover '$marker'" }
  }
}

# 9. Neighbours: v0.50 (Item 10 — MANUAL DOB): the DOB year
# verify/retry is DELETED with fillDobFields; the pause rule holds.
if ($engine.Contains('function writeYearField(')) { $errors += 'fill-engine: writeYearField still present (v0.50 Item 10 — the year write is deleted with the auto-fill; it has no callers)' }
if ($engine.Contains('var yearAttempts = {};')) { $errors += 'fill-engine: yearAttempts still present (v0.50 Item 10 — deleted with writeYearField)' }
if (-not $engine.Contains('STEP_RULES')) { $errors += 'fill-engine: STEP_RULES pause table missing' }
if (-not $content.Contains('pausedForWrite')) { $errors += 'content.js: write-failure pause/watch-mode state missing (pausedForWrite)' }

# 10. v0.32 React desync + v0.34 sync writes: native setter + inline
# blur test + sync per-char year write.
if (-not $engine.Contains('function setNativeValueOnly(')) { $errors += 'fill-engine: setNativeValueOnly missing (native prototype setter helper lost)' }
if (-not $engine.Contains("Object.getOwnPropertyDescriptor(proto, 'value').set")) { $errors += 'fill-engine: native setter lookup missing (setNativeValueOnly does not use the prototype setter)' }
if (-not $engine.Contains('function typeTextSync(')) { $errors += 'fill-engine: typeTextSync missing (the year has no sync per-char write — a bulk native set truncates to "200")' }
if (-not $engine.Contains('function blurHolds(')) { $errors += 'fill-engine: blurHolds missing (no inline blur test — a desynced value would pass the Next gate)' }
# (v0.50 Item 10: typeTextSync(el, year) + blurHolds(el, year)
# lived in writeYearField, deleted with fillDobFields. The sync
# typed write + inline blur test live on in writeVerifiedField —
# pinned above via 'function typeTextSync(' / 'function blurHolds('
# / 'blurHolds(el, value)'.)
if (-not $engine.Contains('blurHolds(el, value)')) { $errors += 'fill-engine: writeVerifiedField does not blur-test the value (a desynced value would pass the Next gate)' }
# NOTE: the direct-assign fallbacks (`el.value = ...`) still exist,
# each guarded by `if (!setNativeValueOnly(...))` — they are the
# stub-DOM path (Node has no prototype setter); the pins above are
# what prove the native setter is used first. Do NOT add a bare
# Contains check for a direct assignment here or the gate fails on
# its own fallback.
$emailTest10 = Join-Path $Root 'scripts/test-email-fill.js'
if (Test-Path $emailTest10) {
  $t10 = Get-Content -Raw $emailTest10
  foreach ($marker in 'mkReactInput', '_reactState', 'React STATE holds the full email', 'blur test catches the desync') {
    if (-not $t10.Contains($marker)) { $errors += "test-email-fill.js does not cover the React desync ('$marker')" }
  }
} else { $errors += 'scripts/test-email-fill.js missing (React desync cases live there)' }

# 11. v0.34 loop guard + focused-field guard (the 08:36 screenshot).
if (-not $engine.Contains('function findStepError()')) { $errors += 'fill-engine: findStepError missing (no visible-error detection — the loop guard cannot work)' }
if (-not $engine.Contains('findStepError: findStepError,')) { $errors += 'fill-engine: findStepError is not exported (the drivers/tests cannot use it)' }
if (-not $engine.Contains('function rejectedText(')) { $errors += 'fill-engine: rejectedText missing (no banner reason for a Microsoft-rejected value)' }
if (-not $engine.Contains('rejectedText: rejectedText,')) { $errors += 'fill-engine: rejectedText is not exported' }
if (-not $engine.Contains("if ((el.value || '') !== '' && findStepError()) return 'rejected';")) { $errors += 'fill-engine: writeVerifiedField has no loop guard (a Microsoft-rejected value would be retyped forever)' }
if (-not $engine.Contains('function isUserTypingIn(')) { $errors += 'fill-engine: isUserTypingIn missing (the engine could rewrite under the user''s keystrokes)' }
foreach ($rej in "if (ew === 'rejected') { res.writeFailure = rejectedText('email', emailEl, val); return res; }", "if (pw === 'rejected') { res.writeFailure = rejectedText('password', pwEl, data.password); return res; }", "if (rw === 'rejected') { res.writeFailure = rejectedText('recovery email', recEl, rec); return res; }") {
  if (-not $engine.Contains($rej)) { $errors += "fill-engine: branch does not handle 'rejected' ($rej)" }
}
foreach ($wait in "if (ew === 'waiting') { res.waiting = true; return res; }") {
  if (-not $engine.Contains($wait)) { $errors += "fill-engine: 'waiting' is not handled ($wait)" }
}
# (v0.50 Item 10: the year 'waiting' path lived in fillDobFields,
# deleted with it. The email/password/recovery 'waiting' paths
# above are the live ones.)
if (Test-Path $emailTest10) {
  $t11 = Get-Content -Raw $emailTest10
  foreach ($marker in 'LOOP GUARD', 'hand-fixed exact value resumes', 'taken error does NOT trigger', 'typing chain is DELETED', 'focused non-empty field') {
    if (-not $t11.Contains($marker)) { $errors += "test-email-fill.js does not cover the v0.34 loop guard ('$marker')" }
  }
} else { $errors += 'scripts/test-email-fill.js missing (loop-guard cases live there)' }

# 12. v0.37 (Item 2 — the 13:00 taken-retry report): a retry NEVER fills
# the FULL address again. In-flow RetryTaken fills the bare variant
# (usernameValueForRetry); a manual-username adopt keeps the count
# (no `_takenAttempts = 0` reset anywhere); a bulk row retry seeds the
# fresh session from entry.TakenAttempts (Models.cs BrowserFillData
# field + MainWindow seed/capture); the extension persists the retry
# state in stored pendingFill and resumes it on navigation/reload.
if (-not $engine.Contains('function usernameValueForRetry(data)')) { $errors += 'fill-engine: usernameValueForRetry missing (taken-retry would fill the FULL address)' }
if (-not $engine.Contains('usernameValueForRetry: usernameValueForRetry,')) { $errors += 'fill-engine: usernameValueForRetry is not exported' }
foreach ($drv in @(@{ Name = 'BrowserWindow'; Text = $bw }, @{ Name = 'CdpBrowserService'; Text = $cdp })) {
  if ($drv.Text.Contains('_takenAttempts = 0')) { $errors += "$($drv.Name): _takenAttempts is reset to 0 (a manual adopt would fill the known-taken name FULL again)" }
  if (-not $drv.Text.Contains('public int TakenAttempts => _takenAttempts')) { $errors += "$($drv.Name): TakenAttempts property missing (bulk cannot read the retry count back)" }
}
if (-not $mw.Contains('TakenAttempts = entry.TakenAttempts')) { $errors += 'MainWindow: bulk retry does not seed fill.TakenAttempts from the entry (fresh session would fill the ORIGINAL name FULL)' }
if (-not $mw.Contains('entry.TakenAttempts = Math.Max(entry.TakenAttempts, window.TakenAttempts)')) { $errors += 'MainWindow: built-in bulk close does not capture TakenAttempts back to the entry' }
if (-not $mw.Contains('entry.TakenAttempts = Math.Max(entry.TakenAttempts, cdp.TakenAttempts)')) { $errors += 'MainWindow: CDP bulk exit does not capture TakenAttempts back to the entry' }
if (-not $content.Contains('resumingRetry')) { $errors += 'content.js: stored retry state is not resumed on startSession (a reload mid-retry restarts FULL)' }
if (-not $content.Contains('chrome.storage.local.set({ pendingFill: stored })')) { $errors += 'content.js: tryUsernameVariant does not persist the retry state (a reload mid-retry restarts FULL)' }
$retryTest = Join-Path $Root 'scripts/test-taken-retry-dotted.js'
if (Test-Path $retryTest) {
  $t12 = Get-Content -Raw $retryTest
  foreach ($marker in 'retries 1-8 all fill BARE', 'retry fill strips a full dotted address', 'first fill stays FULL even for a variant username', 'max attempts is 8') {
    if (-not $t12.Contains($marker)) { $errors += "test-taken-retry-dotted.js does not cover '$marker' (v0.37 taken-retry pin)" }
  }
} else { $errors += 'scripts/test-taken-retry-dotted.js missing (taken-retry cases live there)' }

# 13. v0.37 (Item 3 — the 13:00 Protect-page report): the engine keeps
# ticking on account.live.com after creation — "Help protect your
# account" + [Add email] and "Add an email address" both detect as the
# recovery step, the STORED DefaultRecoveryEmail fills, and Next clicks.
# An empty recovery setting pauses (never invents an address); the OTP
# that follows is a pause, never an auto-submit.
if (-not $engine.Contains("'account.live.com'")) { $errors += 'fill-engine: account.live.com is not in HOSTS (the Protect page never ticks)' }
foreach ($drv in @(@{ Name = 'BrowserWindow'; Text = $bw }, @{ Name = 'CdpBrowserService'; Text = $cdp })) {
  if (-not $drv.Text.Contains('"account.live.com"')) { $errors += "$($drv.Name): account.live.com is not in FillHosts (the Protect page never ticks on this driver)" }
}
if (-not $engine.Contains('add an email address')) { $errors += 'fill-engine: isRecoveryPage does not match the "Add an email address" heading (page 2 would fill the USERNAME as the recovery email)' }
if (-not $engine.Contains('we.?ll send codes and security alerts')) { $errors += 'fill-engine: isRecoveryPage does not match the Protect body text' }
if (-not $engine.Contains('input[type="submit"]')) { $errors += 'fill-engine: findAddEmailButton does not match a submit input (some Protect pages use one)' }
$protectTest = Join-Path $Root 'scripts/test-protect-recovery.js'
if (Test-Path $protectTest) {
  $t13 = Get-Content -Raw $protectTest
  foreach ($marker in 'Protect page 1 detects as recovery', 'Protect page 2 detects as recovery', 'the USERNAME is never filled into the recovery field', 'no stored email + skip OFF pauses', 'plain-text recovery field is found + filled', 'aria-label-only recovery field is found + filled') {
    if (-not $t13.Contains($marker)) { $errors += "test-protect-recovery.js does not cover '$marker' (v0.37 Protect pin / v0.40 plain-field pin)" }
  }
} else { $errors += 'scripts/test-protect-recovery.js missing (Protect-page cases live there)' }

# 14. v0.40 (Item 1 — THE live stall: email fills, then STUCK, Next
# never clicks). Root: writeVerifiedField + the email Next gate
# required the EXACT full address, but the live username-mode field
# strips "@outlook.com" on blur/input — every rewrite was stripped
# again, 'failed' came back, the gate stayed false, and paceReady()
# never fired because noteWrite() runs on every rewrite. Pins:
# writeMatches (normalised acceptance — bare counts on a first
# fill, never on a retry) is used by writeVerifiedField, the email
# fillStep final check and the email Next gate; writeVerifiedField
# falls back to the sync typed write (typeTextSync) when a bulk
# native set is truncated; a field that holds an acceptable value
# is never reported 'failed'.
if (-not $engine.Contains('function writeMatches(')) { $errors += 'fill-engine: writeMatches missing (no normalised acceptance — a page that strips the domain stalls forever)' }
if (-not $engine.Contains('writeMatches: writeMatches,')) { $errors += 'fill-engine: writeMatches is not exported' }
if (-not $engine.Contains('writeMatches(fieldName, el.value, value)')) { $errors += 'fill-engine: writeVerifiedField does not use writeMatches (exact-only check returns on a normalised value)' }
if (-not $engine.Contains("if (val && !writeMatches('email', emailEl.value, val)) return res;")) { $errors += 'fill-engine: email fillStep final check does not use writeMatches (a normalised value reports unfilled)' }
if (-not $engine.Contains("if (want && !writeMatches('email', e.value, want)) return false;")) { $errors += 'fill-engine: email Next gate does not use writeMatches (a normalised value blocks Next)' }
if (-not $engine.Contains('typeTextSync(el, value)')) { $errors += 'fill-engine: writeVerifiedField has no typed fallback (a truncated bulk set fails after 3 attempts)' }
if (Test-Path $emailTest10) {
  $t14 = Get-Content -Raw $emailTest10
  foreach ($marker in 'bare username accepted as filled', 'truncated bulk set recovers via the typed fallback', 'retry gate REJECTS the full address') {
    if (-not $t14.Contains($marker)) { $errors += "test-email-fill.js does not cover '$marker' (v0.40 normalised-acceptance pin)" }
  }
} else { $errors += 'scripts/test-email-fill.js missing (v0.40 cases live there)' }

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
Write-Host 'check-email-fill OK (verify-before-Next on email/password/name/recovery + exact Next gate + v0.34: typing chain deleted, no timers, sync writes + per-element attempts + password secrecy + writeFailure surfaced on both drivers + 2 MainWindow subscriptions (Item 11 dedupe) + extension mirror + Item 11 domain drive deleted + dropdowns country-only (v0.50 Item 10 — DOB drives deleted) + country listbox pick (v0.43 Item 14) + no Next on empty country + test-email-fill.js RUNS green (v0.43 — was marker-only); v0.50 MANUAL DOB: writeYearField + yearAttempts + DOB dropdown drives DELETED, engine never fills the DOB, hand-picked DOB passes the gate + pause rule holds + v0.32 React desync: native-setter sync writes + inline blur tests on writeVerifiedField + React-tracker stub cases + v0.34 loop guard: rejected never retyped, taken is not a rejection, focused field waits + v0.37: taken-retry bare-only on all paths (in-flow + adopt + bulk seed/capture + extension persist/resume) + Protect-page recovery fill on account.live.com + test-protect-recovery.js).'
