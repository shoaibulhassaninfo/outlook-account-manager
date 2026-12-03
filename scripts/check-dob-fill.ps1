# DOB auto-fill audit (v0.15, Task 12, part of the local-first gate).
# Catches regressions in the date-of-birth fill at build time instead
# of on the user's PC. Verified trace (0.15 tree, stub-DOM reproduction):
#   - DOB auto-pick (RandomDob18Plus, 22-45, v0.36 — was 18-45;
#     the year must be 2004 or earlier) was FINE and reached the
#     engine as "yyyy-MM-dd" on all three paths — generation was never
#     the bug.
#   - The bug was the NEXT GATE: fillDobFields DID pick month/day/year
#     on custom dropdowns, but allStepFieldsFilled('dob') only knew
#     native controls (`!!(m || d || y)`) — with no native control it
#     returned false forever, so the built-in driver, the CDP driver
#     and the extension (all three gate clickNext() on it) never
#     clicked Next and the flow sat on the DOB page.
#   - Second bug: text inputs with only an aria-label / placeholder
#     (Fluent TextField style) matched NO month/day/year selector, so
#     the field was never seen and never filled.
#   - Third bug: a pick from an earlier tick was trusted blindly — a
#     re-rendered page could clear the dropdowns while pickedKinds
#     still said "done", reporting filled=true with EMPTY fields.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Selectors: month/day/year cover input[aria-label] (Fluent text
#     fields) and the single-date input covers input[autocomplete=bday].
#  2. v0.50 (Item 10 — MANUAL DOB): the engine NEVER writes the DOB.
#     fillDobFields, the DOB Next retry machinery (DOB_NEXT_MAX,
#     dobNextStuck, resetDobNext, dobNextAttempts) and the clickNext
#     DOB guard are DELETED. fillStep('dob') reports needDob on an
#     empty page and dobManualFilled + dobTyped on a hand-typed page;
#     the DOB gate (allStepFieldsFilled 'dob') returns
#     dobFilledOnPage() — ANY valid DOB the user typed, never an exact
#     match to data.dob. Both driver scripts early-return on
#     res.needDob BEFORE clickNext; the extension pauses on needDob.
#  3. Stale picks: fillCustomDropdown re-verifies a remembered pick
#     against the control and drops it (delete pickedKinds[kind])
#     when the control shows something else. (Shared with the country
#     pick — still live under manual DOB.)
#  4. (DELETED v0.50 Item 10 — the wrong-value correction lived in
#     fillDobFields, which is gone with the auto-fill. The user types
#     the DOB himself; the engine only READS it.)
#  5. Node test: scripts/test-dob-fill.js exists and covers the
#     manual-DOB cases — needDob on empty pages, dobManualFilled +
#     dobTyped on hand-typed pages, the engine never writes the DOB
#     or clicks Next on a DOB page, dobPageValue readers, the shared
#     country+DOB page, detectStep, and the deleted auto-fill
#     exports being gone.
#  6. Shared engine reaches all three drivers: built-in, CDP and the
#     extension still gate clickNext() on allStepFieldsFilled (nobody
#     bypassed the gate per-driver).
#  7. Neighbours untouched: the DOB auto-pick generation
#     (RandomDob18Plus, 22-45, v0.36 — year 2004 or earlier) is still
#     present (the Create form's dice buttons + Bulk regeneration
#     still offer it; the engine never fills it). The native-select
#     month path (setSelect with the month name) is DELETED with
#     fillDobFields — it lived there.
#  8. (DELETED v0.50 Item 10 — the partial-year gate + year write
#     verify/retry/sync-typed-fallback lived in fillDobFields, which
#     is gone with the auto-fill. The year is typed by the user.)
#  9. v0.35 (screenshot loop, image-d409974b.png): month November +
#     day 8 picked, BOTH listboxes open, Year empty — the control's
#     raw textContent included the open listbox's option texts, so
#     the pick was never seen as done and the engine re-opened the
#     dropdowns forever. Fix: controlShowsValue reads ONLY the
#     control's own display text (controlShownText — input .value,
#     else direct title text, never option subtrees); pickOption
#     searches EVERY open listbox (not just the first); the popup is
#     dismissed right after every pick, before opening another, and
#     before the Year write (Escape, else toggle-click).
#  13. v0.43 (Item 10; REBUILT v0.50 Item 10 — MANUAL DOB): the DOB
#     Next retry-until-success (cap 3) is DELETED with the auto-fill.
#     What stays: Microsoft Loading interstitial wait-through —
#     detectStep returns 'loading', every driver early-returns on it
#     (no fill, no click, no fail, NO reload — the engine contains
#     no location.reload at all), and the loading episode logs once.
#     The dobnext pause is wired on all three paths (built-in, CDP,
#     extension) with a _waitingDobNext latch — it now fires on
#     res.needDob (empty DOB page), not on a stuck Next retry.
#  14. v0.43 (Item 14): country listbox auto-pick (Shoaib's YES,
#     2026-12-01 — overrides the old 'custom country by hand'
#     rule): pickCountryFromListbox opens the ComboBox listbox and
#     clicks the wanted country (DOB-style option click); the
#     filter input is NEVER typed into; the shown value is verified
#     before Next; a missing option / dead listbox / non-sticking
#     pick fails LOUD with the old hand-pick guidance.
# v0.50 (Item 10): DOB auto-fill REMOVED — the engine never writes
# the DOB. The negative test injects the deleted machinery back
# (fillDobFields / DOB_NEXT_MAX / dobNextStuck / resetDobNext) so
# the v0.50 absence pins fail on it.
# Negative test: run with -Negative to verify the script FAILS on the
# old pattern - aria-label month selector removed, custom-dropdown
# verification removed from the Next gate, DOB auto-fill back in.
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
$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')

