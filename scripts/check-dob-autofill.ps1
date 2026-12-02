# DOB auto-fill audit (v0.17, Task 1, part of the local-first gate).
# Catches regressions in the 0.17 DOB fix at build time instead of on
# the user's PC. Verified trace (0.16 test, Shoaib's screenshot):
#   - "Add some details" page (islamartin06@outlook.com): the DOB
#     never filled. Four causes, all fixed here:
#   (a) bulk extension path: ONE shared pending-fill.json + a 4s
#       launch stagger — a browser slower than ~4s to start fetched
#       the NEXT entry's fill (or none), so data.dob was empty and
#       fillDobFields returned at once.
#   (b) the "Add some details" heading matched no dob pattern, so the
#       step was only found via the custom dropdowns.
#   (c) a custom-dropdown drive could fail silently (out.filled=false,
#       engine waited, user never told why).
#   (d) a month NAME showing ("July") was left alone even when it was
#       the WRONG month for the DOB.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Per-entry fill channel: the app ENQUEUES one fill file per entry
#     (pending-fills\queue\, claimId + createdAtUtc) — the old single
#     pending-fill.json overwrite is gone; the host CLAIMS the oldest
#     unclaimed fill (File.Move) and RECLAIMS by claimId; fillDone
#     deletes only that entry's claimed fill; expired unclaimed fills
#     (>30 min) are pruned, never handed out.
#  2. The 4s bulk launch stagger is GONE (the queue removes its only
#     reason) and PollDobFailed is wired on the 2-second timer.
#  3. Heading: "Add some details" detects the dob step.
#  4. Month-name parsing: monthNameToNum parses names (dobPageValue
#     reads a hand-picked month NAME); a Fluent ComboBox input is
#     read via .value, not .textContent. (The WRONG-name correction
#     + the Next-gate wrong-value check lived in fillDobFields and
#     are DELETED with the auto-fill in v0.50 Item 10 — the user
#     types the DOB himself; the engine only READS it.)
#  5. Failure reasons: the engine names the field + why
#     (control-not-found / option-not-found with what the listbox
#     showed / dropdown-timeout — country failures ride the
#     dobFailure channel under manual DOB), fillStep surfaces it as
#     dobFailure, the content script pauses with it on the banner
#     + popup status + dobFailed marker to the app after 3 recurring
#     failure ticks. ('no-dob-data' is DELETED with fillDobFields.)
#  6. i18n: content.js STRINGS packs (en/ur/bn/es) hold IDENTICAL key
#     sets, including the new dobFailureTitle.
#  7. v0.18 (Item 2): built-in + CDP drivers forward dobFailure
#     EXACTLY like the extension — the 0.17 root cause was that only
#     content.js reported it, so a CDP/built-in DOB failure never
#     reached the Logs. Driver R carries dobFailure; C# streaks 3
#     ticks, then reports once (banner in built-in + FillDobFailed
#     event); MainWindow logs it like PollDobFailed on all four
#     paths (single window + single CDP + bulk window + bulk CDP).
#  8. Node tests: test-dob-fill.js (18 cases incl. the screenshot
#     markup + wrong-name correction + failure reasons) and
#     test-fill-queue-race.js (real host, FIFO claims + slow starter
#     + reclaim + expiry + legacy fallback) both pass.
#  9. v0.18 CI fix (run 46234038280): the claim must NOT trust
#     File.Move alone — two hosts racing on Windows CI both
#     returned the same entry (test 1d), cases 2/5b/6 failing as
#     a cascade. The host claims under an EXCLUSIVE LOCK FILE
#     (FileMode.CreateNew + FileShare.None — the OS grants it to
#     exactly one process) and re-reads + verifies the landed
#     claimed file's claimId before returning it.
# 10. v0.27 (Item 2) + v0.34 (REBUILD; year machinery DELETED v0.50
#     Item 10): the DOB page is NOT an OTP page — a bare
#     input[inputmode="numeric"] never reports 'otp' on its own
#     (the DOB Day/Year inputs carry it); OTP needs a corroborating
#     name (otp/code/verification) or code-sent page text, and any
#     fill step skips the bare-numeric check entirely. The year
#     verify/retry/sync-typed-write lived in fillDobFields and is
#     gone with the auto-fill. The typing chain is DELETED — no
#     timers, no typer identifiers anywhere.
# 11. v0.35 (screenshot loop, image-d409974b.png): the shown value
#     is the control's OWN display text (controlShownText — never
#     raw textContent with the open listbox's option texts in it);
#     pickOption searches EVERY open listbox; the popup is
#     dismissed right after every pick and before opening another
#     (the "before the Year write" close is DELETED with
#     fillDobFields in v0.50 Item 10) — so a picked country is seen
#     as done once (select-once).
# Negative test: run with -Negative to verify the script FAILS on the
# old pattern - shared single file, no heading, no month-name
# correction, no failure reason.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$engine = Get-Content -Raw (Join-Path $Root 'extension/fill-engine.js')
$content = Get-Content -Raw (Join-Path $Root 'extension/content.js')
$background = Get-Content -Raw (Join-Path $Root 'extension/background.js')
$nativeHost = Get-Content -Raw (Join-Path $Root 'src/NativeHost/OutlookAccountManager.NativeHost/Program.cs')
$bridge = Get-Content -Raw (Join-Path $src 'Services/NativeHostBridge.cs')
$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')
$bw = Get-Content -Raw (Join-Path $src 'Views/BrowserWindow.xaml.cs')
$cdp = Get-Content -Raw (Join-Path $src 'Services/CdpBrowserService.cs')

