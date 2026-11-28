// Built-in blocking code-path test (v0.16, Task 8) — the UA pick +
// build logic in Services/DesktopUserAgent.cs (the REAL file, linked,
// not a copy). Exit 0 = all pass, 1 = any failure. Runs on Linux:
// pure string logic, no WPF / WebView2 needed.
//
// Cases: runtime version wins; installed-Edge version is the second
// source; anything invalid (3 parts, 5 parts, letters, empty, null)
// falls back to the frozen 158 UA — never a broken UA string.
using OutlookAccountManager.Services;

var failures = 0;
void Check(bool ok, string name)
{
    Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
    if (!ok) failures++;
}

const string ua140 = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.3485.66 Safari/537.36 Edg/140.0.3485.66";
const string ua158 = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/158.0.0.0 Safari/537.36 Edg/158.0.0.0";

// 1. Runtime version wins, source named.
var r = DesktopUserAgent.Resolve("140.0.3485.66", "141.0.2345.10");
Check(r.UserAgent == ua140 && r.Version == "140.0.3485.66" && r.Source == "runtime", "1 runtime version wins over installed Edge");

// 2. Installed Edge is the second source when the runtime is missing.
r = DesktopUserAgent.Resolve(null, "141.0.2345.10");
Check(r.Source == "edge" && r.Version == "141.0.2345.10" && r.UserAgent.Contains("Edg/141.0.2345.10"), "2 installed Edge version used when runtime missing");

// 3. A bad runtime version falls through to installed Edge (never a broken UA).
r = DesktopUserAgent.Resolve("140.0.3485", "141.0.2345.10");
Check(r.Source == "edge" && r.Version == "141.0.2345.10", "3 three-part runtime falls through to Edge");

// 4. Both missing/invalid -> frozen 158, source named.
r = DesktopUserAgent.Resolve(null, null);
Check(r.UserAgent == ua158 && r.Version == "158.0.0.0" && r.Source == "frozen", "4 both missing -> frozen 158");
r = DesktopUserAgent.Resolve("abc", "");
Check(r.Source == "frozen" && r.UserAgent == ua158, "5 garbage versions -> frozen 158");

// 6. BuildUserAgent: exact string for a known version.
Check(DesktopUserAgent.BuildUserAgent("140.0.3485.66") == ua140, "6 BuildUserAgent exact string");

// 7. BuildUserAgent: invalid input builds frozen, never the bad version.
Check(DesktopUserAgent.BuildUserAgent("1.2.3") == ua158, "7 BuildUserAgent three-part -> frozen");
Check(DesktopUserAgent.BuildUserAgent("1.2.3.4.5") == ua158, "8 BuildUserAgent five-part -> frozen");
Check(DesktopUserAgent.BuildUserAgent("") == ua158, "9 BuildUserAgent empty -> frozen");

// 10. IsFourPartVersion boundaries.
Check(DesktopUserAgent.IsFourPartVersion("140.0.3485.66"), "10 valid four-part accepted");
Check(!DesktopUserAgent.IsFourPartVersion("140.0.3485"), "11 three-part rejected");
Check(!DesktopUserAgent.IsFourPartVersion("140.0.3485.66.1"), "12 five-part rejected");
Check(!DesktopUserAgent.IsFourPartVersion("140.0.x.66"), "13 letters rejected");
Check(!DesktopUserAgent.IsFourPartVersion(null) && !DesktopUserAgent.IsFourPartVersion("  "), "14 null/blank rejected");

// 15. The UA never claims a version it was not given: Chrome and Edg
// parts are always the SAME version (a mismatch between them is the
// tell the frozen UA used to be).
r = DesktopUserAgent.Resolve("139.0.3400.5", null);
Check(r.UserAgent.Contains("Chrome/139.0.3400.5") && r.UserAgent.Contains("Edg/139.0.3400.5"), "15 Chrome and Edg parts match");

Console.WriteLine(failures == 0 ? "ALL PASS" : $"{failures} FAILURES");
return failures == 0 ? 0 : 1;
