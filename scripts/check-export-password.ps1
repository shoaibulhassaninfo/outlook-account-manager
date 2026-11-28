# Export-password gate (v0.16 Task 4).
# Plain-text password export (Shoaib's decision, reverses the old
# "passwords are NEVER exported in plain text" rule) — allowed ONLY
# through the explicit opt-in checkbox (default CHECKED) + a Yes/No
# confirm at the DoExport choke point, with passwords read at export
# time from Windows Credential Manager, never from the DB.
#
# Rules enforced (any hit = ERROR, exit 1):
#  1. ExportService has the ExportRow DTO (Account + string? Password)
#     — the Task 5 extension point (2FA Key / Recovery Code go there).
#  2. Excel: Password is column 3 (after Email) when included, 9
#     columns total (header range 1,1,1,9); without it the old 8-column
#     layout is exact (range 1,1,1,8). Missing password = empty cell
#     (?? ""), row never skipped.
#  3. TXT: "Password: ..." line right after the Email Address line,
#     only when included, always written even when empty (?? "").
#  4. includePasswords is threaded as a bool parameter through
#     DoExport — Export page passes ExportIncludePasswordsCheck,
#     Dashboard passes DashIncludePasswordsCheck, Account Manager goes
#     through the 1-arg overload (Export page checkbox). No entry
#     point may read a page control from inside DoExport for this.
#     (v0.16 Task 5: DoExport gained an OPTIONAL 5th parameter,
#     'bool includeTwoFactor = false' — same threading rule, the
#     call-site patterns below now expect the 5th argument too.)
#  5. Passwords come ONLY from CredentialService.Read(a.Email) in
#     DoExport (target OutlookAccountManager:<email> lives in
#     CredentialService); ExportService never touches
#     CredentialService, so the writers stay pure/testable.
#  6. No password in the DB: Accounts table has no Password column
#     (only the HasStoredPassword flag) and the Account model has no
#     string Password property.
#  7. Missing password: row kept, count reported (status text via
#     Exp_MissingPasswordsFmt + "without a saved password" in the
#     Export Completed log) — and no password VALUE ever reaches a log
#     line.
#  8. Confirm dialog (Msg_ExportPlainPasswordConfirm /
#     Title_PlainPasswordExport, YesNo + Warning) runs BEFORE the file
#     is written, and a non-Yes returns without writing anything.
#     The toast tells the truth too: Msg_ExportDoneWithPasswords when
#     passwords were included (the old Msg_ExportDone says they were
#     NOT exported in plain text).
#  9. The OLD "Include passwords" checkbox (ExportEncryptedCheck) is
#     untouched — still .enc-only, still default UNCHECKED — and the
#     .enc flow (condition + ExportEncryptedCredentials signature) is
#     unchanged. The new checkboxes are separate controls, default
#     CHECKED, with a warning that shows only while checked.
# 10. Preview grid never shows a password (ExportPreviewGrid has no
#     Password column/binding).
# 11. The 6 new keys exist in all 4 languages.
# Negative test: run with -Negative to verify the script FAILS on the
# old pattern (no Password column, no CredentialService read in
# DoExport, no includePasswords parameter).
param(
  [string]$Root = (Split-Path -Parent $PSScriptRoot),
  [switch]$Negative
)
$ErrorActionPreference = 'Stop'
$src = Join-Path $Root 'src/OutlookAccountManager'
$errors = @()

$export = Get-Content -Raw (Join-Path $src 'Services/ExportService.cs')
$mwcs = Get-Content -Raw (Join-Path $src 'MainWindow.xaml.cs')
$xaml = Get-Content -Raw (Join-Path $src 'MainWindow.xaml')
$db = Get-Content -Raw (Join-Path $src 'Services/DatabaseService.cs')
$models = Get-Content -Raw (Join-Path $src 'Models/Models.cs')
$cred = Get-Content -Raw (Join-Path $src 'Services/CredentialService.cs')

if ($Negative) {
  # Simulate the pre-0.16 patterns: no Password column in Excel, no
  # Credential Manager read in DoExport, no includePasswords param.
  $export = $export.Replace('ws.Cell(1, 3).Value = "Password";', '// no password column')
  $mwcs = $mwcs.Replace('CredentialService.Read(a.Email)', 'XXXNoReadXXX')
  $mwcs = $mwcs.Replace('bool includePasswords', 'XXXNoParamXXX')
}

