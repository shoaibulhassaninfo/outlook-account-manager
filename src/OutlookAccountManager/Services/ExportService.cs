using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using ClosedXML.Excel;
using OutlookAccountManager.Models;

namespace OutlookAccountManager.Services;

// Exports account info to .xlsx / .txt. Passwords are NEVER exported
// in plain text. An encrypted credential export is available only when
// the user explicitly confirms it, and it is DPAPI-protected (this
// Windows user only) - never a plain-text password file.
public static class ExportService
{
    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Outlook Accounts");

    public static string ExportXlsx(IEnumerable<Account> accounts, string folder, string fileName)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, fileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) ? fileName : fileName + ".xlsx");
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Accounts");
        ws.Cell(1, 1).Value = "Account Name"; ws.Cell(1, 2).Value = "Email Address";
        ws.Cell(1, 3).Value = "Client Name"; ws.Cell(1, 4).Value = "Creation Date";
        ws.Cell(1, 5).Value = "Recovery Email"; ws.Cell(1, 6).Value = "Account Status";
        ws.Cell(1, 7).Value = "Browser Profile"; ws.Cell(1, 8).Value = "Notes";
        ws.Range(1, 1, 1, 8).Style.Font.Bold = true;
        int row = 2;
        foreach (var a in accounts)
        {
            ws.Cell(row, 1).Value = a.AccountName; ws.Cell(row, 2).Value = a.Email;
            ws.Cell(row, 3).Value = a.ClientName; ws.Cell(row, 4).Value = a.CreatedAt.ToString("yyyy-MM-dd");
            ws.Cell(row, 5).Value = a.RecoveryEmail; ws.Cell(row, 6).Value = a.Status.ToString();
            ws.Cell(row, 7).Value = a.BrowserProfile; ws.Cell(row, 8).Value = a.Notes;
            row++;
        }
        ws.Columns().AdjustToContents();
        wb.SaveAs(path);
        return path;
    }

    public static string ExportTxt(IEnumerable<Account> accounts, string folder, string fileName)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, fileName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ? fileName : fileName + ".txt");
        using var sw = new StreamWriter(path, false, Encoding.UTF8);
        foreach (var a in accounts)
        {
            sw.WriteLine($"Account Name: {a.AccountName}");
            sw.WriteLine($"Email Address: {a.Email}");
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