if ($Negative) {
  # Simulate the pre-0.17 pattern: shared single file, no heading,
  # no month-name correction, no failure reason, no claim queue.
  $engine = $engine.Replace('add some details', '')
  $engine = $engine.Replace('monthNameToNum(mv)', '0')
  # v0.50 (Item 10): 'res.dobFailure = d.reason' + monthNameToNum(ev)
  # + writeYearField are DELETED with fillDobFields — no negative
  # simulation for them anymore (check-dob-fill.ps1 pins their
  # absence instead).
  $background = $background.Replace('currentClaimId', 'claimIdX')
  $nativeHost = $nativeHost.Replace('ClaimOldestFill()', 'ReadPendingFillRaw()')
  $nativeHost = $nativeHost.Replace('TryAcquireClaimLock', 'TryAcquireClaimLockX')
  $bridge = $bridge.Replace('PendingFillQueueDir', 'PendingDir')
  $mw = $mw.Replace('PollDobFailed();', '')
  # v0.18 (Item 2): simulate the pre-0.18 drivers that dropped
  # res.dobFailure — the new rule 7 must catch them.
  $bw = $bw.Replace('R.dobFailure=res.dobFailure', 'R.dobFailureX=res.dobFailure')
  $cdp = $cdp.Replace('R.dobFailure=res.dobFailure', 'R.dobFailureX=res.dobFailure')
  # v0.27 (Item 2): simulate the pre-0.27 engine — bare numeric OTP
  # again, no fill-step skip. Markers are DELETED (not X-suffixed).
  # (The year verify/retry simulation is gone — writeYearField is
  # DELETED with fillDobFields in v0.50 Item 10.)
  $engine = $engine.Replace('FILL_STEPS', '')
  $engine = $engine.Replace('OTP_CODE_TEXT_RE', '')
  # v0.34: simulate the typing chain coming back — a timer + typer
  # identifiers re-added to the engine (the new "must NOT contain"
  # pins in rule 10 must catch them).
  $engine = $engine + "`nvar typingChain = null; function setHumanTyping(on) {} function isTypingActive() { return !!typingChain; } function typeField(el, value) { return 'typing'; }`n"
  $engine = $engine + "`nvar _negTimer = setTimeout(function () {}, 40 + Math.floor(Math.random() * 80));`n"
  # v0.35: simulate the pre-0.35 screenshot loop — raw textContent
  # read, single-listbox pick, no popup close after a pick.
  $engine = $engine.Replace('controlShownText', '')
  $engine = $engine.Replace('scopes = boxes.length ? boxes : [document]', 'var scope = box || document')
  $engine = $engine.Replace('closeOpenDropdown(findCustomControl(kind))', '')
  $engine = $engine.Replace('closeOpenDropdown(null);', '')
}