if ($Negative) {
  # Simulate the pre-0.15 pattern: aria-label month selector gone,
  # custom-dropdown verification gone from the Next gate.
  $engine = $engine.Replace('input[aria-label*="month" i]', '')
  $engine = $engine.Replace('controlShowsValue(ctl, kk.kind, kk.want)', 'false')
  # v0.50 (Item 10): simulate the pre-0.50 engine — the DOB auto-fill
  # is back in. The deleted machinery is INJECTED (not X-suffixed)
  # so the v0.50 absence pins trip on it.
  $engine = $engine.Replace('function dobPageValue()', 'function fillDobFields() {} function dobPageValue()')
  $engine = $engine.Replace('function dobFilledOnPage()', 'var DOB_NEXT_MAX = 3; function dobNextStuck() {} function resetDobNext() {} function dobFilledOnPage()')
  # v0.35: simulate the pre-0.35 screenshot loop — raw textContent
  # read (option texts pollute it), single-listbox pick, no popup
  # close after a pick.
  $engine = $engine.Replace('controlShownText', '')
  $engine = $engine.Replace('scopes = boxes.length ? boxes : [document]', 'var scope = box || document')
  $engine = $engine.Replace('closeOpenDropdown(findCustomControl(kind))', '')
  $engine = $engine.Replace('closeOpenDropdown(null);', '')
  # v0.36: simulate the pre-0.36 real-page loop — no aria-labelledby
  # resolution (step 1 blind after a pick) and no bounded retry.
  $engine = $engine.Replace("el.getAttribute('aria-labelledby')", '')
  $engine = $engine.Replace('dobRetries[kind]', '')
  # v0.39: simulate the pre-0.39 live stall — the driver gate reads
  # only the native .value, countryShownText early-returns the empty
  # native value, countryShowsWant never checks the custom control.
  $engine = $engine.Replace('return countryShowsAnyValue();', 'return false;')
  $engine = $engine.Replace('only return a non-empty native value', '')
  $engine = $engine.Replace('fall through and check it below', '')
  # v0.43 (Item 10): simulate the pre-0.43 engine — no Loading
  # detection. Deleting the name (not X-suffixing: 'isLoadingPage'
  # is a substring of nothing else here, and a suffix would not
  # trip the Contains() pins). The DOB Next retry cap (dobNextStuck
  # / resetDobNext) is NOT deleted here — it is deleted for good in
  # v0.50 (see the Item-10 injections above, which put it BACK).
  $engine = $engine.Replace('isLoadingPage', '')
  # v0.43 (Item 14): simulate the pre-0.43 engine — no country
  # listbox auto-pick.
  $engine = $engine.Replace('pickCountryFromListbox', '')
}

# 1. Selectors cover Fluent text fields + single bday input.
foreach ($sel in "input[aria-label*=`"month`" i]", "input[aria-label*=`"day`" i]", "input[aria-label*=`"year`" i]") {
  if (-not $engine.Contains($sel)) { $errors += "fill-engine: month/day/year selectors do not cover $sel" }
}
if (-not $engine.Contains('input[autocomplete="bday"]')) { $errors += 'fill-engine: DATE_SELECTORS does not cover input[autocomplete="bday"]' }

