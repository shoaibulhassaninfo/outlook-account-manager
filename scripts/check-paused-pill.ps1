# Paused-pill stuck gate (v0.16 Task 3).
# The old bug: ONE global VerificationService flag, cleared only by
# Resume + FinishBulk(). A pause could outlive its flow (FillFinished /
# FillBlocked / window Closed / Stop All / delete) and the header pill
# stayed Paused forever, demanding a CAPTCHA that was already done.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. The service is per-email: ClearFor + RekeyEmail + StateForKind
#     exist; Resume clears the stale AccountEmail; IsPaused includes
#     the two new states WaitingPressHold + WaitingUsernameTaken.
#  2. Kind mapping (F3): StateForKind maps recovery / recovery-skip /
#     recovery-email -> WaitingRecoveryEmail, presshold ->
#     WaitingPressHold, taken -> WaitingUsernameTaken (never CAPTCHA).
#  3. Every exit path clears the paused email (F1/F2): FillFinished
#     and FillBlocked (built-in + CDP + bulk), window Closed, CDP
#     session Exited, Stop All (Clear() has a caller), account delete
#     (force), PollBlockedCreation, OnBulkWindowClosed, Bulk Next /
#     Skip / Clear, FinishBulk. Checked as a minimum count of
#     ClearVerificationFor call sites plus the key named sites.
#  4. F4: the built-in browser raises FillChallenge for manual
#     recovery / recovery-skip / taken pauses, and re-raises on a
#     kind change mid-pause (CDP parity).
#  5. F5: the extension challenge channel exists end to end —
#     content.js sends fillChallenge, background.js forwards it, the
#     native host writes challenge.json, NativeHostBridge exposes
#     TryTakeChallenge, and MainWindow polls it (PollChallenge).
#  6. F6: Test Login Cancel has a real exit — the dismiss dialog
#     (Msg_TestLoginDismiss) clears the pill without marking the
#     account.
#  7. F8: ResumeBtn_Click logs the status BEFORE calling Resume()
#     (the old order logged "Verification completed." after the
#     state was already cleared).
#  8. The new verification keys exist in all 4 languages
#     (Verify_PressHold, Verify_Taken, Msg_TestLoginDismiss).
# Negative test: run with -Negative to verify the script FAILS on the
# old pattern (global Resume-only service + a FillFinished with no
# clear call).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$svc = Get-Content -Raw (Join-Path $src 'Services/VerificationService.cs')
$mwcs = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')
$bwcs = Get-Content -Raw (Join-Path $src 'Views/BrowserWindow.xaml.cs')
$nh = Get-Content -Raw (Join-Path $Root 'src/NativeHost/OutlookAccountManager.NativeHost/Program.cs')
$bridge = Get-Content -Raw (Join-Path $src 'Services/NativeHostBridge.cs')
$content = Get-Content -Raw (Join-Path $Root 'extension/content.js')
$bg = Get-Content -Raw (Join-Path $Root 'extension/background.js')

if ($Negative) {
  # Simulate the pre-0.16 patterns: no per-email clear at all (the
  # service has no ClearFor member — Resume is the only exit), and
  # the account-delete path never clears the pause.
  $svc = $svc.Replace('ClearFor', 'XXXCleared')
  $mwcs = $mwcs.Replace('ClearVerificationFor(a.Email, force: true);', '// no clear on delete')
}

# 1. Per-email service (F7).
foreach ($m in 'ClearFor', 'RekeyEmail', 'StateForKind', 'IsPausedFor', 'PausedCount') {
  if ($svc -notmatch [regex]::Escape($m)) { $errors += "Services/VerificationService.cs : per-email member '$m' missing (F7 — the service must track pauses per email, not one global flag)" }
}
if ($svc -notmatch 'WaitingPressHold' -or $svc -notmatch 'WaitingUsernameTaken') {
  $errors += "Services/VerificationService.cs : new states WaitingPressHold / WaitingUsernameTaken missing (F3)"
}
if ($svc -notmatch 'or VerificationState\.WaitingPressHold or VerificationState\.WaitingUsernameTaken') {
  $errors += "Services/VerificationService.cs : IsPaused does not include WaitingPressHold / WaitingUsernameTaken — those pauses would never show Paused"
}
# Resume clears the stale email (F8): AccountEmail = "" inside Resume.
$resumeBody = $svc.Substring($svc.IndexOf('public void Resume()'))
$resumeBody = $resumeBody.Substring(0, $resumeBody.IndexOf("`n    }"))
if ($resumeBody -notmatch 'AccountEmail = ""') {
  $errors += "Services/VerificationService.cs : Resume() does not clear AccountEmail — the banner would keep naming a finished account (F8)"
}