# 1. Per-entry fill channel (queue + atomic claim + reclaim + prune).
foreach ($marker in 'PendingFillQueueDir', 'PendingFillClaimedDir', 'claimId', 'createdAtUtc') {
  if (-not $bridge.Contains($marker)) { $errors += "NativeHostBridge: WritePendingFill does not enqueue per-entry fills ($marker missing)" }
}
if ($bridge.Contains('File.WriteAllText(PendingFillPath, json)')) { $errors += 'NativeHostBridge: WritePendingFill still overwrites the ONE shared pending-fill.json (slow browsers lose their fill)' }
if (-not $bridge.Contains('DobFailedPath')) { $errors += 'NativeHostBridge: DobFailedPath missing (DOB failure marker has nowhere to go)' }
if (-not $bridge.Contains('TryTakeDobFailed')) { $errors += 'NativeHostBridge: TryTakeDobFailed missing (app cannot poll the DOB failure marker)' }
foreach ($marker in 'ClaimOldestFill', 'ReclaimFill', 'DeleteFillForEmail', 'UnclaimedFillTtl', 'PendingFillQueueDir', 'PendingFillClaimedDir', '"dobFailed"') {
  if (-not $nativeHost.Contains($marker)) { $errors += "NativeHost: FIFO claim queue missing ($marker)" }
}
if (-not $nativeHost.Contains('File.Move(path, dest)')) { $errors += 'NativeHost: claim is not an atomic File.Move (two hosts can claim the same fill)' }

# 9. v0.18 CI fix (run 46234038280): lock-based claim — the move
# alone duplicated on Windows CI, so the lock decides the winner
# and the landed file is verified before its JSON is returned.
foreach ($marker in 'TryAcquireClaimLock', 'FileMode.CreateNew', 'FileShare.None', 'PendingFillLocksDir', 'ClaimLockStaleAfter', 'ReleaseClaimLock') {
  if (-not $nativeHost.Contains($marker)) { $errors += "NativeHost: lock-based claim missing ($marker) — the move-only claim duplicated on Windows CI" }
}
if (-not $nativeHost.Contains('FillClaimId(landed) != claimId')) { $errors += 'NativeHost: claim does not re-read + verify the landed claimed file (a wrong-file return is possible)' }
if (-not $nativeHost.Contains('case "getFill":')) { $errors += 'NativeHost: getFill case missing' }
foreach ($marker in 'currentClaimId', "claimId: pending.claimId", 'requestFill', "type: 'dobFailed'") {
  if (-not $background.Contains($marker)) { $errors += "background.js: claim tracking missing ($marker)" }
}

# 2. The 4s stagger is gone; PollDobFailed is wired on the timer.
if ($mw.Contains('await Task.Delay(4000)')) { $errors += 'MainWindow: bulk still staggers external launches by 4s (the queue removes its only reason)' }
if (-not $mw.Contains('private void PollDobFailed()')) { $errors += 'MainWindow: PollDobFailed missing' }
if (-not $mw.Contains('PollDobFailed();')) { $errors += 'MainWindow: PollDobFailed is not called on the resource timer' }
if (-not $mw.Contains('TryTakeDobFailed()')) { $errors += 'MainWindow: PollDobFailed does not take the dob-failed marker' }

# 3. Heading: "Add some details" detects the dob step.
if (-not $engine.Contains('add some details')) { $errors += 'fill-engine: detectStep does not recognize the "Add some details" heading as the dob step' }