# 2. v0.50 (Item 10 — MANUAL DOB): the engine NEVER writes the DOB.
if ($engine.Contains('function fillDobFields')) { $errors += 'fill-engine: fillDobFields still present (v0.50 Item 10 — DOB auto-fill is REMOVED; the engine never writes the DOB)' }
if ($engine.Contains('function dobNextStuck')) { $errors += 'fill-engine: dobNextStuck still present (v0.50 Item 10 — the DOB Next retry machinery is deleted)' }
if ($engine.Contains('function resetDobNext')) { $errors += 'fill-engine: resetDobNext still present (v0.50 Item 10)' }
if ($engine.Contains('var DOB_NEXT_MAX = 3;')) { $errors += 'fill-engine: DOB_NEXT_MAX still present (v0.50 Item 10 — the retry cap is deleted with the machinery)' }
if (-not $engine.Contains('function dobPageValue()')) { $errors += 'fill-engine: dobPageValue missing (v0.50 Item 10 — the engine must READ the hand-typed DOB)' }
if (-not $engine.Contains('function dobFilledOnPage()')) { $errors += 'fill-engine: dobFilledOnPage missing (v0.50 Item 10 — the DOB gate is any valid typed DOB)' }
if (-not $engine.Contains('res.needDob = true;')) { $errors += 'fill-engine: fillStep never reports needDob (v0.50 Item 10 — an empty DOB page must pause for the user)' }
if (-not $engine.Contains('res.dobManualFilled = true;')) { $errors += 'fill-engine: fillStep never reports dobManualFilled (v0.50 Item 10 — a hand-typed DOB must be reported)' }
if (-not $engine.Contains('dobPageValue: dobPageValue,')) { $errors += 'fill-engine: dobPageValue not exported (v0.50 Item 10)' }
if (-not $engine.Contains('dobFilledOnPage: dobFilledOnPage,')) { $errors += 'fill-engine: dobFilledOnPage not exported (v0.50 Item 10)' }
if (-not $engine.Contains('return dobFilledOnPage();')) { $errors += 'fill-engine: the DOB gate is not dobFilledOnPage() (v0.50 Item 10 — the gate is any valid typed DOB, never data.dob)' }
foreach ($pair in @(@{ Name = 'CdpBrowserService'; Text = $cdp }, @{ Name = 'BrowserWindow'; Text = $bw })) {
  if (-not $pair.Text.Contains('if(res.needDob)return JSON.stringify(R);')) { $errors += "$($pair.Name): driver does not early-return on needDob before clickNext (v0.50 Item 10 — the engine would click Next on an empty DOB page)" }
}
if (-not $content.Contains('if (res.needDob')) { $errors += 'content.js: extension does not pause on needDob (v0.50 Item 10)' }

# 3. Stale picks are re-verified, not trusted blindly. (Shared with
# the country pick — still live under manual DOB.)
if (-not $engine.Contains('delete pickedKinds[kind];')) { $errors += 'fill-engine: fillCustomDropdown does not drop a stale pick (re-rendered page reports filled=true with empty fields)' }

# 4. (DELETED v0.50 Item 10 — the wrong-value correction lived in
# fillDobFields, which is gone with the auto-fill.)

# 5. Node test exists and covers the fixed cases.
$dobTest = Join-Path $Root 'scripts/test-dob-fill.js'
if (-not (Test-Path $dobTest)) { $errors += 'scripts/test-dob-fill.js missing' }
else {
  $t = Get-Content -Raw $dobTest
  foreach ($marker in 'empty DOB page reports needDob', 'hand-picked DOB reports dobManualFilled', 'dobPageValue reads the hand-picked custom dropdowns', 'shared page reports needDob while the DOB is empty', 'fillDobFields is gone') {
    if (-not $t.Contains($marker)) { $errors += "test-dob-fill.js does not cover '$marker' (v0.50 manual-DOB pin)" }
  }
}

# 6. All three drivers still gate Next on allStepFieldsFilled (shared fix reaches all paths).
foreach ($pair in @(@{ Name = 'BrowserWindow'; Text = $bw }, @{ Name = 'CdpBrowserService'; Text = $cdp }, @{ Name = 'content.js'; Text = $content })) {
  if (-not $pair.Text.Contains('allStepFieldsFilled(step')) { $errors += "$($pair.Name): driver no longer gates clickNext() on allStepFieldsFilled" }
}

# 7. Neighbours untouched: DOB auto-pick generation (the Create
# form's dice buttons + Bulk regeneration still offer a random DOB;
# the engine never fills it). The native-select month path lived in
# fillDobFields and is deleted with it (v0.50 Item 10).
if (-not $mw.Contains('private static DateTime RandomDob18Plus()')) { $errors += 'MainWindow: RandomDob18Plus missing (DOB auto-pick generation lost)' }
if (-not $mw.Contains('AddYears(-45)')) { $errors += 'MainWindow: RandomDob18Plus no longer picks 22-45 (regression)' }
if (-not $mw.Contains('AddYears(-22)')) { $errors += 'MainWindow: RandomDob18Plus max is not AddYears(-22) — the year must be 2004 or earlier (v0.36 year rule)' }

# 8. (DELETED v0.50 Item 10 — the partial-year gate + year write
# verify/retry/sync-typed-fallback lived in fillDobFields, which is
# gone with the auto-fill. The year is typed by the user.)

