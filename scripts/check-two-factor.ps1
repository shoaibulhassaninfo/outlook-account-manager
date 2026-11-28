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
# 12. The 31 new keys exist in all 4 languages.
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
$keyFound = $keyFound.Substring(0, $keyFound.IndexOf("`n    }`n"))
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
$accountClass = $accountClass.Substring(0, $accountClass.IndexOf("`n}`n"))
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
if ($engine -notmatch "if \(!other\) \{ out\.needOther = true; return out; \}") {
  $errors += "extension/fill-engine.js : a missing 'Other' option must report needOther (pause) — never guess another path"
}

# 6. NO Microsoft Authenticator path (code only — comments may name it).
$twoFaSection = $engine.Substring($engine.IndexOf('var TWOFACTOR_OTHER_RE'))
$twoFaSection = $twoFaSection.Substring(0, $twoFaSection.IndexOf('twoFactorStep: twoFactorStep,'))
$twoFaCode = ($twoFaSection -split "`n" | Where-Object { $_.Trim() -notmatch '^//' }) -join "`n"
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

# 10. Single + bulk parity, one wizard at a time.
if ($mwcs -notmatch 'private void QueueTwoFactorSetup\(string email\)') {
  $errors += "MainWindow.xaml.cs : QueueTwoFactorSetup(email) missing"
}
if ($mwcs -notmatch 'private void PumpTwoFactorQueue\(\)') {
  $errors += "MainWindow.xaml.cs : PumpTwoFactorQueue() missing (one 2FA wizard at a time)"
}
if ($mwcs -notmatch 'if \(_twoFactorRunning\) return;') {
  $errors += "MainWindow.xaml.cs : PumpTwoFactorQueue must guard on _twoFactorRunning (no parallel wizards)"
}
if ($mwcs -notmatch 'if \(fill\.SetupTwoFactor\) QueueTwoFactorSetup\(effectiveEmail\);') {
  $errors += "MainWindow.xaml.cs : single Create (built-in + CDP FillFinished) must queue 2FA after the save"
}
if ($mwcs -notmatch 'if \(entry\.Status == "Done" && entry\.SetupTwoFactor\) QueueTwoFactorSetup\(entry\.Email\);') {
  $errors += "MainWindow.xaml.cs : bulk entries must queue 2FA per finished account (SetupTwoFactor parity)"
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
if ($engine -notmatch "if \(out\.step === 'identity'\) \{ out\.needIdentity = true; return out; \}") {
  $errors += "extension/fill-engine.js : twoFactorStep must report needIdentity on the identity-verify screen"
}
if ($engine -notmatch "if \(out\.step === 'signin'\) \{ out\.needSignIn = true; return out; \}") {
  $errors += "extension/fill-engine.js : twoFactorStep must report needSignIn on the sign-in screen"
}

# 12. New keys in all 4 languages.
$keys = @('Bw_TwoFactorCodeEntered', 'Bw_TwoFactorDone', 'Bw_TwoFactorHelpBanner', 'Bw_TwoFactorIdentityBanner', 'Bw_TwoFactorKeyFound', 'Bw_TwoFactorStepFmt', 'Col_TwoFactor', 'Exp_IncludeTwoFactor', 'Exp_MissingTwoFactorFmt', 'Exp_TwoFactorPlainWarning', 'Msg_CopyFailed', 'Msg_ExportDoneWithTwoFactor', 'Msg_TwoFactorKeySaveFailed', 'Msg_TwoFactorNeedEmail', 'Set_SetupTwoFactor', 'Set_SetupTwoFactorNote', 'Title_TwoFactor', 'TwoFa_CopyKey', 'TwoFa_DoneFmt', 'TwoFa_Enabled', 'TwoFa_KeyCopied', 'TwoFa_KeyLabel', 'TwoFa_NotEnabled', 'TwoFa_QueuedFmt', 'TwoFa_RecoveryLabel', 'TwoFa_SetupAfterCreate', 'TwoFa_SetupAfterCreateNote', 'TwoFa_SetupBtn', 'TwoFa_Title', 'Verify_TwoFactorHelp', 'Verify_TwoFactorIdentity')
foreach ($lang in 'en', 'ur', 'bn', 'es') {
  $dict = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
  foreach ($k in $keys) {
    if ($dict -notmatch [regex]::Escape("x:Key=`"$k`"")) { $errors += "Strings.$lang.xaml : new key '$k' missing" }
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
Write-Host "check-two-factor OK (pure-C# TOTP, key + recovery code in Credential Manager only, no key/code in DB, code stored nowhere, Other/different-authenticator detection, no Authenticator path, Manager detail + copy + delete cleanup, 2FA export columns + flag, checkboxes default ON, single+bulk parity one-wizard queue, identity/sign-in/help pauses, 31 keys x 4 languages)."
