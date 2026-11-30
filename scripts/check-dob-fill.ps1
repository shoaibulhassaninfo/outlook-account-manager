# DOB auto-fill audit (v0.15, Task 12, part of the local-first gate).
# Catches regressions in the date-of-birth fill at build time instead
# of on the user's PC. Verified trace (0.15 tree, stub-DOM reproduction):
#   - DOB auto-pick (RandomDob18Plus, 18-45) was FINE and reached the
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
#  2. Next gate: the old `return !!(m || d || y);` is GONE; the dob
#     branch verifies each kind — a native control must hold a value,
#     a custom dropdown counts when its control shows the wanted value
#     (or the engine's pick for this DOB when the control is unfound).
#  3. Stale picks: fillCustomDropdown re-verifies a remembered pick
#     against the control and drops it (delete pickedKinds[kind])
#     when the control shows something else.
#  4. Wrong values: a text month/day/year field holding a WRONG number
#     is corrected, not skipped (numeric-mismatch refill).
#  5. Node test: scripts/test-dob-fill.js exists and covers the custom
#     dropdown + Next gate, aria-label inputs, date/bday inputs, the
#     stale-pick re-drive and the mixed/native pages.
#  6. Shared engine reaches all three drivers: built-in, CDP and the
#     extension still gate clickNext() on allStepFieldsFilled (nobody
#     bypassed the gate per-driver).
#  7. Neighbours untouched: the native-select month path (setSelect
#     with the month name) and the DOB auto-pick generation
#     (RandomDob18Plus, 18-45) are still present.
#  8. v0.27 (Item 2; REBUILT v0.34): the Next gate fails on a PARTIAL
#     year ("200" vs "1998") and the year write verifies + retries +
#     falls back to the SYNC typed write (typeTextSync, one call —
#     the typing chain is deleted), each attempt blur-tested. After
#     3 calls the DOB failure pauses the flow (manual fallback).
# Negative test: run with -Negative to verify the script FAILS on the
# old pattern - aria-label month selector removed, custom-dropdown
# verification removed from the Next gate.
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
  # v0.27 (Item 2): simulate the pre-0.27 year write — no verify,
  # no retry, no typed fallback. The marker is DELETED (not
  # X-suffixed: 'writeYearField' is a substring of
  # 'writeYearFieldX', so a suffix would not trip the Contains()
  # pin).
  $engine = $engine.Replace('writeYearField', '')
}

# 1. Selectors cover Fluent text fields + single bday input.
foreach ($sel in "input[aria-label*=`"month`" i]", "input[aria-label*=`"day`" i]", "input[aria-label*=`"year`" i]") {
  if (-not $engine.Contains($sel)) { $errors += "fill-engine: month/day/year selectors do not cover $sel" }
}
if (-not $engine.Contains('input[autocomplete="bday"]')) { $errors += 'fill-engine: DATE_SELECTORS does not cover input[autocomplete="bday"]' }

# 2. Next gate verifies custom dropdowns; the old native-only return is gone.
if ($engine.Contains('return !!(m || d || y);')) { $errors += 'fill-engine: allStepFieldsFilled dob branch still uses the old native-only `!!(m || d || y)` (custom DOB never passes the Next gate)' }
if (-not $engine.Contains('controlShowsValue(ctl, kk.kind, kk.want)')) { $errors += 'fill-engine: dob Next gate does not verify the custom control shows the wanted value' }
if (-not $engine.Contains('pickedKinds[kk.kind] !== kk.want')) { $errors += 'fill-engine: dob Next gate does not fall back to the engine pick state' }

# 3. Stale picks are re-verified, not trusted blindly.
if (-not $engine.Contains('delete pickedKinds[kind];')) { $errors += 'fill-engine: fillCustomDropdown does not drop a stale pick (re-rendered page reports filled=true with empty fields)' }

# 4. Wrong numeric values in text fields are corrected.
if (-not $engine.Contains('mNum !== monthNum')) { $errors += 'fill-engine: fillDobFields does not correct a wrong month number in a text field' }

# 5. Node test exists and covers the fixed cases.
$dobTest = Join-Path $Root 'scripts/test-dob-fill.js'
if (-not (Test-Path $dobTest)) { $errors += 'scripts/test-dob-fill.js missing' }
else {
  $t = Get-Content -Raw $dobTest
  foreach ($marker in 'custom DOB', 'aria-label inputs', 'stale', 'Next gate') {
    if (-not $t.Contains($marker)) { $errors += "test-dob-fill.js does not cover '$marker'" }
  }
}

# 6. All three drivers still gate Next on allStepFieldsFilled (shared fix reaches all paths).
foreach ($pair in @(@{ Name = 'BrowserWindow'; Text = $bw }, @{ Name = 'CdpBrowserService'; Text = $cdp }, @{ Name = 'content.js'; Text = $content })) {
  if (-not $pair.Text.Contains('allStepFieldsFilled(step')) { $errors += "$($pair.Name): driver no longer gates clickNext() on allStepFieldsFilled" }
}

# 7. Neighbours untouched: native-select month path + DOB auto-pick generation.
if (-not $engine.Contains('setSelect(mEl, monthNum, monthNames[monthNum - 1])')) { $errors += 'fill-engine: native-select month path changed (regression)' }
if (-not $mw.Contains('private static DateTime RandomDob18Plus()')) { $errors += 'MainWindow: RandomDob18Plus missing (DOB auto-pick generation lost)' }
if (-not $mw.Contains('AddYears(-45)')) { $errors += 'MainWindow: RandomDob18Plus no longer picks 18-45 (regression)' }

# 8. v0.27 (Item 2; REBUILT v0.34): the Next gate fails on a partial
# year and the year write verifies + retries + falls back to the SYNC
# typed write (typeTextSync, one call — no chain), blur-tested.
if (-not $engine.Contains('writeYearField')) { $errors += 'fill-engine: year write does not verify+retry (writeYearField missing — a partial year like "200" would count as filled)' }
if (-not $engine.Contains('typeTextSync(el, year)')) { $errors += 'fill-engine: year write has no sync typed fallback after native retries (a bulk native set truncates to "200")' }
if (-not $engine.Contains('blurHolds(el, year)')) { $errors += 'fill-engine: year write does not blur-test the year (a desynced year would pass)' }
if ($engine.Contains('parseInt((yEl.value ||')) { $errors += 'fill-engine: fillDobFields still uses the old single-attempt year write (no writeYearField call in the year branch)' }
if (Test-Path $dobTest) {
  $t8 = Get-Content -Raw $dobTest
  foreach ($marker in 'partial ("200")', 'truncated year retries', 'sync typed write', 'DOB pause-on-failure') {
    if (-not $t8.Contains($marker)) { $errors += "test-dob-fill.js does not cover '$marker' (v0.27 partial-year pin / v0.34 DOB fallback)" }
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
Write-Host 'check-dob-fill OK (aria-label/bday selectors + custom-DOB Next gate + stale-pick re-verify + wrong-value correction + test-dob-fill.js + shared gate on all 3 drivers; native select + RandomDob18Plus untouched; v0.27 partial-year gate + year verify/retry/sync-typed-fallback + v0.34 DOB pause-on-failure).'