# 1. ExportRow DTO (Task 5 extension point).
if ($export -notmatch 'public sealed class ExportRow') {
  $errors += "Services/ExportService.cs : ExportRow DTO missing (Account + string? Password — Task 5 adds 2FA Key / Recovery Code here)"
}
if ($export -notmatch 'public required Account Account \{ get; set; \}') {
  $errors += "Services/ExportService.cs : ExportRow.Account missing"
}
if ($export -notmatch 'public string\? Password \{ get; set; \}') {
  $errors += "Services/ExportService.cs : ExportRow.Password must be string? (null = missing, never an invented value)"
}

# 2. Excel Password column (col 3, 9 cols when included, 8 when not).
if ($export -notmatch 'ws\.Cell\(1, 3\)\.Value = "Password";') {
  $errors += "Services/ExportService.cs : Excel Password header missing at column 3 (right after Email Address)"
}
if ($export -notmatch 'ws\.Range\(1, 1, 1, 9\)\.Style\.Font\.Bold = true;') {
  $errors += "Services/ExportService.cs : Excel header range must be (1,1,1,9) when passwords are included"
}
if ($export -notmatch 'ws\.Range\(1, 1, 1, 8\)\.Style\.Font\.Bold = true;') {
  $errors += "Services/ExportService.cs : Excel header range must stay (1,1,1,8) when passwords are NOT included (old 8-column layout)"
}
if ($export -notmatch 'ws\.Cell\(row, 3\)\.Value = r\.Password \?\? "";') {
  $errors += "Services/ExportService.cs : Excel password cell must be 'r.Password ?? """"' — a missing password is an empty cell, never a skipped row"
}

# 3. TXT Password line (after Email, always written when included).
if ($export -notmatch 'sw\.WriteLine\(\$"Email Address: \{a\.Email\}"\);[\s\S]*?if \(includePasswords\) sw\.WriteLine\(\$"Password: \{r\.Password \?\? ""\}"\);') {
  $errors += "Services/ExportService.cs : TXT 'Password: {r.Password ?? """"}' line missing right after the Email Address line (gated by includePasswords, always written when included)"
}

# 4. includePasswords threaded as a bool parameter (the §1 trap).
if ($mwcs -notmatch 'private void DoExport\(List<Account> accounts, bool exportText, string folderOverride, bool includePasswords, bool includeTwoFactor = false\)') {
  $errors += "MainWindow.xaml.cs : DoExport must take 'bool includePasswords' as a 4th parameter — the decision must be threaded in, not read from a page control inside DoExport"
}
if ($mwcs -notmatch 'DoExport\(accounts, ExportFormatText\.IsChecked == true, ExportFolderBox\.Text\.Trim\(\), ExportIncludePasswordsCheck\.IsChecked == true, ExportIncludeTwoFactorCheck\.IsChecked == true\)') {
  $errors += "MainWindow.xaml.cs : Export page overload must pass ExportIncludePasswordsCheck.IsChecked == true"
}
if ($mwcs -notmatch 'DoExport\(_accounts\.ToList\(\), DashExportText\.IsChecked == true, DashExportFolder\.Text\.Trim\(\), DashIncludePasswordsCheck\.IsChecked == true, DashIncludeTwoFactorCheck\.IsChecked == true\)') {
  $errors += "MainWindow.xaml.cs : Dashboard must pass DashIncludePasswordsCheck.IsChecked == true (not the Export page checkbox)"
}
if ($mwcs -notmatch 'private void ExportSelectedBtn_Click[\s\S]*?DoExport\(sel\);') {
  $errors += "MainWindow.xaml.cs : Account Manager Export must still go through the 1-arg DoExport (which reads the Export page checkbox)"
}