# 4. Month-name mismatch correction + ComboBox .value read + gate validation.
foreach ($marker in 'monthNameToNum', 'monthNameToNum(mv)', 'ctl.value !== undefined') {
  if (-not $engine.Contains($marker)) { $errors += "fill-engine: month-name handling missing ($marker)" }
}
# (v0.50 Item 10: monthNameToNum(ev) + the wrong-name correction +
# the Next-gate wrong-value check lived in fillDobFields, deleted
# with the auto-fill. dobPageValue reads the hand-picked month name.)

# 5. Failure reasons: named, surfaced, shown (banner + status + marker).
foreach ($marker in 'lastDobFailure', "'control-not-found'", "'option-not-found'", 'dobFailureText') {
  if (-not $engine.Contains($marker)) { $errors += "fill-engine: DOB failure reason missing ($marker)" }
}
# v0.50 (Item 10): country failures ride the dobFailure channel —
# the DOB branch surfaces dobFailureText(), the country branch
# surfaces countryReason. ('no-dob-data' + 'res.dobFailure =
# d.reason' / 'dob.reason' are DELETED with fillDobFields.)
if (-not $engine.Contains('res.dobFailure = dobFailureText()')) { $errors += 'fill-engine: fillStep does not surface the DOB failure on the dob step' }
if (-not $engine.Contains('res.dobFailure = countryReason')) { $errors += 'fill-engine: fillStep does not surface the country failure on the shared country+DOB page' }
foreach ($marker in 'pausedForDob', 'dobFailStreak', 'dobFailureTitle', "type: 'dobFailed'") {
  if (-not $content.Contains($marker)) { $errors += "content.js: DOB failure pause/report missing ($marker)" }
}
if (-not $content.Contains("showBanner(t('dobFailureTitle')")) { $errors += 'content.js: DOB failure is not shown on the banner' }

# 6. i18n: content.js STRINGS packs hold IDENTICAL key sets.
$packMatches = [regex]::Matches($content, '(?s)\b(en|ur|bn|es):\s*\{(.*?)\n    \}')
$packs = @{}
foreach ($m in $packMatches) {
  $keys = @([regex]::Matches($m.Groups[2].Value, "(?m)^\s*([A-Za-z]+):") | ForEach-Object { $_.Groups[1].Value })
  $packs[$m.Groups[1].Value] = ($keys | Sort-Object)
}
foreach ($lang in 'en', 'ur', 'bn', 'es') {
  if (-not $packs.ContainsKey($lang)) { $errors += "content.js: STRINGS pack '$lang' missing" }
}
if ($packs.Count -eq 4) {
  $ref = $packs['en'] -join ','
  foreach ($lang in 'ur', 'bn', 'es') {
    if (($packs[$lang] -join ',') -ne $ref) { $errors += "content.js: STRINGS pack '$lang' keys differ from 'en' (i18n keys must be identical across en/ur/bn/es)" }
  }
  if ($packs['en'] -notcontains 'dobFailureTitle') { $errors += "content.js: dobFailureTitle missing from the STRINGS packs" }
}

