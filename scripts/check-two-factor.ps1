# Two-factor setup gate (v0.16 Task 5).
# Post-creation 2FA setup (Shoaib's decisions): after a signup the app
# opens the built-in browser on account.microsoft.com/security, walks
# the two-step-verification wizard, picks "An app" -> "Other" (NOT the
# Microsoft Authenticator branches), copies the secret KEY shown once,
# saves it in Windows Credential Manager, generates the 6-digit TOTP
# code itself (pure C#, RFC 6238) and enters it. Identity-verify /
# sign-in / missing-"Other" steps are the USER's — the app pauses with
# Roman Urdu guidance and never asks for those codes.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. TOTP is pure C# (HMACSHA1 + hand-written Base32 in TotpService)
#     — the app csproj has NO TOTP/OTP NuGet package.
#  2. The key lives in Windows Credential Manager only
#     (CredentialService.SaveTwoFactorKey -> target
#     OutlookAccountManager:2fa:<email>; recovery code under its own
#     target OutlookAccountManager:recovery:<email>), saved the moment
#     the wizard shows it, and the key VALUE never reaches a log line.
#  3. No key / recovery code / TOTP code column in the DB (Accounts
#     table + migrations) and no such property on the Account model —
#     only the HasTwoFactor flag.
#  4. The time-based CODE is stored nowhere (no Save*Code for TOTP
#     codes in CredentialService, no code property persisted); it is
#     generated fresh per verify tick and only entered, never saved.
#  5. "Other" / "different authenticator app" detection exists in
#     fill-engine.js (both text variants), and a missing "Other"
#     reports needOther (pause) — it never falls through to the
#     Authenticator path.
#  6. NO Microsoft Authenticator path: the 2FA functions never click
#     a "Get it now" / Android / iPhone / Windows Phone option (those
#     words appear only in comments there).
#  7. Manager shows the 2FA state: HasTwoFactor flag + grid column
#     (Col_TwoFactor / TwoFactorDisplay) + detail section with the key
#     (read-only) + "Copy 2FA key" button + separate Recovery Code
#     field; deleting the account deletes its key + recovery code.
#  8. Export: ExportRow carries string? TwoFactorKey + RecoveryCode;
#     Excel has "2FA Key" + "Recovery Code" headers right after
#     Password (or after Email when passwords are off), TXT has the
#     two lines right after the Password line, both gated by the
#     includeTwoFactor flag threaded through DoExport.
#  9. Control: "Set up 2FA after creation" checkbox on the Create
#     form + Bulk + Dashboard + Settings, ALL default ON (IsChecked
#     "True"), synced with AppSettings.SetupTwoFactorAfterCreation
#     (default true) in both directions.
# 10. Parity: single + bulk both queue 2FA after the save, through
#     ONE wizard at a time (QueueTwoFactorSetup / PumpTwoFactorQueue
#     with the _twoFactorRunning guard + FreeTwoFactorSlot).
# 11. Pause states: identity-verify / sign-in / missing-"Other" all
#     pause — VerificationService has WaitingTwoFactorIdentity +
#     WaitingTwoFactorHelp, the browser window raises the matching
#     banner, and the engine reports needIdentity / needSignIn /
#     needOther.
# 12. The 34 keys exist in all 4 languages (31 Task-5 keys + 3 v0.25
#    keys: Bw_TwoFactorRecoveryFound, Bulk_Active, Bulk_AccountReady).
# 13. v0.25 (Item 10) engine pins: EnableTfa primary, /additional
#    fallback, setup-app step, qr-before-verify order, key+needCode,
#    recovery-next/finishing, recovery-generate fallback,
#    session-carrying queue, done-on-account-home, notice/passkey/
#    stay-signed-in steps, country-fail surfacing, STEP_RULES.
# 14. v0.25 (Item 11) pins: CreationOutcome + Outcome on both
#    drivers, OnBulkWindowClosed takes the outcome, Active /
#    Account-ready statuses + pills, IsBulkDone counts, auto-close
#    ONLY on 2FA completion, retry stays Failed-only.
# 15. v0.25 (Item 10) extension path pins: bridge request/code +
#    markers, host message types, background forwarding + wizard-tab
#    close on done, content 2FA poll + no-fill guard, marker poll +
#    120 s fallback, account hosts in the manifests.
# 16. v0.44 (Item 10): after a taken rename the drivers' reporting
#    email follows the effective email (UpdateEmail on both drivers,
#    called on FillUsernameAccepted + at 2FA wiring) — the 2FA key /
#    recovery code are saved under the email the account + export use,
#    never under the launch email. The extension path re-reports its
#    key / recovery code on the 'twoFactor' message (effective email).
# Negative test: run with -Negative to verify the script FAILS on
# the pre-Task-5 pattern (no HMACSHA1, no key save, no "different
# authenticator" detection, no 2FA export column, a key column in
# the DB, no 2FA queue).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$totp = Get-Content -Raw (Join-Path $src 'Services/TotpService.cs')
$cred = Get-Content -Raw (Join-Path $src 'Services/CredentialService.cs')
$db = Get-Content -Raw (Join-Path $src 'Services/DatabaseService.cs')
$models = Get-Content -Raw (Join-Path $src 'Models/Models.cs')
$export = Get-Content -Raw (Join-Path $src 'Services/ExportService.cs')
$bwcs = Get-Content -Raw (Join-Path $src 'Views/BrowserWindow.xaml.cs')
$mwcs = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')
$xaml = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$csproj = Get-Content -Raw (Join-Path $src 'OutlookAccountManager.csproj')
$engine = Get-Content -Raw (Join-Path $Root 'extension/fill-engine.js')
$verify = Get-Content -Raw (Join-Path $src 'Services/VerificationService.cs')
$cdp = Get-Content -Raw (Join-Path $src 'Services/CdpBrowserService.cs')
$bridge = Get-Content -Raw (Join-Path $src 'Services/NativeHostBridge.cs')
$nativeHost = Get-Content -Raw (Join-Path $Root 'src/NativeHost/OutlookAccountManager.NativeHost/Program.cs')
$bg = Get-Content -Raw (Join-Path $Root 'extension/background.js')
$content = Get-Content -Raw (Join-Path $Root 'extension/content.js')
$manifest = Get-Content -Raw (Join-Path $Root 'extension/manifest.json')
$manifestFf = Get-Content -Raw (Join-Path $Root 'extension/manifest.firefox.json')

if ($Negative) {
  # Simulate the pre-Task-5 patterns: no HMAC, no key save, no
  # "different authenticator" detection, no 2FA export column, a
  # key column in the DB, no 2FA queue.
  $totp = $totp.Replace('new HMACSHA1(key)', 'XXXNoHmacXXX')
  $cred = $cred.Replace('SaveTwoFactorKey', 'XXXNoSaveXXX')
  $engine = $engine.Replace('different authenticator app', 'XXXNoVariantXXX')
  $export = $export.Replace('ws.Cell(1, next).Value = "2FA Key";', '// no 2FA column')
  $db = $db.Replace('ADD COLUMN HasTwoFactor INTEGER NOT NULL DEFAULT 0', 'ADD COLUMN HasTwoFactor INTEGER NOT NULL DEFAULT 0, TwoFactorKey TEXT')
  $mwcs = $mwcs.Replace('private void QueueTwoFactorSetup', 'XXXNoQueueXXX')
  # v0.25 (Item 10/11): break the primary entry URL, the Outcome
  # signal, the outcome-taking close handler, the extension bridge
  # and the engine's recovery-generate + STEP_RULES pins.
  $mwcs = $mwcs.Replace('TwoFactorEnableUrl = "https://account.live.com/proofs/EnableTfa"', 'XXXNoEnableTfaXXX')
  $bwcs = $bwcs.Replace('public CreationOutcome Outcome', 'XXXNoOutcomeXXX')
  $mwcs = $mwcs.Replace('OnBulkWindowClosed(BulkEntry entry, CreationOutcome', 'XXXNoOutcomeCloseXXX')
  $bridge = $bridge.Replace('WriteTwoFactorRequest', 'XXXNoBridgeXXX')
  $engine = $engine.Replace("'recovery-generate'", 'XXXNoRecoveryGenXXX')
  $engine = $engine.Replace('STEP_RULES: STEP_RULES', 'XXXNoStepRulesXXX')
  $mwcs = $mwcs.Replace('_bulkQueue.Count(IsBulkDone)', '_bulkQueue.Count(b => b.Status == "Done")')
  # v0.41 (Items F + G + H): break the finish-confirm chain, the
  # post-Finish detection, the graceful close, the effective-profile
  # recording and the extension close-tab path.
  $mwcs = $mwcs.Replace('ApplyTwoFactorCompletion', 'XXXNoApplyXXX')
  $mwcs = $mwcs.Replace('_twoFactorPendingCompletion', 'XXXNoPendingXXX')
  $mwcs = $mwcs.Replace('SettleAccountStatusOnSessionClose', 'XXXNoSettleXXX')
  $cdp = $cdp.Replace('TryCloseBrowserGracefullyAsync', 'XXXNoGracefulXXX')
  $cdp = $cdp.Replace('_twoFactorFinishClicked', 'XXXNoFinishXXX')
  $bwcs = $bwcs.Replace('_twoFactorFinishClicked', 'XXXNoFinishXXX')
  $content = $content.Replace('twoFactorFinishClicked', 'XXXNoFinishXXX')
  $bg = $bg.Replace('startTwoFactorClosePoll', 'XXXNoPollXXX')
  # v0.50 (Item 11): break the key-read hardening — old 80-char cap,
  # old fallback gate (no "following"), no group assembly, no loud
  # diagnostic.
  $engine = $engine.Replace('enter the following key', 'XXXNoFollowingXXX')
  $engine = $engine.Replace('t.length > 400', 't.length > 80')
  $engine = $engine.Replace('function twoFactorReadKeyGroups', 'XXXNoGroupsXXX')
  $engine = $engine.Replace('keyUnreadable', 'XXXNoKeyUnreadXXX')
  $cdp = $cdp.Replace('TwoFactorKeyUnreadable', 'XXXNoKeyUnreadXXX')
  $bwcs = $bwcs.Replace('TwoFactorKeyUnreadable', 'XXXNoKeyUnreadXXX')
  $content = $content.Replace('keyUnreadable', 'XXXNoKeyUnreadXXX')
  $mwcs = $mwcs.Replace('TwoFactorKeyUnreadable', 'XXXNoKeyUnreadXXX')
  $bridge = $bridge.Replace('WriteTwoFactorCloseTab', 'XXXNoCloseTabXXX')
  $nativeHost = $nativeHost.Replace('getTwoFactorCloseTab', 'XXXNoCloseTabXXX')
  $db = $db.Replace('EffectiveProfileDir', 'XXXNoEpdXXX')
}
# 1. TOTP pure C# — no NuGet.
if ($totp -notmatch 'using System\.Security\.Cryptography;') {
  $errors += "Services/TotpService.cs : must use System.Security.Cryptography (pure C#, no NuGet)"
}
if ($totp -notmatch 'new HMACSHA1\(key\)') {
  $errors += "Services/TotpService.cs : TOTP must use HMACSHA1 (RFC 6238) — no OTP library"
}
if ($totp -notmatch 'Base32Alphabet') {
  $errors += "Services/TotpService.cs : hand-written Base32 decoder missing (Base32Alphabet)"
}
if ($csproj -match 'PackageReference Include="(OtpNet|Google\.Authenticator|TwoFactorAuth|Otp\.Net)"') {
  $errors += "OutlookAccountManager.csproj : a TOTP NuGet package is referenced — Task 5 is pure C# only"
}

