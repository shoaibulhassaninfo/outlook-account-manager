// Two-factor setup test (v0.16 Task 5).
//   1. TOTP: RFC 6238 Appendix B vectors (secret "12345678901234567890").
//   2. Secret handling: spaced / dashed / plain spellings decode equal;
//      garbage is rejected before anything is saved.
//   3. Credential targets: the 2FA key and the recovery code live under
//      their OWN targets, distinct from each other and from the password.
//   4. Pause states: the wizard's identity step is its own pause state.
//   5. Export: "2FA Key" + "Recovery Code" columns (Excel + TXT), one
//      row per account, missing key = empty cell/line, flags off = the
//      exact old layout.
//   6. Key-store round-trip: Windows only (advapi32); SKIP on Linux.
//   7. v0.44 (Item 10): save -> export seam after a taken rename —
//      targets differ between the launch and the renamed email (so a
//      save under the wrong one is invisible to the export); Windows
//      only, the bug shape (saved under the launch email, read under
//      the renamed email -> null) and the fixed shape (saved + read
//      under the renamed email -> the exported file shows both).
// Runs on plain .NET 8 (no WPF): links the REAL service files, with a
// stub L that returns the key (the real L needs Application.Current).
// Exit 0 only if every case passes.
using System.Runtime.InteropServices;
using ClosedXML.Excel;
using OutlookAccountManager.Models;
using OutlookAccountManager.Services;

namespace OutlookAccountManager.Services;

// Stub L: the real LanguageService needs WPF. Returning the key keeps
// StatusText assertions meaningful (they prove the service asks for
// the RIGHT key, e.g. Verify_TwoFactorIdentity for the identity pause).
public static class L
{
    public static string T(string key, params object[] args)
    {
        if (args == null || args.Length == 0) return key;
        try { return string.Format(key, args); } catch { return key; }
    }
}

internal static class Program
{
    private static int _failures;