# 5. Passwords ONLY from CredentialService.Read in DoExport.
if (($mwcs -notmatch 'CredentialService\.Read\(a\.Email\)')) {
  $errors += "MainWindow.xaml.cs : DoExport must read passwords via CredentialService.Read(a.Email) (target OutlookAccountManager:<email>)"
}
if ($export -match 'CredentialService\.(Read|Save|Delete)') {
  $errors += "Services/ExportService.cs : writers must never call CredentialService — the caller reads once and hands over rows"
}
if ($cred -notmatch 'private const string Prefix = "OutlookAccountManager:"') {
  $errors += "Services/CredentialService.cs : target prefix must stay 'OutlookAccountManager:' (proxy targets are separate — never export those)"
}

# 6. No password in the DB.
$accountsTable = $db.Substring($db.IndexOf('CREATE TABLE IF NOT EXISTS Accounts'))
$accountsTable = $accountsTable.Substring(0, $accountsTable.IndexOf(');'))
if ($accountsTable -match '(?m)^\s*Password\s+TEXT' -or $accountsTable -match 'ADD COLUMN Password') {
  $errors += "Services/DatabaseService.cs : Accounts table must have NO Password column (only the HasStoredPassword flag)"
}
if ($accountsTable -notmatch 'HasStoredPassword INTEGER NOT NULL DEFAULT 0') {
  $errors += "Services/DatabaseService.cs : HasStoredPassword flag missing from Accounts table"
}
# (BrowserFillData has a transient in-memory Password for the fill
# engine — explicitly never DB/log — so scope this to the Account
# class, not the whole file.)
$accountClass = $models.Substring($models.IndexOf('public sealed class Account'))
$accountClass = $accountClass.Substring(0, $accountClass.IndexOf("`n}`n"))
if ($accountClass -match 'public string\?? Password \{ get; set; \}') {
  $errors += "Models/Models.cs : Account must have NO string Password property (flag only)"
}

# 7. Missing password: row kept, count reported, value never logged.
if ($mwcs -notmatch 'Exp_MissingPasswordsFmt') {
  $errors += "MainWindow.xaml.cs : missing-password count must reach the status text via Exp_MissingPasswordsFmt"
}
if ($mwcs -notmatch 'without a saved password') {
  $errors += "MainWindow.xaml.cs : Export Completed log must carry the missing-password COUNT ('without a saved password')"
}
$exportLog = [regex]::Match($mwcs, '_logs\.Log\("Export Completed"[^;]*;')
if ($exportLog.Success -and ($exportLog.Value -match 'r\.Password' -or $exportLog.Value -match '\{pwd')) {
  $errors += "MainWindow.xaml.cs : Export Completed log line must never contain a password VALUE (count only)"
}

# 8. Confirm dialog before the write; truthful toast.
if ($mwcs -notmatch 'Msg_ExportPlainPasswordConfirm') {
  $errors += "MainWindow.xaml.cs : plain-password confirm dialog (Msg_ExportPlainPasswordConfirm) missing"
}
if ($mwcs -notmatch 'Title_PlainPasswordExport') {
  $errors += "MainWindow.xaml.cs : plain-password confirm title (Title_PlainPasswordExport) missing"
}
$confirmAt = $mwcs.IndexOf('Msg_ExportPlainPasswordConfirm')
$writeAt = $mwcs.IndexOf('ExportService.ExportTxt(rows, folder, name, includePasswords, includeTwoFactor)')
if ($confirmAt -lt 0 -or $writeAt -lt 0 -or $confirmAt -gt $writeAt) {
  $errors += "MainWindow.xaml.cs : confirm dialog must run BEFORE the file is written (choke point, all three entry points)"
}
if ($mwcs -notmatch 'MessageBoxButton\.YesNo, MessageBoxImage\.Warning\) != MessageBoxResult\.Yes\)\s*\n\s*return;') {
  $errors += "MainWindow.xaml.cs : a non-Yes answer to the plain-password confirm must return without writing anything"
}
if ($mwcs -notmatch 'Msg_ExportDoneWithPasswords') {
  $errors += "MainWindow.xaml.cs : toast must use Msg_ExportDoneWithPasswords when passwords were included (Msg_ExportDone says they were NOT exported in plain text)"
}