# 2. Key in Credential Manager only, saved at once, value never logged.
if ($cred -notmatch 'public static string TwoFactorTarget\(string email\) => Prefix \+ "2fa:" \+ email;') {
  $errors += "Services/CredentialService.cs : TwoFactorTarget must be Prefix + '2fa:' + email (OutlookAccountManager:2fa:<email>)"
}
if ($cred -notmatch 'public static string RecoveryCodeTarget\(string email\) => Prefix \+ "recovery:" \+ email;') {
  $errors += "Services/CredentialService.cs : RecoveryCodeTarget must be Prefix + 'recovery:' + email (separate from the key)"
}
if ($cred -notmatch 'public static void SaveTwoFactorKey\(string email, string key\)') {
  $errors += "Services/CredentialService.cs : SaveTwoFactorKey(email, key) missing"
}
if ($cred -notmatch 'public static void SaveRecoveryCode\(string email, string code\)') {
  $errors += "Services/CredentialService.cs : SaveRecoveryCode(email, code) missing (recovery code is a DIFFERENT secret from the key)"
}
if ($mwcs -notmatch 'CredentialService\.SaveTwoFactorKey\(email, key\)') {
  $errors += "MainWindow.xaml.cs : OnTwoFactorKeyFound must save the key the moment the wizard shows it (CredentialService.SaveTwoFactorKey(email, key))"
}
$keyFound = $mwcs.Substring($mwcs.IndexOf('private void OnTwoFactorKeyFound'))
$keyFound = $keyFound.Substring(0, $keyFound.IndexOf("`n    }"))
if ($keyFound -match '_logs\.Log\([^;]*\+ key(\s*\+|\s*\))') {
  $errors += "MainWindow.xaml.cs : OnTwoFactorKeyFound must never log the key VALUE (email/count only)"
}

# 3. No key / recovery code / TOTP code in the DB or the Account model.
$accountsTable = $db.Substring($db.IndexOf('CREATE TABLE IF NOT EXISTS Accounts'))
$accountsTable = $accountsTable.Substring(0, $accountsTable.IndexOf(');'))
if ($accountsTable -match 'TwoFactorKey|RecoveryCode|TotpCode|TwoFactorCode') {
  $errors += "Services/DatabaseService.cs : Accounts table must have NO 2FA key / recovery code / TOTP code column (flag only)"
}
if ($db -match 'ADD COLUMN (TwoFactorKey|RecoveryCode|TotpCode|TwoFactorCode)\b') {
  $errors += "Services/DatabaseService.cs : no migration may ever add a 2FA key / recovery code / TOTP code column"
}
if ($db -notmatch 'ADD COLUMN HasTwoFactor INTEGER NOT NULL DEFAULT 0') {
  $errors += "Services/DatabaseService.cs : HasTwoFactor flag migration missing (the ONLY 2FA column allowed)"
}
$accountClass = $models.Substring($models.IndexOf('public sealed class Account'))
$accountClass = $accountClass.Substring(0, $accountClass.IndexOf("`n}"))
if ($accountClass -match 'public string\?? (TwoFactorKey|RecoveryCode|TotpCode|TwoFactorCode) \{ get; set; \}') {
  $errors += "Models/Models.cs : Account must have NO string 2FA key / recovery code / TOTP code property (flag only)"
}
if ($accountClass -notmatch 'public bool HasTwoFactor \{ get; set; \}') {
  $errors += "Models/Models.cs : Account.HasTwoFactor flag missing"
}

# 4. The time-based CODE is stored nowhere.
if ($cred -match 'TotpCode|TwoFactorCode|SaveVerificationCode|SaveTotpCode') {
  $errors += "Services/CredentialService.cs : a TOTP code must never be saved (it changes every 30s — only the KEY is stored)"
}
if ($totp -match 'Save\w*Code|File\.Write|_db\.') {
  $errors += "Services/TotpService.cs : the generator must never persist a code (generate + enter only)"
}
if ($bwcs -notmatch 'var code = TotpService\.GenerateCode\(_twoFactorKey\);') {
  $errors += "Views/BrowserWindow.xaml.cs : the verify code must be generated fresh per tick from the saved key (TotpService.GenerateCode(_twoFactorKey))"
}
if ($bwcs -notmatch 'EnterTwoFactorCodeAsync\(code\)') {
  $errors += "Views/BrowserWindow.xaml.cs : the generated code must only be ENTERED (EnterTwoFactorCodeAsync), never stored"
}

# 5. "Other" / "different authenticator app" detection.
if ($engine -notmatch 'different authenticator app') {
  $errors += "extension/fill-engine.js : the new wizard variant 'I want to use a different authenticator app' must be detected"
}
if ($engine -notmatch 'function findTwoFactorOtherOption\(\)') {
  $errors += "extension/fill-engine.js : findTwoFactorOtherOption() missing"
}
if ($engine -notmatch 'twoFactorStep: twoFactorStep,') {
  $errors += "extension/fill-engine.js : twoFactorStep must be exported on the engine API"
}
if ($engine -notmatch "if \(!other\) \{ out\.needOther = true; setTwoFactorDiag\(out\); return out; \}") {
  $errors += "extension/fill-engine.js : a missing 'Other' option must report needOther (pause) — never guess another path"
}

# 6. NO Microsoft Authenticator path (code only — comments may name it).
$twoFaSection = $engine.Substring($engine.IndexOf('var TWOFACTOR_OTHER_RE'))
$twoFaSection = $twoFaSection.Substring(0, $twoFaSection.IndexOf('twoFactorStep: twoFactorStep,'))
$twoFaCode = ($twoFaSection -split "`r?`n" | Where-Object { $_.Trim() -notmatch '^//' }) -join "`n"
if ($twoFaCode -match 'get it now') {
  $errors += "extension/fill-engine.js : the 2FA functions must never click 'Get it now' (Microsoft Authenticator download)"
}
if ($twoFaCode -match 'android|iphone|windows phone') {
  $errors += "extension/fill-engine.js : the 2FA functions must never pick an Android / iPhone / Windows Phone branch (those push Microsoft Authenticator)"
}

# 7. Manager shows the 2FA state; delete removes key + recovery code.
if ($xaml -notmatch 'Header="\{DynamicResource Col_TwoFactor\}" Binding="\{Binding TwoFactorDisplay\}"') {
  $errors += "MainWindow.xaml : AccountsGrid needs the Col_TwoFactor column bound to TwoFactorDisplay"
}
if ($xaml -notmatch 'x:Name="AddTwoFactorKey" IsReadOnly="True"') {
  $errors += "MainWindow.xaml : Add form needs the read-only AddTwoFactorKey field (key shown from Credential Manager)"
}
if ($xaml -notmatch 'x:Name="CopyTwoFactorKeyBtn"') {
  $errors += "MainWindow.xaml : 'Copy 2FA key' button (CopyTwoFactorKeyBtn) missing"
}
if ($xaml -notmatch 'x:Name="AddRecoveryCode" IsReadOnly="True"') {
  $errors += "MainWindow.xaml : Add form needs the separate read-only AddRecoveryCode field (never mixed with the key)"
}
if ($mwcs -notmatch 'private void CopyTwoFactorKeyBtn_Click') {
  $errors += "MainWindow.xaml.cs : CopyTwoFactorKeyBtn_Click missing (copies the key from Credential Manager to the clipboard)"
}
if ($mwcs -notmatch 'private void RefreshAddTwoFactor\(string email\)') {
  $errors += "MainWindow.xaml.cs : RefreshAddTwoFactor(email) missing (reads key + recovery code for the detail section)"
}
if ($mwcs -notmatch 'CredentialService\.DeleteTwoFactorKey\(a\.Email\)') {
  $errors += "MainWindow.xaml.cs : deleting an account must delete its 2FA key from Credential Manager"
}
if ($mwcs -notmatch 'CredentialService\.DeleteRecoveryCode\(a\.Email\)') {
  $errors += "MainWindow.xaml.cs : deleting an account must delete its recovery code from Credential Manager"
}