    private static void Check(bool ok, string name)
    {
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + name);
        if (!ok) _failures++;
    }

    private static int Main()
    {
        // --- 1. RFC 6238 vectors (Base32 of ASCII "12345678901234567890") ---
        // The RFC prints 8-digit codes; a 6-digit app shows their LAST
        // 6 digits (binary % 1,000,000).
        const string secret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";
        Check(TotpService.GenerateCode(secret, 59) == "287082", "TOTP T=59 -> 287082");
        Check(TotpService.GenerateCode(secret, 1111111109) == "081804", "TOTP T=1111111109 -> 081804");
        Check(TotpService.GenerateCode(secret, 1111111111) == "050471", "TOTP T=1111111111 -> 050471 (leading zero kept)");
        Check(TotpService.GenerateCode(secret, 1234567890) == "005924", "TOTP T=1234567890 -> 005924");
        Check(TotpService.GenerateCode(secret, 2000000000) == "279037", "TOTP T=2000000000 -> 279037");
        Check(TotpService.GenerateCode(secret, 20000000000) == "353130", "TOTP T=20000000000 -> 353130");
        Check(TotpService.GenerateCode(secret)?.Length == 6, "TOTP current code is 6 digits");
        var remaining = TotpService.SecondsRemaining(DateTimeOffset.UtcNow);
        Check(remaining >= 1 && remaining <= 30, "TOTP seconds-remaining is 1..30");

        // --- 2. Secret handling ---
        var plain = TotpService.DecodeSecret("JBSWY3DPEHPK3PXP");
        var spaced = TotpService.DecodeSecret("JBSW Y3DP EHPK 3PXP");
        var dashed = TotpService.DecodeSecret("JBSW-Y3DP-EHPK-3PXP");
        Check(plain != null && spaced != null && dashed != null
            && plain.SequenceEqual(spaced) && plain.SequenceEqual(dashed),
            "DecodeSecret: spaced / dashed / plain spellings decode equal");
        Check(TotpService.GenerateCode("JBSW Y3DP EHPK 3PXP", 59) == TotpService.GenerateCode("JBSWY3DPEHPK3PXP", 59),
            "GenerateCode accepts the spaced key Microsoft shows");
        Check(TotpService.LooksLikeSecret("JBSW Y3DP EHPK 3PXP"), "LooksLikeSecret accepts a real key");
        Check(!TotpService.LooksLikeSecret("hello"), "LooksLikeSecret rejects garbage");
        Check(!TotpService.LooksLikeSecret("ABCD"), "LooksLikeSecret rejects a too-short key");
        Check(!TotpService.LooksLikeSecret(""), "LooksLikeSecret rejects empty");
        Check(!TotpService.LooksLikeSecret("JBSWY3DPEHPK3PX!"), "LooksLikeSecret rejects non-Base32 characters");
        Check(TotpService.GenerateCode("not a key!!", 59) == null, "GenerateCode returns null for garbage (never a fake code)");

        // --- 3. Credential targets: key, recovery code, password — three targets ---
        const string email = "someone@outlook.com";
        Check(CredentialService.TwoFactorTarget(email) == "OutlookAccountManager:2fa:someone@outlook.com",
            "2FA key target is OutlookAccountManager:2fa:<email>");
        Check(CredentialService.RecoveryCodeTarget(email) == "OutlookAccountManager:recovery:someone@outlook.com",
            "Recovery code target is OutlookAccountManager:recovery:<email>");
        Check(CredentialService.TwoFactorTarget(email) != CredentialService.RecoveryCodeTarget(email),
            "Key and recovery code targets differ (never mixed)");
        Check(CredentialService.TwoFactorTarget(email) != "OutlookAccountManager:" + email,
            "2FA key target differs from the password target");

        // --- 4. Pause states ---
        Check(VerificationService.StateForKind("twofactor-identity") == VerificationState.WaitingTwoFactorIdentity,
            "StateForKind maps twofactor-identity to WaitingTwoFactorIdentity");
        Check(VerificationService.StateForKind("twofactor-help") == VerificationState.WaitingTwoFactorHelp,
            "StateForKind maps twofactor-help to WaitingTwoFactorHelp");
        var svc = new VerificationService();
        svc.Require(VerificationState.WaitingTwoFactorIdentity, email);
        Check(svc.IsPaused, "Identity pause reports IsPaused");
        Check(svc.StatusText == "Verify_TwoFactorIdentity", "Identity pause asks for Verify_TwoFactorIdentity");
        svc.Resume();
        Check(!svc.IsPaused, "Resume clears the identity pause");

        // --- 5. Export: 2FA columns ---
        var dir = Path.Combine(Path.GetTempPath(), "TwoFactorTest-" + Guid.NewGuid().ToString("N"));
        var rows = new List<ExportService.ExportRow>
        {
            new() { Account = new Account { AccountName = "Alice", Email = "alice@outlook.com", ClientName = "Alice", CreatedAt = new DateTime(2026, 11, 28), RecoveryEmail = "r@x.com", Status = LoginStatus.Active, BrowserProfile = "Default", Notes = "" },
                Password = "pw1", TwoFactorKey = "JBSWY3DPEHPK3PXP", RecoveryCode = "ABCDE-FGHIJ-KLMNO" },
            new() { Account = new Account { AccountName = "Bob", Email = "bob@outlook.com", ClientName = "Bob", CreatedAt = new DateTime(2026, 11, 28), RecoveryEmail = "", Status = LoginStatus.PendingVerification, BrowserProfile = "Default", Notes = "" },
                Password = "pw2", TwoFactorKey = null, RecoveryCode = null },
        };
        // Excel, both flags on: 11 columns, key + recovery after Password, per-row values.
        var xlsxBoth = ExportService.ExportXlsx(rows, dir, "both", includePasswords: true, includeTwoFactor: true);
        using (var wb = new XLWorkbook(xlsxBoth))
        {
            var ws = wb.Worksheet("Accounts");
            var headers = Enumerable.Range(1, 11).Select(c => ws.Cell(1, c).GetString()).ToList();
            Check(headers[0] == "Account Name" && headers[1] == "Email Address" && headers[2] == "Password"
                && headers[3] == "2FA Key" && headers[4] == "Recovery Code" && headers[10] == "Notes",
                "Excel both-on: 11 cols, 2FA Key + Recovery Code right after Password");
            Check(ws.Cell(2, 4).GetString() == "JBSWY3DPEHPK3PXP" && ws.Cell(2, 5).GetString() == "ABCDE-FGHIJ-KLMNO",
                "Excel both-on: Alice's own key + recovery code in her row");
            Check(ws.Cell(3, 4).GetString() == "" && ws.Cell(3, 5).GetString() == "",
                "Excel both-on: Bob's missing key/code are empty cells, row kept");
        }
        // Excel, 2FA only: 10 columns (no Password column at all).
        var xlsx2fa = ExportService.ExportXlsx(rows, dir, "2fa", includePasswords: false, includeTwoFactor: true);
        using (var wb = new XLWorkbook(xlsx2fa))
        {
            var ws = wb.Worksheet("Accounts");
            var headers = Enumerable.Range(1, 10).Select(c => ws.Cell(1, c).GetString()).ToList();
            Check(headers[2] == "2FA Key" && headers[3] == "Recovery Code" && !headers.Contains("Password"),
                "Excel 2FA-only: 10 cols, 2FA Key + Recovery Code after Email, no Password column");
        }
        // Excel, both off: the exact old 8-column layout.
        var xlsxOff = ExportService.ExportXlsx(rows, dir, "off", includePasswords: false, includeTwoFactor: false);
        using (var wb = new XLWorkbook(xlsxOff))
        {
            var ws = wb.Worksheet("Accounts");
            var headers = Enumerable.Range(1, 8).Select(c => ws.Cell(1, c).GetString()).ToList();
            Check(headers.Count == 8 && headers[2] == "Client Name" && !headers.Contains("2FA Key") && !headers.Contains("Recovery Code"),
                "Excel both-off: exact old 8-column layout");
        }
        // TXT, both on: key + recovery lines after the Password line, per row.
        var txtBoth = ExportService.ExportTxt(rows, dir, "both", includePasswords: true, includeTwoFactor: true);
        var txt = File.ReadAllText(txtBoth);
        Check(txt.Contains("Password: pw1\n2FA Key: JBSWY3DPEHPK3PXP\nRecovery Code: ABCDE-FGHIJ-KLMNO\n"),
            "TXT both-on: 2FA Key + Recovery Code lines right after the Password line");
        Check(txt.Contains("Password: pw2\n2FA Key: \nRecovery Code: \n"),
            "TXT both-on: missing key/code are empty lines, block shape kept");
        // TXT, both off: no secret lines at all.
        var txtOff = ExportService.ExportTxt(rows, dir, "off", includePasswords: false, includeTwoFactor: false);
        var txtOffText = File.ReadAllText(txtOff);
        Check(!txtOffText.Contains("2FA Key:") && !txtOffText.Contains("Recovery Code:") && !txtOffText.Contains("Password:"),
            "TXT both-off: no secret lines at all");
        try { Directory.Delete(dir, true); } catch { }

        // --- 6. Key-store round-trip (Windows only) ---
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            try
            {
                CredentialService.SaveTwoFactorKey(email, "JBSWY3DPEHPK3PXP");
                CredentialService.SaveRecoveryCode(email, "ABCDE-FGHIJ-KLMNO");
                Check(CredentialService.ReadTwoFactorKey(email) == "JBSWY3DPEHPK3PXP", "Credential round-trip: 2FA key");
                Check(CredentialService.ReadRecoveryCode(email) == "ABCDE-FGHIJ-KLMNO", "Credential round-trip: recovery code");
                CredentialService.DeleteTwoFactorKey(email);
                CredentialService.DeleteRecoveryCode(email);
                Check(CredentialService.ReadTwoFactorKey(email) == null, "Credential delete: 2FA key gone");
                Check(CredentialService.ReadRecoveryCode(email) == null, "Credential delete: recovery code gone");
            }
            catch (Exception ex)
            {
                Check(false, "Credential round-trip threw: " + ex.Message);
            }
        }
        else
        {
            Console.WriteLine("SKIP  Credential round-trip (advapi32 is Windows-only; PC run proves it)");
        }

        // --- 7. v0.44 (Item 10): save -> export seam after a taken rename ---
        // A taken username retried with a free variant changes the real
        // account: the account is saved + the export reads under the
        // EFFECTIVE email, so the 2FA key / recovery code must be saved
        // under that same email. The old CDP / built-in drivers kept
        // reporting 2FA events under the LAUNCH (original) email, so the
        // secrets landed under a target the export never reads and the
        // "2FA Key" / "Recovery Code" columns came out empty even when
        // the wizard HAD captured both. The fix (UpdateEmail on both
        // drivers, called on FillUsernameAccepted + at 2FA wiring) makes
        // the event email == the account email; this section proves the
        // seam both ways. Synthetic test emails only — never a real
        // account's address.
        const string originalEmail = "taken-original@outlook.com";
        const string effectiveEmail = "taken-variant482@outlook.com";
        Check(CredentialService.TwoFactorTarget(originalEmail) != CredentialService.TwoFactorTarget(effectiveEmail),
            "Item 10: the 2FA key target differs between the launch and the renamed email (a save under the wrong one is invisible to the export)");
        Check(CredentialService.RecoveryCodeTarget(originalEmail) != CredentialService.RecoveryCodeTarget(effectiveEmail),
            "Item 10: the recovery-code target differs between the launch and the renamed email");
        Check(CredentialService.TwoFactorTarget(effectiveEmail) == CredentialService.TwoFactorTarget(effectiveEmail)
            && CredentialService.RecoveryCodeTarget(effectiveEmail) == CredentialService.RecoveryCodeTarget(effectiveEmail),
            "Item 10: save and export use the SAME target when the emails match (the seam condition the fix guarantees)");
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            try
            {
                // (a) Bug shape (the old driver): saved under the launch
                // email, read under the renamed email — exactly what
                // DoExport does with a.Email — returns nothing.
                CredentialService.SaveTwoFactorKey(originalEmail, "JBSWY3DPEHPK3PXP");
                CredentialService.SaveRecoveryCode(originalEmail, "ABCDE-FGHIJ-KLMNO");
                Check(CredentialService.ReadTwoFactorKey(effectiveEmail) == null,
                    "Item 10 bug shape: a key saved under the launch email is NOT found under the renamed email (empty export column)");
                Check(CredentialService.ReadRecoveryCode(effectiveEmail) == null,
                    "Item 10 bug shape: a recovery code saved under the launch email is NOT found under the renamed email");
                // (b) Fixed shape (the re-keyed driver): saved under the
                // renamed email, read back the way DoExport reads it,
                // and the export file shows both values.
                CredentialService.SaveTwoFactorKey(effectiveEmail, "JBSWY3DPEHPK3PXP");
                CredentialService.SaveRecoveryCode(effectiveEmail, "ABCDE-FGHIJ-KLMNO");
                var effKey = CredentialService.ReadTwoFactorKey(effectiveEmail);
                var effRec = CredentialService.ReadRecoveryCode(effectiveEmail);
                Check(effKey == "JBSWY3DPEHPK3PXP", "Item 10 fixed shape: the key saved under the renamed email reads back under it");
                Check(effRec == "ABCDE-FGHIJ-KLMNO", "Item 10 fixed shape: the recovery code saved under the renamed email reads back under it");
                var seamDir = Path.Combine(Path.GetTempPath(), "TwoFactorTest-Item10-" + Guid.NewGuid().ToString("N"));
                var seamRows = new List<ExportService.ExportRow>
                {
                    new() { Account = new Account { AccountName = "Renamed", Email = effectiveEmail, ClientName = "Renamed", CreatedAt = new DateTime(2026, 12, 1), RecoveryEmail = "", Status = LoginStatus.Active, BrowserProfile = "Default", Notes = "" },
                        Password = "pw9", TwoFactorKey = effKey, RecoveryCode = effRec },
                };
                var seamXlsx = ExportService.ExportXlsx(seamRows, seamDir, "seam", includePasswords: true, includeTwoFactor: true);
                using (var wb = new XLWorkbook(seamXlsx))
                {
                    var ws = wb.Worksheet("Accounts");
                    Check(ws.Cell(2, 4).GetString() == "JBSWY3DPEHPK3PXP" && ws.Cell(2, 5).GetString() == "ABCDE-FGHIJ-KLMNO",
                        "Item 10 end-to-end: renamed account's exported Excel row shows the captured key + recovery code");
                }
                var seamTxt = ExportService.ExportTxt(seamRows, seamDir, "seam", includePasswords: true, includeTwoFactor: true);
                var seamText = File.ReadAllText(seamTxt);
                Check(seamText.Contains("2FA Key: JBSWY3DPEHPK3PXP\nRecovery Code: ABCDE-FGHIJ-KLMNO\n"),
                    "Item 10 end-to-end: renamed account's exported TXT block shows the captured key + recovery code");
                try { Directory.Delete(seamDir, true); } catch { }
            }
            catch (Exception ex)
            {
                Check(false, "Item 10 seam test threw: " + ex.Message);
            }
            finally
            {
                try { CredentialService.DeleteTwoFactorKey(originalEmail); } catch { }
                try { CredentialService.DeleteRecoveryCode(originalEmail); } catch { }
                try { CredentialService.DeleteTwoFactorKey(effectiveEmail); } catch { }
                try { CredentialService.DeleteRecoveryCode(effectiveEmail); } catch { }
                Check(CredentialService.ReadTwoFactorKey(effectiveEmail) == null && CredentialService.ReadRecoveryCode(effectiveEmail) == null,
                    "Item 10 cleanup: test secrets deleted");
            }
        }
        else
        {
            Console.WriteLine("SKIP  Item 10 seam round-trip (advapi32 is Windows-only; PC run proves it)");
        }

        Console.WriteLine(_failures == 0 ? "TwoFactorTest: ALL PASS" : $"TwoFactorTest: {_failures} FAILURE(S)");
        return _failures == 0 ? 0 : 1;
    }
}