# 7. v0.18 (Item 2): built-in + CDP drivers forward dobFailure
# exactly like the extension (streak 3, report once, keep ticking).
foreach ($pair in @(@{ Name = 'BrowserWindow'; Text = $bw }, @{ Name = 'CdpBrowserService'; Text = $cdp })) {
  if (-not $pair.Text.Contains('allStepFieldsFilled(step')) { $errors += "$($pair.Name): driver no longer gates clickNext() on allStepFieldsFilled" }
  if (-not $pair.Text.Contains("dobFailure:''")) { $errors += "$($pair.Name): driver R does not carry dobFailure" }
  if (-not $pair.Text.Contains('R.dobFailure=res.dobFailure')) { $errors += "$($pair.Name): driver does not copy res.dobFailure into R (the 0.17 root cause)" }
  if (-not $pair.Text.Contains('Text("dobFailure")')) { $errors += "$($pair.Name): tick never reads dobFailure from the driver result" }
  if (-not $pair.Text.Contains('_dobFailStreak')) { $errors += "$($pair.Name): dobFailure streak missing (transient failures must not report)" }
  if (-not $pair.Text.Contains('_dobFailStreak >= 3')) { $errors += "$($pair.Name): dobFailure reports before 3 straight failure ticks" }
  if (-not $pair.Text.Contains('FillDobFailed')) { $errors += "$($pair.Name): FillDobFailed event missing" }
}
if (-not $bw.Contains('Bw_DobBannerFmt')) { $errors += 'BrowserWindow: DOB failure banner key Bw_DobBannerFmt missing' }
# v0.43 (Item 11 — double-log dedupe): FillDobFailed is wired ONLY on the
# two single paths in StartSignupAsync (window + CDP). Bulk calls
# StartSignupAsync(isBulk: true), so the same two handlers cover bulk too —
# the old bulk re-subscriptions logged every failure twice (identical
# timestamps, pairs). check-dob-fill.ps1 Rule 15 pins the exact counts.
if (($mw.Split('FillDobFailed +=') | Measure-Object).Count -ne 3) { $errors += 'MainWindow: FillDobFailed must be wired exactly twice (single window + single CDP in StartSignupAsync; bulk reuses them — v0.43 Item 11 dedupe)' }

# 10. v0.27 (Item 2) + v0.34 (REBUILD; year machinery DELETED v0.50
# Item 10): the DOB page is NOT an OTP page, and the typing chain
# is DELETED (no timers, no typer identifiers, no fillStep wait).
# The old bare pattern — one firstVisible() call lumping a bare
# input[inputmode="numeric"] in with the named otp/code inputs —
# must be GONE: a bare numeric input is only an OTP signal with
# corroboration (a name saying otp/code/verification, or code-sent
# page text), and never on a fill step.
if ($engine.Contains("var otp = firstVisible(['input[name*=`"otp`" i]', 'input[name*=`"code`" i]', 'input[inputmode=`"numeric`"]']);")) { $errors += 'fill-engine: challengePresent still treats a bare input[inputmode="numeric"] as OTP (the 0.26 DOB stall — Day/Year inputs carry inputmode="numeric")' }
foreach ($marker in 'FILL_STEPS', 'FILL_STEPS.indexOf(stepNow)', 'OTP_CODE_TEXT_RE', 'we sent a code', 'enter the code') {
  if (-not $engine.Contains($marker)) { $errors += "fill-engine: corroborated-OTP detection missing ($marker)" }
}
if (-not $engine.Contains('input[name*="verification" i]')) { $errors += 'fill-engine: OTP name corroboration does not cover "verification"' }
# (v0.50 Item 10: writeYearField / yearAttempts / typeTextSync /
# blurHolds lived in fillDobFields, deleted with the auto-fill.
# check-dob-fill.ps1 pins their absence.)
foreach ($gone in 'setHumanTyping', 'isTypingActive', 'typeField', 'writeTextField', 'typingChain', 'humanTypingEnabled', 'setTimeout(', 'setInterval(', 'clearTimeout(') {
  if ($engine.Contains($gone)) { $errors += "fill-engine: typing-chain remnant '$gone' still present (v0.34 rebuild deleted the chain — writes are synchronous)" }
}
if ($engine.Contains('res.typing')) { $errors += 'fill-engine: res.typing still set anywhere (no typing state exists anymore)' }
$dobTest10 = Join-Path $Root 'scripts/test-dob-fill.js'
if (Test-Path $dobTest10) {
  $t10 = Get-Content -Raw $dobTest10
  foreach ($marker in 'inputmode="numeric" day/year inputs is NOT a challenge', 'bare inputmode="numeric" + "we sent a code"') {
    if (-not $t10.Contains($marker)) { $errors += "test-dob-fill.js does not cover '$marker' (v0.27 OTP pin)" }
  }
}