# 9. v0.35 (screenshot loop): the shown value is the control's OWN
# display text (never raw textContent with option texts in it);
# pickOption searches EVERY open listbox; the popup is dismissed
# after every pick, before opening another, and before Year.
if (-not $engine.Contains('function controlShownText(ctl)')) { $errors += 'fill-engine: controlShownText missing (the shown-value read still uses raw textContent — the v0.34 screenshot loop comes back)' }
if (-not $engine.Contains('var shown = controlShownText(ctl);')) { $errors += 'fill-engine: controlShowsValue does not read via controlShownText (raw textContent with option texts fails the pick verification)' }
if ($engine.Contains("if (!shown) shown = (ctl.textContent || '').trim();")) { $errors += 'fill-engine: controlShowsValue still falls back to raw textContent (an open listbox pollutes the read)' }
if (-not $engine.Contains('scopes = boxes.length ? boxes : [document]')) { $errors += 'fill-engine: pickOption searches only the first open listbox (a wanted option in the second open box reports option-not-found)' }
if (-not $engine.Contains('closeOpenDropdown(findCustomControl(kind))')) { $errors += 'fill-engine: the popup is not dismissed right after a pick (Microsoft dropdowns do not close themselves — lists pile up open)' }
if (([regex]::Matches($engine, 'closeOpenDropdown\(null\)')).Count -lt 1) { $errors += 'fill-engine: closeOpenDropdown(null) is not called before opening a dropdown (v0.50 Item 10 — the second call, before the Year write, is deleted with fillDobFields)' }

# 10. v0.36 (real-page loop — user CONFIRMED on 0.35, 11:49 EST:
# the v0.35 fix never changed live behaviour): Microsoft's Fluent
# DOB buttons carry NO aria-label — the label is a separate <label>
# referenced by aria-labelledby — and Month/Day/Year share ONE row
# container, so the old step-3 fallback (inner[0]) drove the DAY
# pick through the MONTH button, the month listbox toggled open on
# every tick, the day listbox never closed, and the Next gate stayed
# false forever. The fix: controlLabel resolves aria-labelledby;
# step 3 prefers a button whose own label matches the kind, else the
# first button AFTER the label; closeOpenDropdown closes EVERY open
# listbox via its owning control (recorded as _control at open —
# never a blind toggle on the handed control); a pick that does not
# stick gets ONE re-drive, then the step fails (verify-failed) and
# the driver pauses; the DOB step logs every action (dobLog) and all
# three drivers surface it (res.dobLog / R.dobLog / Logs).
if (-not $engine.Contains("el.getAttribute('aria-labelledby')")) { $errors += 'fill-engine: controlLabel does not resolve aria-labelledby (the real page buttons have no aria-label — step 1 can never re-find a picked control)' }
if (-not $engine.Contains('first button AFTER the label')) { $errors += 'fill-engine: findCustomControl step 3 still returns inner[0] blindly (a shared row container makes the day drive click the month button)' }
if (-not $engine.Contains('lb._control = ctl')) { $errors += 'fill-engine: the opening control is not recorded on the listbox (_control) — closeOpenDropdown cannot close the RIGHT box' }
if (-not $engine.Contains('dobRetries[kind]')) { $errors += 'fill-engine: no bounded retry (dobRetries) — a pick that does not stick loops forever instead of failing once and pausing' }
if (-not $engine.Contains('verify-failed')) { $errors += 'fill-engine: no verify-failed reason — a re-drive miss must fail the DOB step with a reason, not loop silently' }
if (-not $engine.Contains('function dobLogText()')) { $errors += 'fill-engine: dobLogText missing (the DOB step must log month/day/year picked + verify + Next)' }
if (-not $engine.Contains('res.dobLog = dobLogText()')) { $errors += 'fill-engine: fillStep does not surface res.dobLog (drivers cannot log where the DOB step stopped)' }
if (-not $engine.Contains('dobLogText: dobLogText')) { $errors += 'fill-engine: dobLogText not exported on E (tests/drivers cannot read the DOB log)' }
if ($engine -notmatch 'for \(var round = 0; round < 4; round\+\+\)') { $errors += 'fill-engine: closeOpenDropdown does not close ALL open listboxes in bounded rounds (one open listbox at a time leaves the others open)' }
if (-not $content.Contains('res.dobLog')) { $errors += 'content.js: extension does not surface res.dobLog (the DOB log never reaches the extension log)' }
if (-not $cdp.Contains("dobLog:''")) { $errors += 'CdpBrowserService: tick R object has no dobLog field (CDP path cannot surface the DOB log)' }
if (-not $bw.Contains("dobLog:''")) { $errors += 'BrowserWindow: tick R object has no dobLog field (built-in path cannot surface the DOB log)' }
# (v0.50 Item 10: the v0.36 test markers lived in the old
# test-dob-fill.js cases, which the manual-DOB rewrite replaced.
# The engine pins above still hold.)

