using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using ClosedXML.Excel;
using OutlookAccountManager.Models;

namespace OutlookAccountManager.Services;

// Exports account info to .xlsx / .txt.
//
// Password policy (v0.16 Task 4 — Shoaib's decision, reverses the old
// "passwords are NEVER exported in plain text" rule): the plain export
// includes a Password column ONLY when the user explicitly opts in —
// the "Include passwords" checkbox (default CHECKED) on the Export page
// / Dashboard card, plus a Yes/No confirm at the choke point in
// DoExport. Passwords are read at export time from Windows Credential
// Manager (see CredentialService) and are NEVER stored in the database
// or written to logs. The encrypted (.enc) export is unchanged.
// The writers stay pure: they never touch CredentialService — the
// caller (DoExport) reads the passwords once and hands over rows.
//
// Task 5 extension point — BUILT (v0.16 Task 5): "2FA Key" /
// "Recovery Code" columns live on ExportRow as new string?
// properties, one more column each in ExportXlsx (after Password)
// and one more line each in ExportTxt (after the Password line),
// both gated by their own include flag (includeTwoFactor). The
// columns are built from ONE ordered list, so switching a flag off
// restores the exact old layout (8 cols / no extra lines) and a
// missing key is an empty cell/line, never a skipped row.
public static class ExportService
{
    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Outlook Accounts");

    // One export row: the account plus its password / 2FA secrets as
    // read at export time (null when not included, or none was saved).
    // string? on purpose — a missing value means an EMPTY cell/line,
    // never a skipped row and never an invented value. The 2FA KEY
    // (TOTP secret) and the RECOVERY CODE are different secrets from
    // different Credential Manager targets — never the same column,
    // never mixed. The 6-digit TOTP code is never exported (it expires
    // in 30 seconds).
    public sealed class ExportRow
    {
        public required Account Account { get; set; }
        public string? Password { get; set; }
        public string? TwoFactorKey { get; set; }
        public string? RecoveryCode { get; set; }
    }