# 8. Export columns + flag threading.
if ($export -notmatch 'public string\? TwoFactorKey \{ get; set; \}') {
  $errors += "Services/ExportService.cs : ExportRow.TwoFactorKey must be string? (null = missing, never an invented value)"
}
if ($export -notmatch 'public string\? RecoveryCode \{ get; set; \}') {
  $errors += "Services/ExportService.cs : ExportRow.RecoveryCode must be string? (separate column from the key)"
}
if ($export -notmatch 'ws\.Cell\(1, next\)\.Value = "2FA Key";') {
  $errors += "Services/ExportService.cs : Excel '2FA Key' header missing (right after Password / Email)"
}
if ($export -notmatch 'ws\.Cell\(1, next \+ 1\)\.Value = "Recovery Code";') {
  $errors += "Services/ExportService.cs : Excel 'Recovery Code' header missing (right after '2FA Key')"
}
if ($export -notmatch 'ws\.Cell\(row, c\)\.Value = r\.TwoFactorKey \?\? "";') {
  $errors += "Services/ExportService.cs : Excel 2FA key cell must be 'r.TwoFactorKey ?? """"' — a missing key is an empty cell, never a skipped row"
}
if ($export -notmatch 'sw\.WriteLine\(\$"2FA Key: \{r\.TwoFactorKey \?\? ""\}"\);') {
  $errors += "Services/ExportService.cs : TXT '2FA Key: {r.TwoFactorKey ?? """"}' line missing"
}
if ($export -notmatch 'sw\.WriteLine\(\$"Recovery Code: \{r\.RecoveryCode \?\? ""\}"\);') {
  $errors += "Services/ExportService.cs : TXT 'Recovery Code: {r.RecoveryCode ?? """"}' line missing"
}
if ($export -notmatch 'public static string ExportXlsx\(IEnumerable<ExportRow> rows, string folder, string fileName, bool includePasswords, bool includeTwoFactor = false\)') {
  $errors += "Services/ExportService.cs : ExportXlsx must take 'bool includeTwoFactor = false' as a 5th parameter"
}
if ($export -notmatch 'public static string ExportTxt\(IEnumerable<ExportRow> rows, string folder, string fileName, bool includePasswords, bool includeTwoFactor = false\)') {
  $errors += "Services/ExportService.cs : ExportTxt must take 'bool includeTwoFactor = false' as a 5th parameter"
}
if ($mwcs -notmatch 'ExportService\.ExportTxt\(rows, folder, name, includePasswords, includeTwoFactor\)') {
  $errors += "MainWindow.xaml.cs : DoExport must pass includeTwoFactor to ExportTxt"
}
if ($mwcs -notmatch 'ExportService\.ExportXlsx\(rows, folder, name, includePasswords, includeTwoFactor\)') {
  $errors += "MainWindow.xaml.cs : DoExport must pass includeTwoFactor to ExportXlsx"
}
if ($mwcs -notmatch 'CredentialService\.ReadTwoFactorKey\(a\.Email\)') {
  $errors += "MainWindow.xaml.cs : DoExport must read 2FA keys via CredentialService.ReadTwoFactorKey(a.Email) (at export time, never from the DB)"
}
if ($mwcs -notmatch 'CredentialService\.ReadRecoveryCode\(a\.Email\)') {
  $errors += "MainWindow.xaml.cs : DoExport must read recovery codes via CredentialService.ReadRecoveryCode(a.Email)"
}

# 9. "Set up 2FA after creation" checkboxes, all default ON.
foreach ($cb in 'CrSetupTwoFactor', 'BulkSetupTwoFactor', 'DashCrSetupTwoFactor', 'SetSetupTwoFactor') {
  if ($xaml -notmatch [regex]::Escape("x:Name=`"$cb`"")) {
    $errors += "MainWindow.xaml : checkbox '$cb' missing"
  }
  if ($xaml -notmatch [regex]::Escape("x:Name=`"$cb`"") + '[^>]*IsChecked="True"') {
    $errors += "MainWindow.xaml : '$cb' must be default ON (IsChecked=""True"")"
  }
}
if ($models -notmatch 'public bool SetupTwoFactorAfterCreation \{ get; set; \} = true;') {
  $errors += "Models/Models.cs : AppSettings.SetupTwoFactorAfterCreation must default to true"
}
if ($mwcs -notmatch 'st\.SetupTwoFactorAfterCreation = SetSetupTwoFactor\.IsChecked == true;') {
  $errors += "MainWindow.xaml.cs : Settings save must write SetupTwoFactorAfterCreation from SetSetupTwoFactor"
}
if ($mwcs -notmatch 'SetSetupTwoFactor\.IsChecked = s\.SetupTwoFactorAfterCreation;') {
  $errors += "MainWindow.xaml.cs : Settings load must sync SetSetupTwoFactor from SetupTwoFactorAfterCreation"
}

# 10. Single + bulk parity, one wizard at a time — v0.25 (Item 10):
# the queue carries the SESSION (TwoFactorTarget with the live
# window / CDP session), never just the email — a new unsigned-in
# window was the 0.24 live failure. External kinds (no live session)
# keep the string overload, and every site that does NOT queue says
# so in the Logs (LogTwoFactorSkipped).
if ($mwcs -notmatch [regex]::Escape('MaybeQueueTwoFactorAfterCreation(new TwoFactorTarget(effectiveEmail, TwoFactorKind.BuiltIn, window: window), fill.SetupTwoFactor);')) {
  $errors += "MainWindow.xaml.cs : single built-in FillFinished must queue 2FA in the CREATION window (TwoFactorTarget BuiltIn window: window)"
}
if ($mwcs -notmatch [regex]::Escape('MaybeQueueTwoFactorAfterCreation(new TwoFactorTarget(effectiveEmail, TwoFactorKind.Cdp, cdp: cdp), fill.SetupTwoFactor);')) {
  $errors += "MainWindow.xaml.cs : single CDP FillFinished must queue 2FA in the CREATION session (TwoFactorTarget Cdp cdp: cdp)"
}
if ($mwcs -notmatch [regex]::Escape('MaybeQueueTwoFactorAfterCreation(new TwoFactorTarget(entry.Email, TwoFactorKind.BuiltIn, window: window), entry.Status == "Done" && entry.SetupTwoFactor);')) {
  $errors += "MainWindow.xaml.cs : bulk built-in FillFinished must queue 2FA in the CREATION window (TwoFactorTarget BuiltIn window: window)"
}
if ($mwcs -notmatch [regex]::Escape('MaybeQueueTwoFactorAfterCreation(new TwoFactorTarget(entry.Email, TwoFactorKind.Cdp, cdp: cdp), entry.Status == "Done" && entry.SetupTwoFactor);')) {
  $errors += "MainWindow.xaml.cs : bulk CDP FillFinished must queue 2FA in the CREATION session (TwoFactorTarget Cdp cdp: cdp)"
}
if ($mwcs -notmatch 'private void QueueTwoFactorSetup\(string email\)') {
  $errors += "MainWindow.xaml.cs : QueueTwoFactorSetup(string) overload missing (manual / external entries — no live session to reuse)"
}
if ($mwcs -notmatch 'private void QueueTwoFactorSetup\(TwoFactorTarget target\)') {
  $errors += "MainWindow.xaml.cs : QueueTwoFactorSetup(TwoFactorTarget) overload missing (session-carrying queue)"
}
if ($mwcs -notmatch 'private void PumpTwoFactorQueue\(\)') {
  $errors += "MainWindow.xaml.cs : PumpTwoFactorQueue() missing (one 2FA wizard at a time)"
}
if ($mwcs -notmatch 'if \(_twoFactorRunning\) return;') {
  $errors += "MainWindow.xaml.cs : PumpTwoFactorQueue must guard on _twoFactorRunning (no parallel wizards)"
}
foreach ($site in @('MaybeQueueTwoFactorAfterCreation(pend.Email, pend.SetupTwoFactor);', 'MaybeQueueTwoFactorAfterCreation(originalEmail, CrSetupTwoFactor.IsChecked == true);')) {
  if ($mwcs -notmatch [regex]::Escape($site)) {
    $errors += "MainWindow.xaml.cs : external completion site '$site' missing (string overload is CORRECT for External kind)"
  }
}
# v0.55 Item 1: the 8 completion sites pass setupRequested to
# MaybeQueueTwoFactorAfterCreation, which logs LogTwoFactorSkipped
# (not requested) / Log_TwoFactorManualFmt (Manual mode) centrally —
# the per-site 'else LogTwoFactorSkipped(' shape is gone by design.
$helperSites = ([regex]::Matches($mwcs, [regex]::Escape('MaybeQueueTwoFactorAfterCreation('))).Count
if ($helperSites -ne 11) {
  $errors += "MainWindow.xaml.cs : MaybeQueueTwoFactorAfterCreation must appear 11 times (2 definitions + 1 forward + 8 completion sites) — found $helperSites"
}
if ($mwcs -notmatch [regex]::Escape('LogTwoFactorSkipped(target.Email);')) {
  $errors += "MainWindow.xaml.cs : helper must log LogTwoFactorSkipped when 2FA was not requested (v0.55 Item 1)"
}

# 11. Pause states for the user's steps.
if ($verify -notmatch 'WaitingTwoFactorIdentity') {
  $errors += "Services/VerificationService.cs : WaitingTwoFactorIdentity pause state missing"
}
if ($verify -notmatch 'WaitingTwoFactorHelp') {
  $errors += "Services/VerificationService.cs : WaitingTwoFactorHelp pause state missing"
}
if ($bwcs -notmatch '"twofactor-identity" => L\.T\("Bw_TwoFactorIdentityBanner"\)') {
  $errors += "Views/BrowserWindow.xaml.cs : twofactor-identity banner missing (Roman Urdu guidance for the user's code step)"
}
if ($bwcs -notmatch '"twofactor-help" => L\.T\("Bw_TwoFactorHelpBanner"\)') {
  $errors += "Views/BrowserWindow.xaml.cs : twofactor-help banner missing (sign-in / missing-'Other' guidance)"
}
if ($engine -notmatch "if \(out\.step === 'identity'\) \{ out\.needIdentity = true; setTwoFactorDiag\(out\); return out; \}") {
  $errors += "extension/fill-engine.js : twoFactorStep must report needIdentity on the identity-verify screen"
}
if ($engine -notmatch "if \(out\.step === 'signin'\) \{ out\.needSignIn = true; setTwoFactorDiag\(out\); return out; \}") {
  $errors += "extension/fill-engine.js : twoFactorStep must report needSignIn on the sign-in screen"
}

# 12. New keys in all 4 languages.
$keys = @('Bulk_AccountReady', 'Bulk_Active', 'Bw_TwoFactorCodeEntered', 'Bw_TwoFactorDone', 'Bw_TwoFactorHelpBanner', 'Bw_TwoFactorIdentityBanner', 'Bw_TwoFactorKeyFound', 'Bw_TwoFactorRecoveryFound', 'Bw_TwoFactorStepFmt', 'Col_TwoFactor', 'Exp_IncludeTwoFactor', 'Exp_MissingTwoFactorFmt', 'Exp_TwoFactorPlainWarning', 'Msg_CopyFailed', 'Msg_ExportDoneWithTwoFactor', 'Msg_TwoFactorKeySaveFailed', 'Msg_TwoFactorNeedEmail', 'Set_SetupTwoFactor', 'Set_SetupTwoFactorNote', 'Title_TwoFactor', 'TwoFa_CopyKey', 'TwoFa_DoneFmt', 'TwoFa_Enabled', 'TwoFa_KeyCopied', 'TwoFa_KeyLabel', 'TwoFa_NotEnabled', 'TwoFa_QueuedFmt', 'TwoFa_RecoveryLabel', 'TwoFa_SetupAfterCreate', 'TwoFa_SetupAfterCreateNote', 'TwoFa_SetupBtn', 'TwoFa_Title', 'Verify_TwoFactorHelp', 'Verify_TwoFactorIdentity')
foreach ($lang in 'en', 'ur', 'bn', 'es') {
  $dict = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
  foreach ($k in $keys) {
    if ($dict -notmatch [regex]::Escape("x:Key=`"$k`"")) { $errors += "Strings.$lang.xaml : new key '$k' missing" }
  }
}

# 13. v0.25 (Item 10) engine pins — the wizard sequence as Shoaib
# dictated it (EnableTfa primary, /additional fallback, different-
# authenticator link, Set it up, QR -> key, TOTP, recovery, Finish).
if ($mwcs -notmatch [regex]::Escape('TwoFactorEnableUrl = "https://account.live.com/proofs/EnableTfa"')) {
  $errors += "MainWindow.xaml.cs : 2FA wizard must start at EnableTfa (primary entry)"
}
if ($mwcs -notmatch [regex]::Escape('TwoFactorAdditionalUrl = "https://account.live.com/proofs/manage/additional"')) {
  $errors += "MainWindow.xaml.cs : /additional must be the 2FA fallback URL"
}
if ($engine -notmatch 'function findTwoFactorSetupButton\(\)') {
  $errors += "extension/fill-engine.js : findTwoFactorSetupButton() missing (Update 4 'Set it up')"
}
if ($engine -notmatch "out\.action = 'clickedSetupApp'") {
  $errors += "extension/fill-engine.js : setup-app step must report clickedSetupApp"
}
$qrAt = $engine.IndexOf("if (findTwoFactorCantScan()) return 'qr';")
$verifyAt = $engine.IndexOf("return 'verify-code';")
if ($qrAt -lt 0 -or $verifyAt -lt 0 -or $qrAt -gt $verifyAt) {
  $errors += "extension/fill-engine.js : qr-before-verify order broken — the CantScan check must come BEFORE the verify-code check (Update 5: the QR page also shows a code input)"
}
if ($engine -notmatch [regex]::Escape("if (findTwoFactorCodeInput()) { out.needCode = true; return out; }")) {
  $errors += "extension/fill-engine.js : key page with a code input must set needCode (Update 5: TOTP entered on the key page)"
}
if ($engine -notmatch "out\.action = 'clickedRecoveryNext'") {
  $errors += "extension/fill-engine.js : recovery step must click Next (Update 6 step 3)"
}
if ($engine -notmatch "out\.action = 'clickedFinish'") {
  $errors += "extension/fill-engine.js : finishing step must click Finish (Update 6 step 3)"
}
if ($engine -notmatch "'recovery-generate'") {
  $errors += "extension/fill-engine.js : recovery-generate step missing (Update 6 step 4: /additional fallback)"
}
if ($engine -notmatch "out\.action = 'clickedGenerateRecovery'") {
  $errors += "extension/fill-engine.js : recovery-generate step must click 'Generate a new code'"
}
if ($engine -notmatch [regex]::Escape('if (/\/proofs\/manage\/additional/.test(path) && findTwoFactorGenerateRecovery()')) {
  $errors += "extension/fill-engine.js : recovery-generate must be gated on the /additional page AND checked before 'done'"
}
if ($mwcs -notmatch 'win\.BeginTwoFactorSetup\(TwoFactorEnableUrl') {
  $errors += "MainWindow.xaml.cs : BuiltIn 2FA must start in the creation window (BeginTwoFactorSetup, EnableTfa)"
}
if ($mwcs -notmatch 'await cdp\.BeginTwoFactorSetupAsync\(TwoFactorEnableUrl') {
  $errors += "MainWindow.xaml.cs : Cdp 2FA must start in the creation session (BeginTwoFactorSetupAsync, EnableTfa)"
}
if ($engine -notmatch 'two-step verification \(is on\|turned on') {
  $errors += "extension/fill-engine.js : done detection must match 'two-step verification is on' (account home page counts as done)"
}
if ($engine -notmatch "if \(doneHeading\) return 'done';") {
  $errors += "extension/fill-engine.js : done step must return 'done' on the account home page"
}
foreach ($step in @("'notice'", "'passkey'", "'staysignedin'")) {
  if ($engine -notmatch [regex]::Escape("return $step;")) {
    $errors += "extension/fill-engine.js : post-creation step $step missing (Items 7-9: notice / passkey / stay-signed-in)"
  }
}
if ($bwcs -notmatch 'step == "dob" \|\| step == "country"') {
  $errors += "Views/BrowserWindow.xaml.cs : country-fail surfacing missing (dob/country failure must reach the Logs, Item 6)"
}
if ($cdp -notmatch 'step == "dob" \|\| step == "country"') {
  $errors += "Services/CdpBrowserService.cs : country-fail surfacing missing (dob/country failure must reach the Logs, Item 6)"
}
if ($engine -notmatch 'var STEP_RULES = \{') {
  $errors += "extension/fill-engine.js : STEP_RULES table missing (Item 6 update (c): the AUTO-vs-PAUSE table)"
}
if ($engine -notmatch 'STEP_RULES: STEP_RULES') {
  $errors += "extension/fill-engine.js : STEP_RULES must be exported on the engine API"
}

# 14. v0.25 (Item 11) pins — auto-close + status signal. The close
# is judged by what the browser DID (Outcome), and the close runs
# ONLY when 2FA completes (never on a plain window close).
# v0.41 (Items F + H): the v0.25 silent auto-close is GONE — the
# close now runs ONLY from ApplyTwoFactorCompletion, after the
# finish-confirm dialog's [Close] (or a hand close). The pin below
# checks the close still exists in the completion path, not in
# OnTwoFactorCompleted itself.
if ($models -notmatch 'public enum CreationOutcomeKind \{ Unknown, Created, TwoFactorDone, Failed \}') {
  $errors += "Models/Models.cs : CreationOutcomeKind { Unknown, Created, TwoFactorDone, Failed } missing"
}
if ($models -notmatch 'public sealed class CreationOutcome') {
  $errors += "Models/Models.cs : CreationOutcome type missing (shared by both drivers + MainWindow)"
}
foreach ($driver in @(@('Views/BrowserWindow.xaml.cs', $bwcs), @('Services/CdpBrowserService.cs', $cdp))) {
  if ($driver[1] -notmatch 'public CreationOutcome Outcome') {
    $errors += "$($driver[0]) : Outcome property missing (CreationOutcome signal)"
  }
  if ($driver[1] -notmatch '_lastFillStep') {
    $errors += "$($driver[0]) : _lastFillStep tracking missing (post-creation step proves creation)"
  }
  if ($driver[1] -notmatch '_blockedReason') {
    $errors += "$($driver[0]) : _blockedReason tracking missing (Failed carries the page error)"
  }
}
if ($mwcs -notmatch 'private void OnBulkWindowClosed\(BulkEntry entry, CreationOutcome\? outcome = null\)') {
  $errors += "MainWindow.xaml.cs : OnBulkWindowClosed must take the outcome (BulkEntry, CreationOutcome? = null)"
}
if ($mwcs -notmatch 'OnBulkWindowClosed\(entry, window\.Outcome\)') {
  $errors += "MainWindow.xaml.cs : bulk window Closed must pass window.Outcome"
}
if ($mwcs -notmatch 'OnBulkWindowClosed\(entry, cdp\.Outcome\)') {
  $errors += "MainWindow.xaml.cs : bulk CDP Exited must pass cdp.Outcome"
}
if ($mwcs -notmatch 'entry\.Status = "Active";') {
  $errors += "MainWindow.xaml.cs : 2FA-done bulk row must become 'Active' (MarkBulkEntryActive)"
}
if ($mwcs -notmatch 'entry\.Status = "Account ready";') {
  $errors += "MainWindow.xaml.cs : created-then-closed bulk row must become 'Account ready'"
}
if ($mwcs -notmatch 'private static bool IsBulkDone\(BulkEntry b\)') {
  $errors += "MainWindow.xaml.cs : IsBulkDone helper missing (Done + Active + Account ready)"
}
$doneCounts = ([regex]::Matches($mwcs, [regex]::Escape('_bulkQueue.Count(IsBulkDone)'))).Count
if ($doneCounts -lt 2) {
  $errors += "MainWindow.xaml.cs : done counts must use IsBulkDone in both UpdateBulkProgress and FinishBulk (found $doneCounts)"
}
if ($mwcs -match 'Count\(b => b\.Status == "Done"\)') {
  $errors += "MainWindow.xaml.cs : a Done-only count remains — use IsBulkDone (Done + Active + Account ready)"
}
if ($xaml -notmatch 'Value="Active"') {
  $errors += "MainWindow.xaml : pill trigger for status 'Active' missing"
}
if ($xaml -notmatch 'Value="Account ready"') {
  $errors += "MainWindow.xaml : pill trigger for status 'Account ready' missing"
}
foreach ($k in @('Bulk_Active', 'Bulk_AccountReady')) {
  foreach ($lang in 'en', 'ur', 'bn', 'es') {
    $dict = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
    if ($dict -notmatch [regex]::Escape("x:Key=`"$k`"")) { $errors += "Strings.$lang.xaml : key '$k' missing" }
  }
}
$closeAt = $mwcs.IndexOf('private void OnBulkWindowClosed')
if ($closeAt -ge 0) {
  $closeBody = $mwcs.Substring($closeAt)
  $closeEnd = $closeBody.IndexOf("`n    }")
  if ($closeEnd -ge 0) { $closeBody = $closeBody.Substring(0, $closeEnd) }
  if ($closeBody -match '\.Close\(') {
    $errors += "MainWindow.xaml.cs : OnBulkWindowClosed must never close a window itself (auto-close runs ONLY in OnTwoFactorCompleted)"
  }
}
if ($mwcs -notmatch 'target\.Window\?\.Close\(\)') {
  $errors += "MainWindow.xaml.cs : ApplyTwoFactorCompletion must close the built-in 2FA window (only after the finish-confirm [Close])"
}
# v0.41 (Item F): OnTwoFactorCompleted must NOT close anything
# itself — the silent auto-close is banned. The close lives in
# ApplyTwoFactorCompletion only.
# CRLF note (v0.41 CI fix): Windows CI checkout converts sources to
# CRLF, so NEVER match a trailing "`n" after a closing brace — on
# CRLF the brace is followed by "`r`n" and IndexOf returns -1, which
# makes Substring throw. The leading "`n" before the brace matches
# on BOTH LF and CRLF, and both Substrings are guarded against -1.
$otfcAt = $mwcs.IndexOf('private void OnTwoFactorCompleted')
$otfc = if ($otfcAt -ge 0) { $mwcs.Substring($otfcAt) } else { '' }
$otfcEnd = $otfc.IndexOf("`n    }")
if ($otfcEnd -ge 0) { $otfc = $otfc.Substring(0, $otfcEnd) }
if ($otfc -match 'Window\?\.Close\(\)|StopAsync\(\)') {
  $errors += "MainWindow.xaml.cs : OnTwoFactorCompleted must not close the session itself (v0.41 Item F: silent auto-close banned — the finish-confirm dialog owns the close)"
}
if ($mwcs -notmatch 'public bool IsFailed => Status == "Failed";') {
  $errors += "MainWindow.xaml.cs : retry must stay Failed-only (IsFailed => Status == 'Failed')"
}

# 15. v0.25 (Item 10) extension path pins — the wizard in an
# installed browser reports through marker files (its ONLY outcome
# signal: no window-close event exists there).
if ($bridge -notmatch 'public static void WriteTwoFactorRequest\(string email, string url\)') {
  $errors += "Services/NativeHostBridge.cs : WriteTwoFactorRequest(email, url) missing"
}
if ($bridge -notmatch 'public static void WriteTwoFactorCode\(string email, string code\)') {
  $errors += "Services/NativeHostBridge.cs : WriteTwoFactorCode(email, code) missing"
}
foreach ($m in @('TryTakeTwoFactorKey', 'TryTakeTwoFactorRecoveryCode', 'TryTakeTwoFactorDone', 'TryTakeTwoFactorCodeRequest')) {
  if ($bridge -notmatch $m) {
    $errors += "Services/NativeHostBridge.cs : $m missing (extension 2FA marker read)"
  }
}
foreach ($t in @('"getTwoFactor"', '"getTwoFactorCode"', '"requestTwoFactorCode"', '"twoFactorKey"', '"twoFactorRecoveryCode"', '"twoFactorDone"')) {
  if ($nativeHost -notmatch [regex]::Escape("case $t")) {
    $errors += "NativeHost Program.cs : message type $t missing"
  }
}
if ($bg -notmatch "msg\.type === 'twoFactor'") {
  $errors += "extension/background.js : host 'twoFactor' reply must be forwarded to the wizard tab"
}
if ($bg -notmatch "msg\.type === 'twoFactorCode'") {
  $errors += "extension/background.js : host 'twoFactorCode' reply must be forwarded to the wizard tab"
}
if ($bg -notmatch "msg\.type === 'requestTwoFactorCode'") {
  $errors += "extension/background.js : content 'requestTwoFactorCode' must be forwarded to the host"
}
if ($bg -notmatch 'chrome\.tabs\.remove') {
  $errors += "extension/background.js : wizard tab must close ONLY on the app's close-tab request (v0.41 Item F: silent auto-close on twoFactorDone banned)"
}
$doneAt = $bg.IndexOf("msg.type === 'twoFactorDone'")
if ($doneAt -ge 0) {
  $doneBody = $bg.Substring($doneAt)
  $nextMsg = $doneBody.IndexOf("msg.type ===", 10)
  if ($nextMsg -ge 0) { $doneBody = $doneBody.Substring(0, $nextMsg) }
  if ($doneBody -match 'chrome\.tabs\.remove') {
    $errors += "extension/background.js : twoFactorDone must NOT close the tab (v0.41 Item F: silent auto-close banned — the tab closes on the close-tab request)"
  }
}
if ($content -notmatch 'function twoFactorTick\(\)') {
  $errors += "extension/content.js : twoFactorTick() missing (2FA poll on account hosts)"
}
if ($content -notmatch 'function isTwoFactorPage\(\)') {
  $errors += "extension/content.js : isTwoFactorPage() guard missing (a 2FA page must not run the signup fill)"
}
if ($content -notmatch 'twoFactorEnterCode') {
  $errors += "extension/content.js : twoFactorCode reply must be entered with twoFactorEnterCode"
}
if ($mwcs -notmatch 'private void PollTwoFactorMarkers\(\)') {
  $errors += "MainWindow.xaml.cs : PollTwoFactorMarkers() missing (extension 2FA marker poll)"
}
if ($mwcs -notmatch 'PollTwoFactorMarkers\(\);') {
  $errors += "MainWindow.xaml.cs : PollTwoFactorMarkers must run on the 2-second resource timer"
}
if ($mwcs -notmatch 'TotalSeconds < 120') {
  $errors += "MainWindow.xaml.cs : 120 s no-activity fallback to the built-in window missing"
}
foreach ($mf in @($manifest, $manifestFf)) {
  if ($mf -notmatch 'account\.microsoft\.com') {
    $errors += "extension manifest : account.microsoft.com must be a content-script/host match (2FA wizard host)"
  }
  if ($mf -notmatch 'account\.live\.com') {
    $errors += "extension manifest : account.live.com must be a content-script/host match (EnableTfa host)"
  }
  if ($mf -notmatch '"tabs"') {
    $errors += "extension manifest : 'tabs' permission missing (wizard-tab navigate/close)"
  }
}


# v0.37 (Items 4 + 5 — the 13:08-13:10 2FA-wizard reports): the wizard
# tail was never driven at all — the queue only starts when the signup
# driver reports done, account.live.com was in NEITHER FillHosts list,
# the built-in driver checked the host BEFORE the 2FA dispatch, the
# "turned on" recovery page was read as 'finishing' (the once-shown
# code would be lost), and the app-password / Finish pages had no
# step at all. Pins: host coverage + dispatch order + tail steps +
# recovery-first on the turned-on page + Finish -> done -> auto-close.
if (-not $engine.Contains("'account.live.com'")) { $errors += 'fill-engine: account.live.com is not in HOSTS (the 2FA wizard never ticks)' }
foreach ($pair in @(@{ Name = 'BrowserWindow'; Text = $bwcs }, @{ Name = 'CdpBrowserService'; Text = $cdp })) {
  if (-not $pair.Text.Contains('"account.live.com"')) { $errors += "$($pair.Name): account.live.com is not in FillHosts (the 2FA wizard never ticks on this driver)" }
}
$bwTwo = $bwcs.IndexOf('if (_twoFactorMode)')
$bwHost = $bwcs.IndexOf('if (!FillHosts.Contains(host))')
if ($bwTwo -lt 0 -or $bwHost -lt 0 -or $bwTwo -gt $bwHost) { $errors += 'BrowserWindow: the 2FA dispatch must run BEFORE the FillHosts check (otherwise the wizard never ticks on account.live.com)' }
if (-not $engine.Contains('your new code is')) { $errors += 'fill-engine: the recovery-code reader does not accept the "Your new code is" form (the turned-on page code would be lost)' }
if (-not $engine.Contains('set up your (smart )?phone with an app password')) { $errors += 'fill-engine: no app-password step (the wizard tail stalls after the recovery code)' }
if (-not $engine.Contains('some other apps and devices need an app password')) { $errors += 'fill-engine: no Finish step for the app-password tail page' }
if (-not $engine.Contains('clickedAppPasswordNext')) { $errors += 'fill-engine: the app-password step never clicks Next' }
$tfTest37 = Join-Path $Root 'scripts/test-two-factor-engine.js'
if (Test-Path $tfTest37) {
  $t37 = Get-Content -Raw $tfTest37
  foreach ($marker in '"turned on" page reports the recovery code', 'app-password page clicks Next', 'Finish page clicks Finish', 'done page (no button) reports done', 'unrelated dash-grouped code is not a recovery code') {
    if (-not $t37.Contains($marker)) { $errors += "test-two-factor-engine.js does not cover '$marker' (v0.37 2FA-tail pin)" }
  }
} else { $errors += 'scripts/test-two-factor-engine.js missing' }


# v0.40 (Item 5 — the 03:16 live stall: the wizard OPENS but never
# clicks Next on the key page, never reads the key, never generates
# or enters the TOTP). Pins: (a) the key reader accepts the live
# wording ("Enter the following key into your authenticator app" —
# no "secret" needed) + keys held in an input value + split-group
# keys via the body fallback; (b) the 'key' step ADVANCES past a
# key page that shows no code input (clickedKeyNext, 10 s guard) —
# the v0.25 comment assumed the key page also shows the code input;
# (c) twoFactorEnterCode clears a stale code first and only clicks
# Next when the fresh code verified; (d) a failed code enter counts
# toward the 2-attempt cap on BOTH C# drivers (no infinite silent
# retry).
if (-not $engine.Contains('enter (the )?key')) { $errors += 'fill-engine: twoFactorReadKey gate does not accept "enter the key" wording (the live manual-key page has no "secret"/"manual setup" text)' }
if (-not $engine.Contains('clickedKeyNext')) { $errors += 'fill-engine: the key step never advances past a key page with no code input (deadlock)' }
if (-not $engine.Contains('lastKeyNextClickAt')) { $errors += 'fill-engine: key-Next re-click guard missing (lastKeyNextClickAt)' }
if (-not $engine.Contains("if (input.value) input.value = '';")) { $errors += 'fill-engine: twoFactorEnterCode does not clear a stale code first (Next would be clicked on an expired code)' }
if ($cdp -notmatch '_twoFactorCodeAttempts\+\+') { $errors += 'CdpBrowserService: a failed code enter must count toward the attempt cap (infinite silent retry otherwise)' }
if ($bwcs -notmatch '_twoFactorCodeAttempts\+\+') { $errors += 'BrowserWindow: a failed code enter must count toward the attempt cap (infinite silent retry otherwise)' }
$tfTest40 = Join-Path $Root 'scripts/test-two-factor-engine.js'
if (Test-Path $tfTest40) {
  $t40 = Get-Content -Raw $tfTest40
  foreach ($marker in 'key page with NO code input clicks Next', 'manual key held in an input value is read', 'split-group key (one group per element) is read via the body fallback', 'twoFactorEnterCode replaces a stale code and clicks Verify', '"I can\''t scan the bar code" link is found and clicked') {
    if (-not $t40.Contains($marker)) { $errors += "test-two-factor-engine.js does not cover '$marker' (v0.40 2FA pin)" }
  }
} else { $errors += 'scripts/test-two-factor-engine.js missing' }


# v0.41 (Items F + G + H — the 09:26-09:27 live reports): Finish ->
# Outlook -> close-confirm (15 s, silent auto-close BANNED) -> only
# then Active + 2FA; dashboard reopen keeps the login (effective
# profile dir + graceful close); post-Finish completion when the
# wizard lands on the account home page.
# F: the dialog (FinishConfirmDialog, 15 s timer, Close/Stay),
# DialogService.ShowFinishConfirm, the one-at-a-time queue,
# ApplyTwoFactorCompletion (Active + 2FA flag + save + refresh,
# close only on [Close]), the pending set, Outlook navigation in
# the wizard's own session.
# G: EffectiveProfileDir column (model + CREATE + migration +
# SELECT/INSERT/UPDATE), ProfileDirFor honors it (Profiles root,
# exists), the session records it (built-in + CDP + auto-save),
# graceful StopAsync (Browser.close / browser.close first, kill
# only if still alive). Firefox persistent dir is pinned in
# check-cdp rule 13.
# H: post-Finish detection on both C# drivers + content.js
# (clickedFinish + 2 unknown ticks -> complete), the status
# settles on session close, the creation-finished set.
$dlgXaml = Get-Content -Raw (Join-Path $src 'Views/FinishConfirmDialog.xaml')
$dlgCs = Get-Content -Raw (Join-Path $src 'Views/FinishConfirmDialog.xaml.cs')
$dialogSvc = Get-Content -Raw (Join-Path $src 'Services/DialogService.cs')
$browserSvc = Get-Content -Raw (Join-Path $src 'Services/BrowserService.cs')
if ($dlgXaml -notmatch '15') { $errors += 'Views/FinishConfirmDialog.xaml : 15-second countdown missing (Item F dialog)' }
if ($dlgCs -notmatch 'CloseChosen') { $errors += 'Views/FinishConfirmDialog.xaml.cs : CloseChosen result missing (Item F dialog)' }
if ($dialogSvc -notmatch 'public static bool ShowFinishConfirm\(string email\)') { $errors += 'Services/DialogService.cs : ShowFinishConfirm(email) missing (Item F dialog)' }
foreach ($k in @('Finish_Title', 'Finish_MessageFmt', 'Finish_CountdownFmt', 'Finish_Close', 'Finish_Stay')) {
  foreach ($lang in 'en', 'ur', 'bn', 'es') {
    $dict = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
    if ($dict -notmatch [regex]::Escape("x:Key=`"$k`"")) { $errors += "Strings.$lang.xaml : key '$k' missing (Item F dialog)" }
  }
}
if ($mwcs -notmatch '_twoFactorPendingCompletion') { $errors += 'MainWindow.xaml.cs : _twoFactorPendingCompletion missing (Item F/H: status changes only after Finish -> Outlook -> Close)' }
if ($mwcs -notmatch 'private void QueueFinishConfirm\(string email\)') { $errors += 'MainWindow.xaml.cs : QueueFinishConfirm missing (Item F: one dialog at a time)' }
if ($mwcs -notmatch 'private void ApplyTwoFactorCompletion\(string email, bool closeSession\)') { $errors += 'MainWindow.xaml.cs : ApplyTwoFactorCompletion missing (Item F/H: THE status change)' }
if ($mwcs -notmatch 'ApplyTwoFactorCompletion\(email, closeSession: true\)') { $errors += 'MainWindow.xaml.cs : the finish-confirm [Close] must apply the completion (ApplyTwoFactorCompletion closeSession: true)' }
if ($mwcs -notmatch 'private bool ApplyPendingTwoFactorCompletion\(string email\)') { $errors += 'MainWindow.xaml.cs : ApplyPendingTwoFactorCompletion missing (Item F/H: hand close / dashboard reopen applies the pending status)' }
if ($mwcs -notmatch 'NavigateTwoFactorSessionToOutlook') { $errors += 'MainWindow.xaml.cs : NavigateTwoFactorSessionToOutlook missing (Item F/H: Outlook opens in the wizard session before the close question)' }
if ($mwcs -notmatch 'NavigateTo\(BrowserService\.OutlookLoginUrl\)') { $errors += 'MainWindow.xaml.cs : built-in 2FA session must navigate to Outlook after Finish (NavigateTo OutlookLoginUrl)' }
if ($mwcs -notmatch 'NavigateToAsync\(BrowserService\.OutlookLoginUrl\)') { $errors += 'MainWindow.xaml.cs : CDP 2FA session must navigate to Outlook after Finish (NavigateToAsync OutlookLoginUrl)' }
if ($mwcs -notmatch 'ShowFinishConfirm\(email\)') { $errors += 'MainWindow.xaml.cs : PumpFinishConfirm must show the finish-confirm dialog (ShowFinishConfirm)' }
# v0.41 (Item F, race): ApplyTwoFactorCompletion must capture the
# session BEFORE FreeTwoFactorSlot pumps the queue — the next wizard
# overwrites _twoFactorRunningTarget, so a read after the free could
# close the NEXT wizard's session.
$applyAt = $mwcs.IndexOf('private void ApplyTwoFactorCompletion')
if ($applyAt -lt 0) { $errors += 'MainWindow.xaml.cs : ApplyTwoFactorCompletion missing (checked above)' }
else {
  $applyBody = $mwcs.Substring($applyAt, [Math]::Min(3000, $mwcs.Length - $applyAt))
  $captureAt = $applyBody.IndexOf('var target = _twoFactorRunningTarget;')
  $freeAt = $applyBody.IndexOf('FreeTwoFactorSlot(email);')
  if ($captureAt -lt 0 -or $freeAt -lt 0 -or $captureAt -gt $freeAt) { $errors += 'MainWindow.xaml.cs : ApplyTwoFactorCompletion must capture _twoFactorRunningTarget BEFORE FreeTwoFactorSlot (the queue pump overwrites it)' }
}
if ($mwcs -notmatch 'SettleAccountStatusOnSessionClose') { $errors += 'MainWindow.xaml.cs : SettleAccountStatusOnSessionClose missing (Item H: status settles on session close)' }
if ($mwcs -notmatch '_creationFinishedEmails') { $errors += 'MainWindow.xaml.cs : _creationFinishedEmails missing (Item H: a finished creation with no 2FA becomes Active on close)' }
$settleCalls = ([regex]::Matches($mwcs, [regex]::Escape('SettleAccountStatusOnSessionClose('))).Count
if ($settleCalls -lt 5) { $errors += "MainWindow.xaml.cs : SettleAccountStatusOnSessionClose must be called from the Closed/Exited handlers + its own definition (found $settleCalls, need >= 5)" }
if ($models -notmatch 'public string EffectiveProfileDir') { $errors += 'Models/Models.cs : EffectiveProfileDir property missing (Item G: the dir the sign-in actually lives in)' }
if ($db -notmatch 'EffectiveProfileDir TEXT NOT NULL DEFAULT') { $errors += 'Services/DatabaseService.cs : EffectiveProfileDir column missing from CREATE TABLE + migration (Item G)' }
if ($db -notmatch 'ADD COLUMN EffectiveProfileDir') { $errors += 'Services/DatabaseService.cs : EffectiveProfileDir migration missing (old databases gain the column)' }
if ($db -notmatch 'HasTwoFactor,EffectiveProfileDir FROM Accounts') { $errors += 'Services/DatabaseService.cs : EffectiveProfileDir must be in the SELECT list (Item G)' }
if ($db -notmatch '\$epd') { $errors += 'Services/DatabaseService.cs : EffectiveProfileDir must be written by INSERT + UPDATE ($epd)' }
if ($browserSvc -notmatch 'a\.EffectiveProfileDir') { $errors += 'Services/BrowserService.cs : ProfileDirFor must honor the recorded EffectiveProfileDir (Item G)' }
if ($browserSvc -notmatch 'StartsWith\(root \+ Path\.DirectorySeparatorChar') { $errors += 'Services/BrowserService.cs : the recorded profile dir must be validated under the Profiles root (Item G)' }
if ($mwcs -notmatch '_effectiveProfileDirByEmail') { $errors += 'MainWindow.xaml.cs : _effectiveProfileDirByEmail missing (Item G: the session dir is stashed at FillFinished)' }
if ($mwcs -notmatch 'window\.EffectiveProfileDir') { $errors += 'MainWindow.xaml.cs : the built-in FillFinished handler must stash the window profile dir (Item G)' }
if ($mwcs -notmatch 'cdp\.EffectiveProfileDir') { $errors += 'MainWindow.xaml.cs : the CDP FillFinished handler must stash the session profile dir (Item G)' }
if ($bwcs -notmatch 'public string EffectiveProfileDir') { $errors += 'Views/BrowserWindow.xaml.cs : EffectiveProfileDir missing (Item G: the base dir the window launched with)' }
if ($cdp -notmatch 'TryCloseBrowserGracefullyAsync') { $errors += 'Services/CdpBrowserService.cs : TryCloseBrowserGracefullyAsync missing (Item G: a killed browser loses its cookies)' }
if ($cdp -notmatch 'SendCommandAsync\("Browser\.close"') { $errors += 'Services/CdpBrowserService.cs : graceful close must send CDP Browser.close (Item G)' }
if ($cdp -notmatch 'SendBidiCommandAsync\("browser\.close"') { $errors += 'Services/CdpBrowserService.cs : graceful close must send BiDi browser.close (Item G)' }
if ($cdp -notmatch 'if \(!closedGracefully && Process is \{ HasExited: false \}\)') { $errors += 'Services/CdpBrowserService.cs : the kill must run ONLY when the graceful close failed (Item G)' }
foreach ($pair in @(@{ Name = 'CdpBrowserService'; Text = $cdp }, @{ Name = 'BrowserWindow'; Text = $bwcs })) {
  if ($pair.Text -notmatch '_twoFactorFinishClicked') { $errors += "$($pair.Name) : _twoFactorFinishClicked missing (Item H: post-Finish completion)" }
  if ($pair.Text -notmatch '_twoFactorUnknownTicks >= 2') { $errors += "$($pair.Name) : two unknown ticks after Finish must complete the wizard (Item H)" }
}
if ($content -notmatch 'twoFactorFinishClicked') { $errors += 'extension/content.js : twoFactorFinishClicked missing (Item H: post-Finish completion on the extension path)' }
if ($content -notmatch 'twoFactorUnknownTicks >= 2') { $errors += 'extension/content.js : two unknown ticks after Finish must report done (Item H)' }
if ($content -notmatch "location\.href = 'https://outlook\.live\.com/mail/0/inbox'") { $errors += 'extension/content.js : the wizard tab must open Outlook on done (Item F/H: verify before the close question)' }
if ($bg -notmatch 'startTwoFactorClosePoll') { $errors += 'extension/background.js : startTwoFactorClosePoll missing (Item F: the tab polls for the close request after Finish)' }
if ($bg -notmatch "msg\.type === 'twoFactorCloseTab'") { $errors += 'extension/background.js : twoFactorCloseTab host reply missing (Item F: the close request closes the wizard tab)' }
if ($nativeHost -notmatch [regex]::Escape('case "getTwoFactorCloseTab"')) { $errors += 'NativeHost Program.cs : getTwoFactorCloseTab missing (Item F: the host serves the close request once)' }
if ($bridge -notmatch 'public static void WriteTwoFactorCloseTab\(string email\)') { $errors += 'Services/NativeHostBridge.cs : WriteTwoFactorCloseTab(email) missing (Item F: the app asks the extension to close the tab)' }


# v0.42 (2FA combined page + export 2FA Key — the 13:21 + 13:27 live
# reports): the 'Set up authenticator' page shows the secret key AND
# the 'Code generated by app' input on ONE page. The old engine (a)
# read the USERNAME as the key (the "Account name: Microsoft:<user>"
# element matched the contiguous 16+ alternative and passed the
# digit rule), (b) gave up on a prose first match in the body
# fallback, (c) missed a label-only code input, so it clicked Next
# on an EMPTY code box. The export 2FA Key column was empty for the
# same reason (the key was never reported, so nothing was saved).
# Pins: all-matches key scan (firstValidKeyIn, labelled-first two
# passes), the contiguous-digit guard, the label/ancestor code-input
# fallbacks, the codeInputMissing guard on the 'key' branch, the
# verify-code key attach, the codeInputMissing plumbing on BOTH C#
# drivers + content.js, and the export chain (DoExport reads the
# saved key + recovery code per row; OnTwoFactorKeyFound saves via
# SaveTwoFactorKey after LooksLikeSecret; the extension marker poll
# forwards keys).
if (-not $engine.Contains('function firstValidKeyIn')) { $errors += 'fill-engine: firstValidKeyIn missing (v0.42: the key scan must try EVERY match, not just the first)' }
if (-not $engine.Contains('labeledOnly')) { $errors += 'fill-engine: the key scan must prefer labelled matches first (v0.42: the username element must not win over the Secret key line)' }
if (-not $engine.Contains('function pageWantsCode')) { $errors += 'fill-engine: pageWantsCode missing (v0.42: the key branch must know the page wants a code)' }
if (-not $engine.Contains('codeInputMissing')) { $errors += 'fill-engine: codeInputMissing missing (v0.42: never Next on an empty code box)' }
if (-not $engine.Contains('aria-label*="code generated"')) { $errors += 'fill-engine: findTwoFactorCodeInput must accept the aria-label code input (v0.42: label-only code input)' }
if (-not $engine.Contains('out.key = vk')) { $errors += 'fill-engine: the verify-code branch must attach a readable key (v0.42: combined page detected as verify-code)' }
foreach ($pair in @(@{ Name = 'CdpBrowserService'; Text = $cdp }, @{ Name = 'BrowserWindow'; Text = $bwcs })) {
  if (-not $pair.Text.Contains('codeInputMissing')) { $errors += "$($pair.Name) : TwoFactorDriverScript must carry codeInputMissing (v0.42: combined page)" }
  if (-not $pair.Text.Contains('if (Flag("codeInputMissing"))')) { $errors += "$($pair.Name) : the 2FA tick must pause on codeInputMissing (v0.42: never Next on an empty code box)" }
}
if (-not $content.Contains('codeInputMissing')) { $errors += 'extension/content.js : twoFactorTick must handle codeInputMissing (v0.42: loud help banner, not a silent stall)' }
if (-not $mwcs.Contains('ReadTwoFactorKey(a.Email)')) { $errors += 'MainWindow.xaml.cs : DoExport must read the saved 2FA key per row (v0.42: empty 2FA Key column)' }
if (-not $mwcs.Contains('ReadRecoveryCode(a.Email)')) { $errors += 'MainWindow.xaml.cs : DoExport must read the saved recovery code per row (v0.42: export chain)' }
if (-not $mwcs.Contains('SaveTwoFactorKey(email, key)')) { $errors += 'MainWindow.xaml.cs : OnTwoFactorKeyFound must save the key (v0.42: nothing saved, nothing exported)' }
if (-not $mwcs.Contains('LooksLikeSecret')) { $errors += 'MainWindow.xaml.cs : the key save must be gated by LooksLikeSecret (v0.42: a username must never be saved as a key)' }
if (-not $mwcs.Contains('PollTwoFactorMarkers()')) { $errors += 'MainWindow.xaml.cs : PollTwoFactorMarkers missing (v0.42: the extension key path forwards to OnTwoFactorKeyFound)' }
$tfTest42 = Join-Path $Root 'scripts/test-v042-twofactor-combined.js'
if (Test-Path $tfTest42) {
  $t42 = Get-Content -Raw $tfTest42
  foreach ($marker in 'combined page detects as step key', 'label-only', 'codeInputMissing') {
    if (-not $t42.Contains($marker)) { $errors += "test-v042-twofactor-combined.js does not cover '$marker' (v0.42 combined-page pin)" }
  }
} else { $errors += 'scripts/test-v042-twofactor-combined.js missing' }

# v0.44 (Item 10 — export 2FA Key / Recovery Code empty after a taken
# rename, the 00:27 live report): the account is saved + the export
# reads under the EFFECTIVE email, but both in-process drivers kept
# reporting 2FA events under the LAUNCH email — the key / recovery
# code were saved under a Credential Manager target the export never
# reads, so the columns came out empty even when the wizard HAD
# captured both secrets. The fix re-keys the driver's reporting
# email the moment the rename is known (FillUsernameAccepted) and
# again at 2FA wiring (the wizard target email is authoritative).
# The extension path was already safe: content.js resets its reported
# key / recovery code on the 'twoFactor' message, so they re-report
# under the message's (effective) email — pinned here so it never
# regresses. The export read side itself was verified, not changed
# (DoExport reads the same targets; the writer is proven by
# TwoFactorTest section 5 + the new section 7 seam test).
foreach ($pair in @(@{ Name = 'CdpBrowserService'; Text = $cdp }, @{ Name = 'BrowserWindow'; Text = $bwcs })) {
  if (-not $pair.Text.Contains('public void UpdateEmail(string email)')) { $errors += "$($pair.Name) : UpdateEmail missing (v0.44 Item 10: the driver must be re-keyable after a taken rename)" }
  if (-not $pair.Text.Contains('_originalEmail = email.Trim()')) { $errors += "$($pair.Name) : UpdateEmail must re-key _originalEmail (v0.44 Item 10: 2FA events must carry the effective email)" }
}
if ($bwcs.Contains('private readonly string _originalEmail')) { $errors += 'BrowserWindow : _originalEmail must NOT be readonly (v0.44 Item 10: UpdateEmail has to re-key it)' }
if (-not $mwcs.Contains('win.UpdateEmail(email);')) { $errors += 'MainWindow.xaml.cs : WireTwoFactorWindow must re-key the window to the wizard target email (v0.44 Item 10)' }
if (-not $mwcs.Contains('cdp.UpdateEmail(email);')) { $errors += 'MainWindow.xaml.cs : WireTwoFactorCdp must re-key the session to the wizard target email (v0.44 Item 10)' }
if (-not $mwcs.Contains('window.UpdateEmail(effectiveEmail);')) { $errors += 'MainWindow.xaml.cs : the built-in FillUsernameAccepted handler must re-key the window to the effective email (v0.44 Item 10)' }
if (-not $mwcs.Contains('cdp.UpdateEmail(effectiveEmail);')) { $errors += 'MainWindow.xaml.cs : the CDP FillUsernameAccepted handler must re-key the session to the effective email (v0.44 Item 10)' }
if (-not $content.Contains("twoFactorReportedKey = '';")) { $errors += 'extension/content.js : the twoFactor message must reset the reported key so it re-reports under the effective email (v0.44 Item 10: extension path)' }
if (-not $content.Contains("twoFactorReportedRecovery = '';")) { $errors += 'extension/content.js : the twoFactor message must reset the reported recovery code so it re-reports under the effective email (v0.44 Item 10: extension path)' }

# v0.44 (Item 9 — 2FA wizard stuck AGAIN on the live v0.43 run, the
# 00:22 report): (a) the key->code chain never ran — the engine never
# generated the TOTP from the secret key, the user typed the code
# himself; (b) the "Two-step verification is turned on" recovery page
# did nothing — no code read/save, no Next. Root cause of (a), proven
# against faithful live-shape repros (test-v044-twofactor-live.js):
# findTwoFactorCodeInput path (c) required the input's container NOT
# to say 'secret key' — but on the live combined page the whole form
# is one container, so EVERY ancestor within 4 levels mentions the
# secret key and the code input was never found (codeInputMissing,
# driver paused). The guard is now input-level only (an input whose
# OWN aria-label/name/id mentions the secret key is skipped); the
# readonly skip stays. (b) was proven NOT to be an engine break: the
# live turned-on shape (5-group code, "Print code" link, Next)
# detects as 'recovery', reads the code and clicks Next — it stalled
# downstream of (a)'s pause. The 2FA JS tests were ORPHANED (marker
# checks only, never executed — the same trap as v0.43's
# test-v041-live-issues.js) — they RUN here now.
if ($engine.Contains('!/secret key/i.test(nt)')) { $errors += 'fill-engine: findTwoFactorCodeInput still has the ancestor secret-key exclusion (v0.44 Item 9a — it rejects the code input on the live combined page where the whole form is one container)' }
if (-not $engine.Contains('if (/secret key/i.test(ownLabel)) continue;')) { $errors += 'fill-engine: findTwoFactorCodeInput has no input-level secret-key guard (v0.44 Item 9a — the ancestor exclusion was replaced, not just deleted)' }
$tfTest44 = Join-Path $Root 'scripts/test-v044-twofactor-live.js'
if (Test-Path $tfTest44) {
  $t44 = Get-Content -Raw $tfTest44
  foreach ($marker in 'live combined page detects as step key', 'div-label code input is found', 'turned-on page detects as step recovery', 'long-container code is read', 'split-span code is read') {
    if (-not $t44.Contains($marker)) { $errors += "test-v044-twofactor-live.js does not cover '$marker' (v0.44 Item 9 live-shape pin)" }
  }
} else { $errors += 'scripts/test-v044-twofactor-live.js missing' }
# v0.50 (Item 11 — the 12:31 live report: 2FA key not fetched, no
# TOTP code, no Next after code; recovery code IS fetched + exported,
# 2FA Key column empty). ROOT CAUSE: twoFactorReadKey() — (1) element
# scan cap 80 chars; (2) body-fallback gate did not match Microsoft's
# actual wording "Enter the following key into your authenticator
# app"; (3) when the read failed, the step fell to 'verify-code' and
# ticked silently forever. FIX: cap 80 -> 400, gate fixed, per-group
# span assembly (twoFactorReadKeyGroups), loud keyUnreadable + keyDiag
# ('no-key-phrasing' / 'fallback-gate-no-match' /
# 'body-fallback-no-match' / 'read-error') plumbed through both
# drivers + content.js + MainWindow.
if (-not $engine.Contains('enter the following key')) { $errors += 'fill-engine: twoFactorReadKey body-fallback gate does not match "enter the following key" (v0.50 Item 11 — Microsoft actual wording)' }
if (-not $engine.Contains('t.length > 400')) { $errors += 'fill-engine: twoFactorReadKey element scan cap is not 400 (v0.50 Item 11 — long containers skipped)' }
if (-not $engine.Contains('function twoFactorReadKeyGroups')) { $errors += 'fill-engine: twoFactorReadKeyGroups missing (v0.50 Item 11 — per-group span assembly)' }
if (-not $engine.Contains('keyUnreadable')) { $errors += 'fill-engine: keyUnreadable missing (v0.50 Item 11 — loud diagnostic instead of a silent stall)' }
if (-not $engine.Contains('function keyDiagText')) { $errors += 'fill-engine: keyDiagText missing (v0.50 Item 11 — the reason must be named)' }
foreach ($pair in @(@{ Name = 'CdpBrowserService'; Text = $cdp }, @{ Name = 'BrowserWindow'; Text = $bwcs })) {
  if (-not $pair.Text.Contains('keyUnreadable')) { $errors += "$($pair.Name) : TwoFactorDriverScript must carry keyUnreadable (v0.50 Item 11)" }
  if (-not $pair.Text.Contains('TwoFactorKeyUnreadable')) { $errors += "$($pair.Name) : TwoFactorKeyUnreadable event missing (v0.50 Item 11)" }
}
if (-not $content.Contains('keyUnreadable')) { $errors += 'extension/content.js : twoFactorTick must log keyUnreadable (v0.50 Item 11)' }
if (-not $mwcs.Contains('TwoFactorKeyUnreadable += ')) { $errors += 'MainWindow.xaml.cs : TwoFactorKeyUnreadable wiring missing (v0.50 Item 11 — loud log)' }
$tfTest50 = Join-Path $Root 'scripts/test-v050-2fa-key.js'
if (Test-Path $tfTest50) {
  $t50 = Get-Content -Raw $tfTest50
  foreach ($marker in 'key in a long element is read', 'key split across per-group spans is assembled', 'body-text fallback reads the key on Microsoft wording', 'unreadable key reports keyUnreadable', 'lowercase key is read uppercased', 'username under the key instruction is never read as a key') {
    if (-not $t50.Contains($marker)) { $errors += "test-v050-2fa-key.js does not cover '$marker' (v0.50 Item 11 pin)" }
  }
} else { $errors += 'scripts/test-v050-2fa-key.js missing' }
if (-not $Negative) {
  foreach ($t in 'test-two-factor-engine.js', 'test-v042-twofactor-combined.js', 'test-v044-twofactor-live.js', 'test-v050-2fa-key.js') {
    $tp = Join-Path $Root "scripts/$t"
    if (-not (Test-Path $tp)) { $errors += "scripts/$t missing" }
    else {
      & node $tp
      if ($LASTEXITCODE -ne 0) { $errors += "node scripts/$t FAILED (see output above)" }
    }
  }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-two-factor NEGATIVE TEST FAILED: script passed on the pre-Task-5 pattern'; exit 1 }
  Write-Host "check-two-factor negative test OK (script correctly fails on the pre-Task-5 pattern: $($errors.Count) error(s))."
  exit 0
}

if ($errors.Count -gt 0) {
  Write-Host "check-two-factor FAILED:"; $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-two-factor OK (pure-C# TOTP, key + recovery code in Credential Manager only, no key/code in DB, code stored nowhere, Other/different-authenticator detection, no Authenticator path, Manager detail + copy + delete cleanup, 2FA export columns + flag, checkboxes default ON, single+bulk parity one-wizard queue, identity/sign-in/help pauses, 34 keys x 4 languages, v0.25 Item 10 engine pins [EnableTfa primary, /additional fallback, setup-app, qr-before-verify, key+needCode, recovery-next/finishing, recovery-generate, session-carrying queue, done-on-account-home, notice/passkey/staysignedin, country-fail, STEP_RULES], Item 11 pins [CreationOutcome + Outcome on both drivers, outcome-taking close, Active/Account-ready pills, IsBulkDone counts, retry Failed-only], Item 10 extension path pins [bridge + host + background + content + marker poll + 120 s fallback], v0.37 wizard tail [account.live.com host on all drivers, 2FA dispatch before host check, recovery-first on the turned-on page, app-password Next, Finish click, done -> auto-close], v0.41 F/G/H [finish-confirm dialog 15 s + one-at-a-time queue + ApplyTwoFactorCompletion, silent auto-close banned everywhere, effective profile dir + graceful close, post-Finish completion on both drivers + content.js], v0.42 combined page [firstValidKeyIn labelled-first, pageWantsCode, codeInputMissing on both drivers + content.js, verify-code key attach, export key/recovery chain], v0.44 Item 10 [UpdateEmail on both drivers + FillUsernameAccepted and 2FA-wiring re-key, extension re-report on the twoFactor message, save->export seam test], v0.44 Item 9 [findTwoFactorCodeInput ancestor secret-key exclusion REMOVED (input-level guard instead), live-shape repros test-v044-twofactor-live.js green (combined page live heading + key suffix, split-element key, div-label input, turned-on 5-group recovery code + Next, long-container + split-span fallbacks); 2FA JS tests now EXECUTED here, not just marker-checked]; v0.50 Item 11 [key-read cap 400 + \"enter the following key\" gate + per-group assembly + keyUnreadable/keyDiag on both drivers + content.js + MainWindow, test-v050-2fa-key.js green])."