# 11. v0.37 (Item 1 — the 13:00/13:04 DOB-Next report, user CONFIRMED
# on 0.36): the 0.36 gate was correct only when Microsoft pre-selects
# the WANTED country. When the page shows ANY real country (its IP
# country), the DOB fills and Next clicks — the custom dropdown itself
# is still never opened. A placeholder still blocks Next, and the
# reason now names the country to pick by hand (re-recorded every tick
# so it survives the DOB drive clearing lastDobFailure).
if (-not $engine.Contains('function countryShowsAnyValue()')) { $errors += 'fill-engine: countryShowsAnyValue missing (a shown non-US country would stall DOB-Next forever)' }
if (-not $engine.Contains('function countryShownText()')) { $errors += 'fill-engine: countryShownText missing' }
if (-not $engine.Contains('countryShowsAnyValue: countryShowsAnyValue,')) { $errors += 'fill-engine: countryShowsAnyValue is not exported' }
if (-not $engine.Contains('country shows "')) { $errors += 'fill-engine: the shown-country acceptance is not logged (no country shows "..." note)' }
if (-not $engine.Contains('pick "')) { $errors += 'fill-engine: the country-failure reason does not name the country to pick by hand' }
$dobTest37 = Join-Path $Root 'scripts/test-dob-fill.js'
if (Test-Path $dobTest37) {
  $t11 = Get-Content -Raw $dobTest37
  # v0.43 (Item 14) supersedes the v0.37 acceptance: the engine now
  # PICKS the wanted country from the listbox instead of merely
  # accepting Microsoft's pre-selected one — so the old case-39
  # markers ('shown country (United Kingdom) counts', 'the reason
  # names the country to pick by hand') are replaced by the pick
  # markers below. The any-shown-value rescue still applies only
  # when the pick cannot run (case 43).
  foreach ($marker in 'shared page reports needDob while the DOB is empty', 'shared page: the country DID fill', 'shared page with typed DOB reports dobManualFilled') {
    if (-not $t11.Contains($marker)) { $errors += "test-dob-fill.js does not cover '$marker' (v0.37 DOB-Next pin, as amended by v0.50 Item 10 — the country fills, the DOB waits for the user)" }
  }
} else { $errors += 'scripts/test-dob-fill.js missing' }

# 12. v0.39 (the live stall, user report 2026-11-30 16:27 EST — DOB
# fills, year fills, country visibly CORRECT, Next never goes): the
# page carries a BLANK native country element beside the visible
# custom dropdown, so the three country reads must all fall through
# to the custom control instead of trusting / vetoing on the empty
# native value. The driver gate must use the SAME acceptance as
# fillStep (any real shown country, native or custom); the old
# native-only gate (`findCountry()` + `!c.value`) is gone. A
# placeholder country still blocks Next, and a hand-picked country
# clears the failure guard.
if ($engine.Contains('if (c && !c.value) return false;')) { $errors += 'fill-engine: allStepFieldsFilled country branch still uses the old native-only gate (a blank native element vetoes Next even when the shown country is correct — the live v0.37 stall)' }
if (-not $engine.Contains('SAME acceptance as fillStep')) { $errors += 'fill-engine: country Next gate does not use the same acceptance as fillStep (v0.39)' }
if (-not $engine.Contains('return countryShowsAnyValue();')) { $errors += 'fill-engine: country Next gate does not return countryShowsAnyValue() (v0.39)' }
if (-not $engine.Contains('only return a non-empty native value')) { $errors += 'fill-engine: countryShownText does not fall through to the custom control when the native value is blank (v0.39)' }
if (-not $engine.Contains('fall through and check it below')) { $errors += 'fill-engine: countryShowsWant does not fall through to the custom control when the native element does not match (a hand-picked country never clears the failure guard, v0.39)' }
if (Test-Path $dobTest37) {
  $t12 = Get-Content -Raw $dobTest37
  foreach ($marker in 'blank native + placeholder custom country blocks Next (filled stays false)', 'hand-picked country clears the failure guard and resumes (filled + needDob)') {
    if (-not $t12.Contains($marker)) { $errors += "test-dob-fill.js does not cover '$marker' (v0.39 blank-native pin, as amended by v0.50 Item 10)" }
  }
}

