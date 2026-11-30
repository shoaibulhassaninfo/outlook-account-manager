# Auto-add audit (v0.14, Task 3, part of the local-first gate).
# Catches the "created account never lands in Account Manager" bug at
# build time instead of on the user's PC. Verified trace (0.14 tree):
#   - single built-in: StartSignupAsync's FillFinished handler only set
#     the status text - no save anywhere. Only the MANUAL Save Created
#     button saved (SaveCreatedBtn_Click).
#   - bulk built-in: already worked (FillFinished -> SaveBulkEntry ->
#     Status "Done"). Must stay untouched.
#   - external (single + bulk): StartSignupAsync gets window == null
#     (no BrowserWindow), so no FillFinished hookup exists at all; the
#     extension reports fillDone to the native host, which only deleted
#     pending-fill.json - nothing was ever saved to accounts.db.
#   - proven bridge pattern reused: file markers polled on the 2-second
#     resource timer (accepted-username.json / blocked-creation.json).
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. Single built-in auto-saves on FillFinished (AutoSaveSingleCreated
#     with the effective email); bulk passes isBulk so the shared
#     handler does NOT double-save (bulk's own handler saves the row).
#  2. Duplicate guard: DatabaseService.EmailExists exists and is used by
#     AutoSaveSingleCreated, SaveBulkEntry and SaveCreatedBtn_Click, so a
#     second save of the same email is a no-op, never a UNIQUE error.
#  3. Native host: fillDone writes completed-creation.json (and still
#     deletes the matching pending-fill.json).
#  4. Bridge: CompletedPath + TryTakeCompletedCreation exist.
#  5. App polls it: the resource timer calls PollCompletedCreation, which
#     consumes the marker and auto-saves the matching single (pending
#     record / create form) or bulk row (Done + progress + FinishBulk).
#  6. External starts are remembered: StartSignupAsync records a
#     pending-external entry when window == null.
#  7. Blocked single external create updates the status text too (before
#     this only the bulk row was marked Failed; single showed nothing).
#  8. Bulk built-in path untouched: StartBulkEntry's FillFinished handler
#     still calls SaveBulkEntry and sets Status "Done".
#  9. New key Cr_AutoSavedFmt exists in all 4 Strings files.
# Negative test: run with -Negative to verify the script FAILS on the old
# (pre-0.14) pattern - FillFinished with status text only, and a fillDone
# case that only deletes pending-fill.json.
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$mw = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')
$bridge = Get-Content -Raw (Join-Path $src 'Services/NativeHostBridge.cs')
$db = Get-Content -Raw (Join-Path $src 'Services/DatabaseService.cs')
$nativeHost = Get-Content -Raw (Join-Path $Root 'src/NativeHost/OutlookAccountManager.NativeHost/Program.cs')

if ($Negative) {
  # Simulate the pre-0.14 bug: FillFinished only sets status text, and
  # fillDone only deletes the pending fill (no completion marker).
  $mw = $mw -replace '(?s)AutoSaveSingleCreated\(effectiveEmail.*?fill\.Password\);', '// (old code: status text only, no save)'
  $nativeHost = $nativeHost -replace 'File\.WriteAllText\(CompletedPath.*?;', '// (old code: no completion marker)'
}

# 1. Single built-in auto-save on FillFinished; bulk excluded via isBulk.
if ($mw -notmatch '(?s)window\.FillFinished \+= .*?if \(isBulk\) return;.*?AutoSaveSingleCreated\(effectiveEmail, displayName, browser, ipModeOverride,') { $errors += "MainWindow: FillFinished handler does not auto-save single creates (AutoSaveSingleCreated with effective email) or does not skip bulk via isBulk" }
if ($mw -notmatch 'StartSignupAsync\(fill, entry\.DisplayName, entry\.Browser, (entry\.IpMode|ipModeOverride \?\? entry\.IpMode), resolvedProxy, proxyResolved, false, isBulk: true, bulkEntry: entry(, freshProfile: freshProfile)?\)') { $errors += "MainWindow: StartBulkEntry does not pass isBulk: true + bulkEntry to StartSignupAsync" }
if ($mw -notmatch '(?s)private void AutoSaveSingleCreated\(string email.*?_db\.AddAccount\(a\)') { $errors += "MainWindow: AutoSaveSingleCreated helper missing or does not insert the account" }
if ($mw -notmatch '(?s)private void AutoSaveSingleCreated\(string email.*?Status = LoginStatus\.PendingVerification') { $errors += "MainWindow: auto-saved account is not PendingVerification" }

# 2. Duplicate guard everywhere a completed signup can be saved twice.
if ($db -notmatch 'public bool EmailExists\(string email\)') { $errors += "DatabaseService: EmailExists lookup missing" }
if ($mw -notmatch '(?s)private void AutoSaveSingleCreated\(string email.*?if \(_db\.EmailExists\(email\)\)') { $errors += "MainWindow: AutoSaveSingleCreated has no EmailExists duplicate guard" }
if ($mw -notmatch '(?s)private void SaveBulkEntry\(BulkEntry entry\)[^}]*?if \(_db\.EmailExists\(entry\.Email\)\)') { $errors += "MainWindow: SaveBulkEntry has no EmailExists duplicate guard" }
if ($mw -notmatch '(?s)private void SaveCreatedBtn_Click.*?if \(_db\.EmailExists\(email\)\)') { $errors += "MainWindow: SaveCreatedBtn_Click has no EmailExists duplicate guard (manual save after auto-save would throw UNIQUE)" }

# 3. Native host writes the completion marker on fillDone.
if ($nativeHost -notmatch 'private static string CompletedPath') { $errors += "NativeHost: CompletedPath missing" }
if ($nativeHost -notmatch '(?s)case "fillDone":.*?File\.WriteAllText\(CompletedPath') { $errors += "NativeHost: fillDone case does not write completed-creation.json" }
if ($nativeHost -notmatch '(?s)case "fillDone":.*?File\.Delete\(PendingFillPath\)') { $errors += "NativeHost: fillDone case no longer deletes the matching pending-fill.json" }

# 4. Bridge exposes the marker.
if ($bridge -notmatch 'public static string CompletedPath') { $errors += "NativeHostBridge: CompletedPath missing" }
if ($bridge -notmatch 'public static string\? TryTakeCompletedCreation\(\)') { $errors += "NativeHostBridge: TryTakeCompletedCreation missing" }

# 5. App polls the marker on the resource timer and saves from it.
if ($mw -notmatch 'PollCompletedCreation\(\);') { $errors += "MainWindow: resource timer does not call PollCompletedCreation" }
if ($mw -notmatch '(?s)private void PollCompletedCreation\(\).*?NativeHostBridge\.TryTakeCompletedCreation\(\)') { $errors += "MainWindow: PollCompletedCreation does not consume the marker via TryTakeCompletedCreation" }
if ($mw -notmatch '(?s)private void ApplyCompletedCreation\(string originalEmail\).*?_pendingExternalCreations\.TryGetValue\(originalEmail') { $errors += "MainWindow: ApplyCompletedCreation does not match the marker against the pending-external record" }
if ($mw -notmatch '(?s)private void ApplyCompletedCreation\(string originalEmail\).*?CompleteBulkEntry\(pend\.Entry\)') { $errors += "MainWindow: ApplyCompletedCreation does not complete the bulk row from the pending-external record" }
if ($mw -notmatch '(?s)private void ApplyCompletedCreation\(string originalEmail\).*?AutoSaveSingleCreated\(pend\.Email') { $errors += "MainWindow: ApplyCompletedCreation does not auto-save the single external create from the pending-external record" }
if ($mw -notmatch '(?s)private void CompleteBulkEntry\(BulkEntry entry\).*?SaveBulkEntry\(entry\); entry\.Status = "Done"') { $errors += "MainWindow: CompleteBulkEntry does not save the bulk row as Done" }

# 6. External starts are remembered (window == null => no FillFinished).
if ($mw -notmatch '(?s)else\s*\{.*?_pendingExternalCreations\[email\] = new PendingExternalCreation') { $errors += "MainWindow: StartSignupAsync does not record a pending-external entry when the browser window is null" }

# 7. Blocked single external create updates the status text.
if ($mw -notmatch '(?s)private void PollBlockedCreation\(\).*?else if \(entry == null\).*?CreateStatusText\.Text = L\.T\("Bw_BlockedFmt"') { $errors += "MainWindow: PollBlockedCreation does not update the status text for a blocked SINGLE external create" }

# 8. Bulk built-in path untouched (regression guard).
if ($mw -notmatch '(?s)window\.FillFinished \+= \(_, _\) =>\s*\{[^}]*?SaveBulkEntry\(entry\); entry\.Status = "Done";') { $errors += "MainWindow: StartBulkEntry FillFinished handler no longer saves the bulk row as Done (bulk built-in regression)" }

# 9. New key exists in all 4 languages.
foreach ($lang in 'en', 'ur', 'bn', 'es') {
  $sx = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
  if ($sx -notmatch 'Cr_AutoSavedFmt') { $errors += "Strings.${lang}: Cr_AutoSavedFmt key missing" }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host "check-auto-add NEGATIVE TEST FAILED: script passed on the old (buggy) pattern"; exit 1 }
  Write-Host "check-auto-add negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}
if ($errors.Count -gt 0) {
  Write-Host "check-auto-add FAILED:"; $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-auto-add OK (single built-in auto-saves on FillFinished; external single+bulk auto-save via completed-creation marker poll; duplicate guard on every save path; blocked single updates status; bulk built-in untouched)."