# 9. Old .enc checkbox untouched; new checkboxes separate + default CHECKED.
if ($xaml -notmatch 'x:Name="ExportEncryptedCheck" Content="\{DynamicResource Exp_IncludePasswords\}"') {
  $errors += "MainWindow.xaml : old ExportEncryptedCheck (Exp_IncludePasswords, .enc-only) must stay untouched"
}
if ($xaml -match 'x:Name="ExportEncryptedCheck"[^>]*IsChecked="True"') {
  $errors += "MainWindow.xaml : old ExportEncryptedCheck must stay default UNCHECKED"
}
if ($mwcs -notmatch 'ExportEncryptedCheck\.IsChecked == true \|\| _settings\.Current\.AlwaysEncryptedExport') {
  $errors += "MainWindow.xaml.cs : .enc trigger condition must be unchanged (ExportEncryptedCheck OR AlwaysEncryptedExport)"
}
if ($export -notmatch 'public static string ExportEncryptedCredentials\(IEnumerable<\(string Email, string Password\)> creds, string folder, string fileName\)') {
  $errors += "Services/ExportService.cs : ExportEncryptedCredentials signature must be unchanged"
}
foreach ($cb in 'ExportIncludePasswordsCheck', 'DashIncludePasswordsCheck') {
  if ($xaml -notmatch [regex]::Escape("x:Name=`"$cb`"")) {
    $errors += "MainWindow.xaml : new checkbox '$cb' missing"
  }
  if ($xaml -notmatch [regex]::Escape("x:Name=`"$cb`"") + '[^>]*IsChecked="True"') {
    $errors += "MainWindow.xaml : '$cb' must be default CHECKED (IsChecked=""True"")"
  }
}
if ($xaml -notmatch 'x:Name="ExportPasswordWarning"') {
  $errors += "MainWindow.xaml : Export page warning TextBlock (ExportPasswordWarning) missing"
}
if ($xaml -notmatch 'DataTrigger Binding="\{Binding IsChecked, ElementName=ExportIncludePasswordsCheck\}"') {
  $errors += "MainWindow.xaml : Export page warning must show only while ExportIncludePasswordsCheck is checked (DataTrigger)"
}
if ($xaml -notmatch 'DataTrigger Binding="\{Binding IsChecked, ElementName=DashIncludePasswordsCheck\}"') {
  $errors += "MainWindow.xaml : Dashboard warning must show only while DashIncludePasswordsCheck is checked (DataTrigger)"
}

# 10. Preview grid never shows a password.
$preview = $xaml.Substring($xaml.IndexOf('x:Name="ExportPreviewGrid"'))
$preview = $preview.Substring(0, $preview.IndexOf('</DataGrid>'))
if ($preview -match 'Password') {
  $errors += "MainWindow.xaml : ExportPreviewGrid must never show a password column/binding"
}

# 11. New keys in all 4 languages.
foreach ($lang in 'en', 'ur', 'bn', 'es') {
  $dict = Get-Content -Raw (Join-Path $src "Strings/Strings.$lang.xaml")
  foreach ($k in 'Exp_IncludePasswordsPlain', 'Exp_PasswordPlainWarning', 'Msg_ExportPlainPasswordConfirm', 'Title_PlainPasswordExport', 'Exp_MissingPasswordsFmt', 'Msg_ExportDoneWithPasswords') {
    if ($dict -notmatch [regex]::Escape("x:Key=`"$k`"")) { $errors += "Strings.$lang.xaml : new key '$k' missing" }
  }
}

if ($Negative) {
  if ($errors.Count -eq 0) { Write-Host 'check-export-password NEGATIVE TEST FAILED: script passed on the old (no password column / no Credential read / no parameter) pattern'; exit 1 }
  Write-Host "check-export-password negative test OK (script correctly fails on the old pattern: $($errors.Count) error(s))."
  exit 0
}

if ($errors.Count -gt 0) {
  Write-Host "check-export-password FAILED:"; $errors | ForEach-Object { Write-Host "  - $_" }
  exit 1
}
Write-Host "check-export-password OK (ExportRow DTO, Excel Password col 3 / 9 cols / 8 cols when off, TXT Password line after Email, includePasswords threaded as bool through all 3 entry points, CredentialService.Read only in DoExport, no password in DB, missing = empty cell + count in status/log, confirm before write + truthful toast, old .enc checkbox/flow untouched, new checkboxes default CHECKED with warnings, preview clean, 6 keys x 4 languages)."