# 13. v0.43 (Item 10; REBUILT v0.50 Item 10 — MANUAL DOB): the DOB
# Next retry-until-success (cap 3) is DELETED with the auto-fill.
# What stays: Microsoft Loading interstitial wait-through —
# detectStep returns 'loading', every driver early-returns on it
# (no fill, no click, no fail, NO reload — the engine contains no
# location.reload at all), and the loading episode logs once. The
# dobnext pause is wired on all three paths (built-in, CDP,
# extension) with a _waitingDobNext latch — it now fires on
# res.needDob (empty DOB page), not on a stuck Next retry.
$vs = Get-Content -Raw (Join-Path $src 'Services/VerificationService.cs')
$models = Get-Content -Raw (Join-Path $src 'Models/Models.cs')
$en = Get-Content -Raw (Join-Path $src 'Strings/Strings.en.xaml')
if (-not $engine.Contains('function isLoadingPage()')) { $errors += 'fill-engine: isLoadingPage missing (the Microsoft Loading interstitial is not detected — it falls back to step unknown and waits blind)' }
if (-not $engine.Contains("return 'loading'")) { $errors += 'fill-engine: detectStep never returns loading (the Loading page is not a distinct step)' }
if ($engine.Contains('var DOB_NEXT_MAX = 3;')) { $errors += 'fill-engine: DOB_NEXT_MAX still present (v0.50 Item 10 — the DOB Next retry cap is deleted with the auto-fill)' }
if ($engine.Contains('function dobNextStuck')) { $errors += 'fill-engine: dobNextStuck still present (v0.50 Item 10)' }
if ($engine.Contains('function resetDobNext')) { $errors += 'fill-engine: resetDobNext still present (v0.50 Item 10)' }
if (-not $engine.Contains('isLoadingPage: isLoadingPage,')) { $errors += 'fill-engine: isLoadingPage not exported' }
if ($engine.Contains('dobNextStuck: dobNextStuck,')) { $errors += 'fill-engine: dobNextStuck still exported (v0.50 Item 10)' }
if ($engine.Contains('resetDobNext: resetDobNext,')) { $errors += 'fill-engine: resetDobNext still exported (v0.50 Item 10)' }
if ($engine.Contains('location.reload')) { $errors += 'fill-engine: engine reloads a page (the Loading page must NEVER be reloaded by the app — the loop is Microsoft own retry)' }
if ($content.Contains('location.reload')) { $errors += 'content.js: extension reloads a page (the Loading page must NEVER be reloaded by the app)' }
foreach ($pair in @(@{ Name = 'CdpBrowserService'; Text = $cdp }, @{ Name = 'BrowserWindow'; Text = $bw })) {
  if (-not $pair.Text.Contains('needDob:false')) { $errors += "$($pair.Name): tick R object has no needDob field (the driver cannot see the empty-DOB pause state)" }
  if (-not $pair.Text.Contains('if (step == "loading")')) { $errors += "$($pair.Name): no loading early-return (the driver would treat the Loading page as an unknown step)" }
  if (-not $pair.Text.Contains('PauseForChallenge("dobnext")')) { $errors += "$($pair.Name): no dobnext pause (an empty DOB page never pauses with guidance)" }
  if (-not $pair.Text.Contains('_waitingDobNext')) { $errors += "$($pair.Name): no _waitingDobNext latch (the pause would not hold while the page stays on DOB)" }
  if (-not $pair.Text.Contains('FillLoading')) { $errors += "$($pair.Name): no FillLoading event (the Loading wait is never logged)" }
}
if (-not $bw.Contains('FillLoadingEventArgs')) { $errors += 'BrowserWindow: FillLoadingEventArgs missing (the FillLoading event has no args type)' }
if (-not $vs.Contains('"dobnext" => VerificationState.WaitingDobNext')) { $errors += 'VerificationService: StateForKind does not map dobnext (the pill would not show the DOB-Next guidance)' }
if (-not $vs.Contains('WaitingDobNext => L.T("Verify_DobNext")')) { $errors += 'VerificationService: no Verify_DobNext display text' }
if (-not $models.Contains('WaitingDobNext')) { $errors += 'Models: VerificationState.WaitingDobNext missing' }
if (-not $content.Contains("step === 'loading'")) { $errors += 'content.js: extension does not handle the loading step (it would fill/click on the Loading page)' }
if (-not $content.Contains('pausedForDob')) { $errors += 'content.js: extension has no pausedForDob flag (the manual-DOB pause never happens on the extension path)' }
if (-not $content.Contains("t('dobNextTitle')")) { $errors += 'content.js: extension never shows the dobNext banner title' }
if (([regex]::Matches($content, 'dobNextTitle:')).Count -ne 4) { $errors += 'content.js: dobNextTitle is not in all 4 STRINGS packs (en/ur/bn/es)' }
# v0.43 (Item 11): 2, not 4 — bulk entries get FillLoading from
# StartSignupAsync's own wiring (they run through it), so the
# StartBulkEntry duplicates were removed; see Rule 15.
if (([regex]::Matches($mw, 'FillLoading \+=')).Count -ne 2) { $errors += 'MainWindow: FillLoading is not subscribed exactly twice (single window + single CDP in StartSignupAsync) — the Loading wait is logged twice or never' }
if (-not $mw.Contains('Log_LoadingWaitFmt')) { $errors += 'MainWindow: no Log_LoadingWaitFmt log line (the Loading wait is never logged)' }
if (-not $mw.Contains('Log_DobNextFmt')) { $errors += 'MainWindow: no Log_DobNextFmt log line (the DOB-Next pause is never logged)' }
foreach ($key in 'Bw_DobNextBanner', 'Verify_DobNext', 'Log_LoadingWaitFmt', 'Log_DobNextFmt') {
  if (-not $en.Contains("x:Key=`"$key`"")) { $errors += "Strings.en: item-10 key $key missing (i18n count must be 814, not 811 — v0.52 added 3 keys)" }
}
$v043LoadTest = Join-Path $Root 'scripts/test-v043-dob-loading.js'
if (-not (Test-Path $v043LoadTest)) { $errors += 'scripts/test-v043-dob-loading.js missing' }
else {
  $t13 = Get-Content -Raw $v043LoadTest
  foreach ($marker in 'loading page with spinner detects as loading', 'loading page without spinner still detects as loading', 'DOB page with Loading text still detects as dob', 'loading tick clicks nothing', 'empty DOB page reports needDob', 'typed DOB still clicks nothing', 'fillDobFields is gone', 'non-Microsoft Loading text stays unknown') {
    if (-not $t13.Contains($marker)) { $errors += "test-v043-dob-loading.js does not cover '$marker' (v0.43 Loading pin / v0.50 manual-DOB pin)" }
  }
}

# 14. v0.43 (Item 14): country listbox auto-pick.
if (-not $engine.Contains('function pickCountryFromListbox(')) { $errors += 'fill-engine: pickCountryFromListbox missing (the country ComboBox is never opened — the empty-dropdown stall comes back)' }
if (-not $engine.Contains("fillCustomDropdown('country', want)")) { $errors += 'fill-engine: pickCountryFromListbox does not drive the country through the DOB listbox machinery (fillCustomDropdown)' }
if (-not $engine.Contains('countryFailedReason')) { $errors += 'fill-engine: countryFailedReason missing (a specific option-not-found / dropdown-timeout reason is lost to the generic hand-pick guidance)' }
if (-not $engine.Contains('countryShowsWant: countryShowsWant,')) { $errors += 'fill-engine: countryShowsWant not exported (the pick verification cannot be read)' }
# v0.44 (Item 8, CORRECTED per Shoaib 2026-12-02): Microsoft's DOB
# form shows the FULL country name — "United Kingdom", "United
# States" — NEVER "UK" or "US". The first alias reading ("UK" ==
# "United Kingdom") was WRONG and is REMOVED: no alias table may
# exist, the pick must click the full-name option, the control must
# show the full name, and the verify keeps failing on abbreviations.
# countryDisplay() is the ONE direction that stays: a stored
# code/abbreviation ("UK", "GB", "USA") expands to the full name
# for the WANT — never the other way round.
if ($engine.Contains('COUNTRY_ALIASES')) { $errors += 'fill-engine: COUNTRY_ALIASES still present (v0.44 Item 8 — the alias reading was WRONG; "UK" is not "United Kingdom")' }
if ($engine.Contains('function countrySame(')) { $errors += 'fill-engine: countrySame still present (v0.44 Item 8 — no alias table may exist)' }
if (-not $engine.Contains('function countryDisplay(')) { $errors += 'fill-engine: countryDisplay missing (v0.44 Item 8 — a stored code/abbreviation must expand to the full name for the WANT, one direction only)' }
if (-not $engine.Contains('countryDisplay(data.country)')) { $errors += 'fill-engine: the fill does not expand the form country through countryDisplay (a stored "UK" never becomes "United Kingdom")' }
if (-not $engine.Contains('"UK" is NOT "United Kingdom"')) { $errors += 'fill-engine: the strict country verify has no full-names-only pin (a shown "UK" must fail the verify)' }
if (-not $engine.Contains("if (t === want || tN === wantN) { o.click(); noteWrite(); return true; }")) { $errors += 'fill-engine: pickOption has no exact-match click (v0.44 Item 8 — the pick must click the full-name option exactly, never an abbreviation)' }
$v043CountryTest = Join-Path $Root 'scripts/test-v043-country-pick.js'
if (-not (Test-Path $v043CountryTest)) { $errors += 'scripts/test-v043-country-pick.js missing' }
else {
  $t14 = Get-Content -Raw $v043CountryTest
  foreach ($marker in 'filter-input ComboBox also fills via the listbox pick', 'HARD BOUNDARY: the filter input was never typed into', 'option-not-found keeps the step unfilled', 'dead listbox keeps the step unfilled', 'non-sticking pick keeps the step unfilled', 'never picks the wrong country', '6a form country "UK" + full-name listbox', '6b listbox offers "USA" first', '6c no full-name UK in the listbox', '6d control already shows "UK"', '6d2 the pick refuses the "UK" option', '6e hidden code input + visible full-name input', '6e2 the verify passes on the visible full name', '6f native select (value GB, text "United Kingdom")', '6f2 trap select (value "United Kingdom", text "UK")', '6f3 trap select — the verify FAILS on the abbreviated display') {
    if (-not $t14.Contains($marker)) { $errors += "test-v043-country-pick.js does not cover '$marker' (v0.43 country-pick pin / v0.44 full-name pin)" }
  }
}

# 15. v0.43 (Item 11): one failure logs ONCE. StartSignupAsync
# subscribes the pure-log events on the driver for single AND bulk
# (bulk entries run through it), so StartBulkEntry must NOT subscribe
# them again — a second identical handler logged every failure twice
# with the same timestamp (the 15:39/15:42/15:45 DOB pairs). Only the
# bulk-specific handlers (FillFinished, FillBlocked) stay there.
foreach ($pair in @(
  @{ Name = 'FillDobFailed'; Count = 2 },
  @{ Name = 'FillWriteFailed'; Count = 2 },
  @{ Name = 'FillSetupHandled'; Count = 2 },
  @{ Name = 'FillSetupStuck'; Count = 2 },
  @{ Name = 'FillProxyFailed'; Count = 1 },
  @{ Name = 'FillLoading'; Count = 2 },
  @{ Name = 'FillDobTyped'; Count = 2 },
  @{ Name = 'NoticeNoButton'; Count = 2 }
)) {
  $c = ([regex]::Matches($mw, [regex]::Escape($pair.Name) + ' \+=')).Count
  if ($c -ne $pair.Count) { $errors += "MainWindow: $($pair.Name) is subscribed $c time(s), expected $($pair.Count) (StartSignupAsync only — a StartBulkEntry duplicate logs every failure twice)" }
}
if (-not $mw.Contains('v0.43 (Item 11): NO pure-log subscriptions here')) { $errors += 'MainWindow: StartBulkEntry has no Item-11 dedupe note (the bulk duplicate subscriptions may have come back)' }

# 13b/14b. Node tests (skipped in negative mode — the static
# replacements above are in-memory only, the files on disk are
# unchanged).
# v0.43: test-v041-live-issues.js + test-v042-edge-cdp.js were
# ORPHANED — no gate ran them, so their stale Item-11 country
# expectations failed silently while the build stayed green. They
# run here now (DOB engine regressions + Edge CDP live-issue pins).
if (-not $Negative) {
  foreach ($t in 'test-v043-dob-loading.js', 'test-v043-country-pick.js', 'test-v041-live-issues.js', 'test-v042-edge-cdp.js', 'test-dob-fill.js', 'test-v050-manual-dob.js') {
    $tp = Join-Path $Root "scripts/$t"
    if (-not (Test-Path $tp)) { $errors += "scripts/$t missing" }
    else {
      & node $tp
      if ($LASTEXITCODE -ne 0) { $errors += "node scripts/$t FAILED (see output above)" }
    }
  }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-dob-fill NEGATIVE TEST FAILED: script passed on the old (pre-0.15) pattern'; exit 1 }
  Write-Host "check-dob-fill negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-dob-fill FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-dob-fill OK (aria-label/bday selectors + stale-pick re-verify (country pick) + test-dob-fill.js + shared gate on all 3 drivers; RandomDob18Plus untouched (form dice buttons only — the engine never fills it); v0.35 screenshot loop: controlShownText + multi-listbox pick + close-after-pick/before-open; v0.36 real-page loop: aria-labelledby + shared-row step 3 + close-ALL via owner + bounded retry + dobLog on all 3 drivers; year range 22-45; v0.37 DOB-Next (as amended by v0.43 Item 14: the wanted country is now picked from the listbox, not merely accepted) + placeholder still blocks with a named reason; v0.39 blank-native stall: country gate uses the shown country + countryShownText/countryShowsWant fall through to the custom control + placeholder still blocks + hand-pick clears the guard; v0.50 MANUAL DOB (Item 10): fillDobFields + DOB Next retry machinery DELETED, dobPageValue/dobFilledOnPage readers + needDob/dobManualFilled + driver needDob early-return + test-dob-fill.js + test-v050-manual-dob.js green; v0.43 Loading wait-through (no reload) + dobnext wiring on all 3 paths + test-v043-dob-loading.js green; v0.43 country pick: listbox click + verify, filter input never typed + loud fallback + test-v043-country-pick.js green; v0.43: orphaned test-v041-live-issues.js + test-v042-edge-cdp.js run here too (Item 14 country-pick expectations); v0.44 full-name country (CORRECTED per Shoaib: NO alias table — COUNTRY_ALIASES + countrySame REMOVED; pick clicks the full-name option exactly, verify fails on "UK"/"USA", hidden code inputs ignored, native SELECT judged by displayed text; countryDisplay expands stored codes one direction only) + test-v043-country-pick.js case 6 green.'