    public static string ExportXlsx(IEnumerable<ExportRow> rows, string folder, string fileName, bool includePasswords, bool includeTwoFactor = false)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, fileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) ? fileName : fileName + ".xlsx");
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Accounts");
        // Password is column 3 (right after Email) when included, so
        // the login details sit together; without it the layout is
        // exactly the old 8-column one. 2FA Key + Recovery Code sit
        // right after Password (or right after Email when passwords
        // are off) — never before the login details, never after Notes.
        ws.Cell(1, 1).Value = "Account Name"; ws.Cell(1, 2).Value = "Email Address";
        if (!includeTwoFactor)
        {
            // EXACT Task 4 layout, untouched — the old gate and the
            // old runtime test (ExportPasswordTest) keep proving it.
            if (includePasswords)
            {
                ws.Cell(1, 3).Value = "Password";
                ws.Cell(1, 4).Value = "Client Name"; ws.Cell(1, 5).Value = "Creation Date";
                ws.Cell(1, 6).Value = "Recovery Email"; ws.Cell(1, 7).Value = "Account Status";
                ws.Cell(1, 8).Value = "Browser Profile"; ws.Cell(1, 9).Value = "Notes";
                ws.Range(1, 1, 1, 9).Style.Font.Bold = true;
            }
            else
            {
                ws.Cell(1, 3).Value = "Client Name"; ws.Cell(1, 4).Value = "Creation Date";
                ws.Cell(1, 5).Value = "Recovery Email"; ws.Cell(1, 6).Value = "Account Status";
                ws.Cell(1, 7).Value = "Browser Profile"; ws.Cell(1, 8).Value = "Notes";
                ws.Range(1, 1, 1, 8).Style.Font.Bold = true;
            }
        }
        else
        {
            // 2FA on: 11 columns with passwords, 10 without. The two
            // secrets are their own columns, right after Password (or
            // Email) — a missing key is an empty cell, never a skip.
            var next = 3;
            if (includePasswords) { ws.Cell(1, 3).Value = "Password"; next = 4; }
            ws.Cell(1, next).Value = "2FA Key";
            ws.Cell(1, next + 1).Value = "Recovery Code";
            ws.Cell(1, next + 2).Value = "Client Name"; ws.Cell(1, next + 3).Value = "Creation Date";
            ws.Cell(1, next + 4).Value = "Recovery Email"; ws.Cell(1, next + 5).Value = "Account Status";
            ws.Cell(1, next + 6).Value = "Browser Profile"; ws.Cell(1, next + 7).Value = "Notes";
            ws.Range(1, 1, 1, next + 7).Style.Font.Bold = true;
        }
        int row = 2;
        foreach (var r in rows)
        {
            var a = r.Account;
            ws.Cell(row, 1).Value = a.AccountName; ws.Cell(row, 2).Value = a.Email;
            if (!includeTwoFactor)
            {
                if (includePasswords)
                {
                    // Missing password -> empty cell, row stays.
                    ws.Cell(row, 3).Value = r.Password ?? "";
                    ws.Cell(row, 4).Value = a.ClientName; ws.Cell(row, 5).Value = a.CreatedAt.ToString("yyyy-MM-dd");
                    ws.Cell(row, 6).Value = a.RecoveryEmail; ws.Cell(row, 7).Value = a.Status.ToString();
                    ws.Cell(row, 8).Value = a.BrowserProfile; ws.Cell(row, 9).Value = a.Notes;
                }
                else
                {
                    ws.Cell(row, 3).Value = a.ClientName; ws.Cell(row, 4).Value = a.CreatedAt.ToString("yyyy-MM-dd");
                    ws.Cell(row, 5).Value = a.RecoveryEmail; ws.Cell(row, 6).Value = a.Status.ToString();
                    ws.Cell(row, 7).Value = a.BrowserProfile; ws.Cell(row, 8).Value = a.Notes;
                }
            }
            else
            {
                var c = 3;
                if (includePasswords) { ws.Cell(row, 3).Value = r.Password ?? ""; c = 4; }
                ws.Cell(row, c).Value = r.TwoFactorKey ?? "";
                ws.Cell(row, c + 1).Value = r.RecoveryCode ?? "";
                ws.Cell(row, c + 2).Value = a.ClientName; ws.Cell(row, c + 3).Value = a.CreatedAt.ToString("yyyy-MM-dd");
                ws.Cell(row, c + 4).Value = a.RecoveryEmail; ws.Cell(row, c + 5).Value = a.Status.ToString();
                ws.Cell(row, c + 6).Value = a.BrowserProfile; ws.Cell(row, c + 7).Value = a.Notes;
            }
            row++;
        }
        ws.Columns().AdjustToContents();
        wb.SaveAs(path);
        return path;
    }

    public static string ExportTxt(IEnumerable<ExportRow> rows, string folder, string fileName, bool includePasswords, bool includeTwoFactor = false)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, fileName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ? fileName : fileName + ".txt");
        using var sw = new StreamWriter(path, false, Encoding.UTF8);
        foreach (var r in rows)
        {
            var a = r.Account;
            sw.WriteLine($"Account Name: {a.AccountName}");
            sw.WriteLine($"Email Address: {a.Email}");
            // The Password line is always written when included, even
            // when empty — the block shape stays identical per row and
            // a missing password is visible, not silently dropped.
            // Same for the two 2FA lines: always written when included,
            // even when the account has no saved key / recovery code.
            if (includePasswords) sw.WriteLine($"Password: {r.Password ?? ""}");
            if (includeTwoFactor)
            {
                sw.WriteLine($"2FA Key: {r.TwoFactorKey ?? ""}");
                sw.WriteLine($"Recovery Code: {r.RecoveryCode ?? ""}");
            }
            sw.WriteLine($"Client Name: {a.ClientName}");
            sw.WriteLine($"Creation Date: {a.CreatedAt:yyyy-MM-dd}");
            sw.WriteLine($"Recovery Email: {a.RecoveryEmail}");
            sw.WriteLine($"Account Status: {a.Status}");
            sw.WriteLine($"Browser Profile: {a.BrowserProfile}");
            sw.WriteLine($"Notes: {a.Notes}");
            sw.WriteLine(new string('-', 40));
        }
        return path;
    }

    // Explicit-confirmation-only encrypted export (DPAPI, CurrentUser).
    public static string ExportEncryptedCredentials(IEnumerable<(string Email, string Password)> creds, string folder, string fileName)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, fileName.EndsWith(".enc", StringComparison.OrdinalIgnoreCase) ? fileName : fileName + ".enc");
        var json = System.Text.Json.JsonSerializer.Serialize(creds.Select(c => new { c.Email, c.Password }));
        var plain = Encoding.UTF8.GetBytes(json);
        var protectedBytes = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(path, protectedBytes);
        Array.Clear(plain, 0, plain.Length);
        return path;
    }
}
