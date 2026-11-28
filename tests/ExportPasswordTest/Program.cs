// Export-password writer test (v0.16 Task 4). Tests the REAL linked
// ExportService writers — Excel + TXT, include ON/OFF, missing
// password row. Password VALUES here are test-only fixtures, never
// real credentials; nothing is logged or written outside the temp dir.
using ClosedXML.Excel;
using OutlookAccountManager.Models;
using OutlookAccountManager.Services;

var failures = new List<string>();
void Check(bool ok, string name)
{
    Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
    if (!ok) failures.Add(name);
}

var dir = Path.Combine(Path.GetTempPath(), "ExportPasswordTest-" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(dir);

var a = new Account { AccountName = "Alice A", Email = "alice@example.com", ClientName = "Alice", CreatedAt = new DateTime(2026, 11, 28), RecoveryEmail = "rec@example.com", Status = LoginStatus.Active, BrowserProfile = "Default", Notes = "n1" };
var b = new Account { AccountName = "Bob B", Email = "bob@example.com", ClientName = "Bob", CreatedAt = new DateTime(2026, 11, 27), RecoveryEmail = "", Status = LoginStatus.Active, BrowserProfile = "Default", Notes = "" };
var c = new Account { AccountName = "Carol C", Email = "carol@example.com", ClientName = "Carol", CreatedAt = new DateTime(2026, 11, 26), RecoveryEmail = "rec2@example.com", Status = LoginStatus.Active, BrowserProfile = "Default", Notes = "n3" };
var rows = new List<ExportService.ExportRow>
{
    new() { Account = a, Password = "pw-alice-1" },
    new() { Account = b, Password = null },          // missing password
    new() { Account = c, Password = "pw-carol-3" },
};

// --- Excel, includePasswords = true ---
var xlsxOn = ExportService.ExportXlsx(rows, dir, "on", includePasswords: true);
using (var wb = new XLWorkbook(xlsxOn))
{
    var ws = wb.Worksheet("Accounts");
    var headers = Enumerable.Range(1, 9).Select(i => ws.Cell(1, i).GetString()).ToArray();
    Check(headers.SequenceEqual(new[] { "Account Name", "Email Address", "Password", "Client Name", "Creation Date", "Recovery Email", "Account Status", "Browser Profile", "Notes" }),
        "XLSX ON: 9 headers, Password is column 3 (after Email)");
    Check(ws.Cell(1, 1).Style.Font.Bold, "XLSX ON: header row bold");
    Check(ws.Cell(2, 3).GetString() == "pw-alice-1", "XLSX ON: row 1 password in its own cell");
    Check(ws.Cell(3, 3).GetString() == "", "XLSX ON: missing-password row kept, cell empty (not skipped)");
    Check(ws.Cell(3, 1).GetString() == "Bob B" && ws.Cell(3, 4).GetString() == "Bob", "XLSX ON: missing-password row keeps all other columns");
    Check(ws.Cell(4, 3).GetString() == "pw-carol-3", "XLSX ON: row 3 password in its own cell");
    Check(ws.Cell(4, 9).GetString() == "n3", "XLSX ON: Notes still last column (9)");
}

// --- Excel, includePasswords = false (exact old layout) ---
var xlsxOff = ExportService.ExportXlsx(rows, dir, "off", includePasswords: false);
using (var wb = new XLWorkbook(xlsxOff))
{
    var ws = wb.Worksheet("Accounts");
    var headers = Enumerable.Range(1, 8).Select(i => ws.Cell(1, i).GetString()).ToArray();
    Check(headers.SequenceEqual(new[] { "Account Name", "Email Address", "Client Name", "Creation Date", "Recovery Email", "Account Status", "Browser Profile", "Notes" }),
        "XLSX OFF: exact old 8-column layout, no Password header");
    Check(ws.Cell(2, 3).GetString() == "Alice", "XLSX OFF: Client Name back in column 3");
    Check(ws.LastColumnUsed()?.ColumnNumber() == 8, "XLSX OFF: no 9th column");
}

// --- TXT, includePasswords = true ---
var txtOn = ExportService.ExportTxt(rows, dir, "on", includePasswords: true);
var txtOnLines = File.ReadAllLines(txtOn);
Check(txtOnLines.Count(l => l.StartsWith("Password:")) == 3, "TXT ON: one Password line per account block");
Check(txtOnLines[Array.IndexOf(txtOnLines, "Email Address: alice@example.com") + 1] == "Password: pw-alice-1",
    "TXT ON: Password line right after Email line, correct value");
Check(txtOnLines[Array.IndexOf(txtOnLines, "Email Address: bob@example.com") + 1] == "Password: ",
    "TXT ON: missing-password block still has an empty Password line (\"Password: \")");
Check(txtOnLines.Count(l => l == new string('-', 40)) == 3, "TXT ON: separator shape unchanged (3 blocks)");

// --- TXT, includePasswords = false ---
var txtOff = ExportService.ExportTxt(rows, dir, "off", includePasswords: false);
var txtOffLines = File.ReadAllLines(txtOff);
Check(!txtOffLines.Any(l => l.StartsWith("Password:")), "TXT OFF: no Password line anywhere");
Check(txtOffLines.Count(l => l == new string('-', 40)) == 3, "TXT OFF: 3 blocks, old shape");

Directory.Delete(dir, recursive: true);

if (failures.Count > 0)
{
    Console.WriteLine($"ExportPasswordTest FAILED: {failures.Count} case(s)");
    return 1;
}
Console.WriteLine("ExportPasswordTest: all cases PASS");
return 0;