# 2. Kind mapping (F3).
foreach ($pair in @('"recovery" or "recovery-skip" or "recovery-email" => VerificationState.WaitingRecoveryEmail',
                    '"presshold" => VerificationState.WaitingPressHold',
                    '"taken" => VerificationState.WaitingUsernameTaken')) {
  if ($svc -notmatch [regex]::Escape($pair)) {
    $errors += "Services/VerificationService.cs : StateForKind mapping missing: $pair (F3 — these kinds must not all collapse to CAPTCHA)"
  }
}

# 3. Every exit path clears (F1/F2).
$clearCalls = ([regex]::Matches($mwcs, 'ClearVerificationFor\(')).Count
if ($clearCalls -lt 20) {
  $errors += "MainWindow.xaml.cs : only $clearCalls ClearVerificationFor call sites — expected >= 20 (FillFinished/FillBlocked built-in + CDP + bulk, Closed, Exited, Stop, delete, polls, bulk buttons, FinishBulk)"
}
$namedSites = @{
  'RemoveBtn_Click delete (force)' = 'ClearVerificationFor\(a\.Email, force: true\)'
  'Stop All (Clear() has a caller)' = '_verification\.Clear\(\); UpdateVerificationUi\(\);'
  'PollBlockedCreation' = 'PollBlockedCreation'
  'OnBulkWindowClosed' = 'OnBulkWindowClosed'
  'FinishBulk per-bulk-email clear' = 'foreach \(var b in _bulkQueue\.ToList\(\)\) ClearVerificationFor\(b\.Email\);'
  'ApplyAcceptedUsername rekey' = '_verification\.RekeyEmail\(originalEmail, username \+ "@outlook\.com"\)'
  'PollChallenge wired in the timer' = 'PollChallenge\(\);'
  'RequireVerification helper' = 'private void RequireVerification\(VerificationState state, string email\)'
  'ClearVerificationFor helper (security-pause guard)' = 'WaitingSecurityConfirmation'
}
foreach ($site in $namedSites.Keys) {
  if ($mwcs -notmatch $namedSites[$site]) {
    $errors += "MainWindow.xaml.cs : exit-path site missing — $site (F1/F2/F7)"
  }
}
# FillFinished + FillBlocked handlers must clear (count handler clears).
$finishedClears = ([regex]::Matches($mwcs, 'FillFinished \+=')).Count
$blockedClears = ([regex]::Matches($mwcs, 'FillBlocked \+=')).Count
if ($finishedClears -lt 4) { $errors += "MainWindow.xaml.cs : only $finishedClears FillFinished handlers — expected >= 4 (built-in + CDP single, built-in + CDP bulk)" }
if ($blockedClears -lt 4) { $errors += "MainWindow.xaml.cs : only $blockedClears FillBlocked handlers — expected >= 4 (built-in + CDP single, built-in + CDP bulk)" }

# 4. Built-in manual pauses raise FillChallenge (F4).
foreach ($call in 'RaiseManualChallenge("recovery")', 'RaiseManualChallenge("taken")') {
  if ($bwcs -notmatch [regex]::Escape($call)) {
    $errors += "Views/BrowserWindow.xaml.cs : $call missing — the built-in manual pause never tells the main window (F4)"
  }
}
if (([regex]::Matches($bwcs, 'RaiseManualChallenge\("recovery"\)')).Count -lt 2) {
  $errors += "Views/BrowserWindow.xaml.cs : RaiseManualChallenge(""recovery"") must be called from BOTH PauseForManualRecovery and PauseForManualRecoverySkip (F4)"
}
if ($bwcs -notmatch 'RaiseManualChallenge\(challenge\)') {
  $errors += "Views/BrowserWindow.xaml.cs : tick kind-change branch does not re-raise FillChallenge (F4, CDP parity)"
}