# 11. v0.35 (screenshot loop): shown value = the control's OWN
# display text; pick searches every open listbox; popup dismissed
# after every pick, before opening another, and before Year.
if (-not $engine.Contains('function controlShownText(ctl)')) { $errors += 'fill-engine: controlShownText missing (the v0.34 screenshot loop comes back — raw textContent never sees the pick)' }
if (-not $engine.Contains('var shown = controlShownText(ctl);')) { $errors += 'fill-engine: controlShowsValue does not read via controlShownText' }
if (-not $engine.Contains('scopes = boxes.length ? boxes : [document]')) { $errors += 'fill-engine: pickOption searches only the first open listbox (a wanted option in the second open box reports option-not-found)' }
if (-not $engine.Contains('closeOpenDropdown(findCustomControl(kind))')) { $errors += 'fill-engine: the popup is not dismissed right after a pick (lists pile up open)' }
if (([regex]::Matches($engine, 'closeOpenDropdown\(null\)')).Count -lt 1) { $errors += 'fill-engine: closeOpenDropdown(null) is not called before opening a dropdown (v0.50 Item 10 — the second call, before the Year write, is deleted with fillDobFields)' }
# (v0.50 Item 10: the v0.35 test markers lived in the old
# test-dob-fill.js cases, which the manual-DOB rewrite replaced.
# The engine pins above still hold.)

# 8. Node tests (skipped in negative mode — the static replacements
#    above are in-memory only, the files on disk are unchanged).
if (-not $Negative) {
  $dobTest = Join-Path $Root 'scripts/test-dob-fill.js'
  if (-not (Test-Path $dobTest)) { $errors += 'scripts/test-dob-fill.js missing' }
  else {
    & node $dobTest
    if ($LASTEXITCODE -ne 0) { $errors += 'node scripts/test-dob-fill.js FAILED (see output above)' }
  }
  $manualDobTest = Join-Path $Root 'scripts/test-v050-manual-dob.js'
  if (-not (Test-Path $manualDobTest)) { $errors += 'scripts/test-v050-manual-dob.js missing' }
  else {
    & node $manualDobTest
    if ($LASTEXITCODE -ne 0) { $errors += 'node scripts/test-v050-manual-dob.js FAILED (see output above)' }
  }
  $raceTest = Join-Path $Root 'scripts/test-fill-queue-race.js'
  if (-not (Test-Path $raceTest)) { $errors += 'scripts/test-fill-queue-race.js missing' }
  else {
    $hostDll = Join-Path $Root 'src/NativeHost/OutlookAccountManager.NativeHost/bin/Release/net8.0/OutlookAccountManager.NativeHost.dll'
    if (-not (Test-Path $hostDll)) {
      & dotnet build (Join-Path $Root 'src/NativeHost/OutlookAccountManager.NativeHost/OutlookAccountManager.NativeHost.csproj') -c Release --nologo -v q
      if ($LASTEXITCODE -ne 0) { $errors += 'dotnet build of the native host FAILED (race test needs the built host)' }
    }
    if (Test-Path $hostDll) {
      & node $raceTest
      if ($LASTEXITCODE -ne 0) { $errors += 'node scripts/test-fill-queue-race.js FAILED (see output above)' }
    }
  }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-dob-autofill NEGATIVE TEST FAILED: script passed on the old (pre-0.17) pattern'; exit 1 }
  Write-Host "check-dob-autofill negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host 'check-dob-autofill FAILED:'
  $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host 'check-dob-autofill OK (per-entry FIFO queue + lock-based claim + reclaim + prune; 4s stagger gone; PollDobFailed wired; "Add some details" heading; month-name parsing (dobPageValue) + ComboBox .value read; dobFailure banner/status/marker (country failures ride the channel); i18n packs identical; built-in/CDP forward dobFailure like the extension; v0.27: bare inputmode="numeric" is not OTP + fill-step skip + v0.34: typing chain deleted, no timers; v0.35 screenshot loop: controlShownText + multi-listbox pick + close-after-pick/before-open; v0.50 MANUAL DOB (Item 10): fillDobFields + year verify/retry/sync-typed-write + no-dob-data DELETED, test-v050-manual-dob.js green; test-dob-fill.js + test-fill-queue-race.js green).'