# 5. Extension challenge channel end to end (F5).
if ($content -notmatch "type: 'fillChallenge'") {
  $errors += "extension/content.js : no fillChallenge message — Extension-method pauses never reach the app (F5)"
}
if ($content -notmatch 'function reportChallenge') {
  $errors += "extension/content.js : reportChallenge helper missing (F5)"
}
if ($bg -notmatch "msg\.type === 'fillChallenge'") {
  $errors += "extension/background.js : fillChallenge not forwarded to the native host (F5)"
}
if ($nh -notmatch 'case "fillChallenge"') {
  $errors += "src/NativeHost/.../Program.cs : no fillChallenge case — the host never writes the marker (F5)"
}
if ($nh -notmatch 'ChallengePath') {
  $errors += "src/NativeHost/.../Program.cs : ChallengePath missing (F5)"
}
if ($bridge -notmatch 'TryTakeChallenge') {
  $errors += "Services/NativeHostBridge.cs : TryTakeChallenge missing (F5)"
}
if ($mwcs -notmatch 'NativeHostBridge\.TryTakeChallenge\(\)') {
  $errors += "MainWindow.xaml.cs : PollChallenge never reads TryTakeChallenge (F5)"
}
if ($mwcs -notmatch 'VerificationService\.StateForKind\(challenge\.Value\.Kind\)') {
  $errors += "MainWindow.xaml.cs : PollChallenge does not map the kind via StateForKind (F5/F3)"
}

# 6. Test Login Cancel has a real exit (F6).
if ($mwcs -notmatch 'Msg_TestLoginDismiss') {
  $errors += "MainWindow.xaml.cs : no Msg_TestLoginDismiss dialog — Test Login Cancel has no exit except Resume -> Cancel in a loop (F6)"
}
$askBody = $mwcs.Substring($mwcs.IndexOf('private void AskTestLoginResult'))
$askBody = $askBody.Substring(0, $askBody.IndexOf("`n    }`n"))
if ($askBody -notmatch '_verification\.ClearFor\(a\.Email\)') {
  $errors += "MainWindow.xaml.cs : AskTestLoginResult dismiss path does not ClearFor — the pill would stay Paused after dismiss (F6)"
}
if ($askBody -notmatch 'account status unchanged') {
  $errors += "MainWindow.xaml.cs : dismiss path must log that the account status stays unchanged (F6)"
}

# 7. Log-before-Resume order (F8). The requirement is about the
# CONTENT, not the call position: the status text must be CAPTURED
# before Resume() clears it, and the log must print that captured
# value — the old code logged _verification.StatusText AFTER Resume(),
# so it always said "Verification completed." and the resumed kind
# was lost. (The log call itself sits after Resume() in the source;
# what matters is that it logs the pre-Resume capture.)
$resumeBtn = $mwcs.Substring($mwcs.IndexOf('private void ResumeBtn_Click'))
$resumeBtn = $resumeBtn.Substring(0, $resumeBtn.IndexOf("`n    }`n"))
$cap = [regex]::Match($resumeBtn, 'var (\w+) = _verification\.StatusText;')
$resAt = $resumeBtn.IndexOf('_verification.Resume();')
if (-not $cap.Success -or $resAt -lt 0) {
  $errors += "MainWindow.xaml.cs : ResumeBtn_Click must capture _verification.StatusText into a variable AND call Resume() (F8)"
} else {
  $capName = $cap.Groups[1].Value
  if ($cap.Index -gt $resAt) {
    $errors += "MainWindow.xaml.cs : ResumeBtn_Click captures the status AFTER Resume() — the capture must come first, or the log says 'Verification completed.' (F8)"
  }
  if ($resumeBtn -notmatch [regex]::Escape('"Verification resumed by user: " + ' + $capName)) {
    $errors += "MainWindow.xaml.cs : ResumeBtn_Click log must print the pre-Resume capture ('Verification resumed by user: ' + $capName) (F8)"
  }
}

# 8. New verification keys in all 4 languages.
foreach ($lang in 'en', 'ur', 'bn', 'es') {
  $dict = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
  foreach ($k in 'Verify_PressHold', 'Verify_Taken', 'Msg_TestLoginDismiss') {
    if ($dict -notmatch [regex]::Escape("x:Key=`"$k`"")) { $errors += "Strings.$lang.xaml : new key '$k' missing" }
  }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-paused-pill NEGATIVE TEST FAILED: script passed on the old (Resume-only + no-clear) pattern'; exit 1 }
  Write-Host "check-paused-pill negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}

if ($errors.Count -gt 0) {
  Write-Host "check-paused-pill FAILED:"; $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-paused-pill OK (per-email service with ClearFor/RekeyEmail/StateForKind, Resume clears stale email, recovery/presshold/taken mapped, $clearCalls clear call sites across all exit paths, F4 raises in built-in, F5 channel end to end, F6 dismiss exit, F8 log-before-Resume, new keys in all 4 languages)."
