// Updater end-to-end smoke test (v0.15 Task 11). Exercises the REAL
// UpdateService (linked, not copied) against the LIVE GitHub release —
// no WPF app, so it runs on Linux.
// Usage: UpdaterSmoke [envProxyArg] [envProxyUser] [envProxyPass]
//   The three args are the sandbox/CI egress proxy (from HTTPS_PROXY),
//   passed through ONLY so this test can reach the internet here:
//   this Linux sandbox blocks dotnet's DIRECT TCP entirely (even
//   loopback — "Other TCP connections is turned off"), so the direct
//   path cannot be live-tested here. A probe at startup detects that
//   (direct fails while the proxy check succeeds) and the direct tests
//   then SKIP instead of failing; the direct path is proven by
//   check-updater.ps1 (static rules) and must be proven live on
//   Shoaib's PC, where direct GitHub works.
//   On a machine WITH direct egress, pass no args and every test runs
//   for real, including the dead-proxy -> direct fallback.
// NOTE (by design, not a bug): the check fetches SHA256SUMS only when
// an update IS available (Available=true). On this box AppVersion is
// 0.17 and the latest release is 0.16, so no hash is fetched — the
// download tests then use the verified 0.14 fallback hash below.
// (Per-release note: the "latest is ..." expectations below pin the
// LIVE latest release — bump them every version, like VERSION.)
// Exit code 0 = every test passed (skips do not fail), 1 = any failure.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using OutlookAccountManager.Services;

var failures = 0;
var skips = 0;
void Check(bool ok, string name, string detail = "")
{
    Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (detail == "" ? "" : " — " + detail));
    if (!ok) failures++;
}
void Skip(string name, string detail = "")
{
    Console.WriteLine("SKIP " + name + (detail == "" ? "" : " — " + detail));
    skips++;
}
// Full exception chain (type + message + inner) — the one-line Message
// hides the real cause (e.g. which proxy/host failed, SSL vs refused).
string Full(Exception ex)
{
    var parts = new List<string>();
    for (var e = ex; e != null; e = e.InnerException)
        parts.Add(e.GetType().Name + ": " + e.Message);
    return string.Join(" <= ", parts);
}

var envProxyArg = args.Length > 0 ? args[0] : "";
var envProxyUser = args.Length > 1 ? args[1] : "";
var envProxyPass = args.Length > 2 ? args[2] : "";
var hasEnvProxy = !string.IsNullOrWhiteSpace(envProxyArg);
var svc = new UpdateService();

// Files this run creates in %TEMP% (the downloader writes there).
// Deleted at the end, so the test never leaves installers behind.
var tempBefore = Directory.EnumerateFiles(Path.GetTempPath(), "OutlookAccountManager-Setup-*.exe")
    .Concat(Directory.EnumerateFiles(Path.GetTempPath(), "OutlookAccountManager-Extension-*.crx"))
    .ToHashSet(StringComparer.OrdinalIgnoreCase);

// Fallback release data (verified against the live GitHub API
// 2026-11-28: tag 0.14, exe 71,354,155 bytes, SHA256SUMS.txt content
// "830e75fa...  OutlookAccountManager-Setup-0.14.exe"). Used when the
// live check finds no update (so no hash is fetched — see the NOTE
// above) or the live check itself fails.
const string fallbackExeUrl = "https://github.com/shoaibulhassaninfo/outlook-account-manager/releases/download/0.14/OutlookAccountManager-Setup-0.14.exe";
const string fallbackExeSha = "830e75faa23a38a74c64373ef826490ce94439a887adada460de942344a6444c";
const string fallbackExeName = "OutlookAccountManager-Setup-0.14.exe";
string exeUrl = fallbackExeUrl, exeSha = fallbackExeSha, exeName = fallbackExeName;

// Probe: can dotnet reach GitHub DIRECT (no proxy)? Any HTTP response
// counts as reachable — GitHub answers 403 without a User-Agent, which
// still proves the TCP+TLS path works. An exception means direct egress
// is blocked in this environment.
bool probeOk = false;
try
{
    using var probe = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(15) };
    using var r = await probe.GetAsync("https://api.github.com/repos/shoaibulhassaninfo/outlook-account-manager/releases/latest");
    probeOk = true;
    Console.WriteLine("probe: direct egress works (HTTP " + (int)r.StatusCode + ")");
}
catch (Exception ex) { Console.WriteLine("probe: direct egress FAILED — " + Full(ex)); }

UpdateInfo? checkInfo = null;
bool envCheckOk = false;

// 1. Check via the environment egress proxy (auth REQUIRED — a proxy
//    without WebProxy.Credentials would 407). This is the live check
//    test that CAN run in this sandbox.
if (hasEnvProxy)
{
    try
    {
        checkInfo = await svc.CheckForUpdateAsync(envProxyArg, envProxyUser, envProxyPass);
        envCheckOk = true;
        Check(checkInfo.LatestVersion == "0.16", "check/env-proxy: latest is 0.16", "got " + checkInfo.LatestVersion);
        Check(!checkInfo.Available, "check/env-proxy: no update for 0.17", "Available=" + checkInfo.Available);
        Check(checkInfo.DownloadUrl != null && checkInfo.DownloadUrl.EndsWith("OutlookAccountManager-Setup-0.16.exe", StringComparison.OrdinalIgnoreCase),
            "check/env-proxy: installer URL found", checkInfo.DownloadUrl ?? "null");
        // Hash is fetched only when an update is available (by design):
        // here Available=false, so no hash is expected.
        Check(!checkInfo.Available ? checkInfo.Sha256 == null : (checkInfo.Sha256?.Length == 64),
            "check/env-proxy: hash fetched only when an update is available", "Available=" + checkInfo.Available + " Sha256=" + (checkInfo.Sha256 ?? "null"));
    }
    catch (Exception ex) { Check(false, "check/env-proxy", Full(ex)); }
}

// Direct egress is "blocked here" when the probe failed but the proxy
// check succeeded — the network works, only direct is unavailable.
// Direct-dependent tests SKIP on it (they cannot run here); if the
// proxy check ALSO failed, direct tests run and fail honestly.
var directBlocked = !probeOk && envCheckOk;
if (directBlocked) Console.WriteLine("NOTE: direct egress is blocked here (probe failed, proxy check passed) — direct tests will SKIP.");

// 2. Check, direct, against the LIVE GitHub API.
try
{
    checkInfo = await svc.CheckForUpdateAsync();
    Check(checkInfo.LatestVersion == "0.16", "check/direct: latest is 0.16", "got " + checkInfo.LatestVersion);
    Check(!checkInfo.Available, "check/direct: no update for 0.17", "Available=" + checkInfo.Available);
    Check(checkInfo.DownloadUrl != null && checkInfo.DownloadUrl.EndsWith("OutlookAccountManager-Setup-0.16.exe", StringComparison.OrdinalIgnoreCase),
        "check/direct: installer URL found", checkInfo.DownloadUrl ?? "null");
    Check(!checkInfo.Available ? checkInfo.Sha256 == null : (checkInfo.Sha256?.Length == 64),
        "check/direct: hash fetched only when an update is available", "Available=" + checkInfo.Available + " Sha256=" + (checkInfo.Sha256 ?? "null"));
}
catch (Exception ex)
{
    if (directBlocked) Skip("check/direct", "direct egress blocked here — direct check is PC-only");
    else Check(false, "check/direct", Full(ex));
}

if (checkInfo?.DownloadUrl != null && !string.IsNullOrEmpty(checkInfo.Sha256) && !string.IsNullOrEmpty(checkInfo.FileName))
{
    exeUrl = checkInfo.DownloadUrl; exeSha = checkInfo.Sha256; exeName = checkInfo.FileName;
}
else if (checkInfo != null)
{
    Console.WriteLine("NOTE: live check found no update, so no hash was fetched — download tests use the verified 0.14 fallback hash.");
}

// 3. Check via a DEAD proxy (nothing listens on 127.0.0.1:9) — the
//    v0.15 Task 11 fix: the check must fall back direct, not die.
//    (In this sandbox direct is blocked, so this SKIPs here; on a
//    machine with direct egress it must PASS.)
try
{
    var info = await svc.CheckForUpdateAsync("http://127.0.0.1:9");
    Check(info.LatestVersion == "0.16", "check/dead-proxy: falls back direct", "got " + info.LatestVersion);
}
catch (Exception ex)
{
    if (directBlocked) Skip("check/dead-proxy", "direct fallback blocked here — fallback structure is gate-covered (check-updater.ps1 Rule 10)");
    else Check(false, "check/dead-proxy", Full(ex));
}

// 4. Download the REAL installer — bytes + SHA256 verified by the
//    service, then re-verified independently here. Via the env proxy
//    when present, else direct.
{
    var logLines = new List<string>();
    try
    {
        var info = new UpdateInfo { DownloadUrl = exeUrl, FileName = exeName, Sha256 = exeSha, LatestVersion = "0.14" };
        var path = await svc.DownloadUpdateAsync(info, null,
            hasEnvProxy ? envProxyArg : null, CancellationToken.None, m => logLines.Add(m),
            hasEnvProxy ? envProxyUser : null, hasEnvProxy ? envProxyPass : null);
        var fi = new FileInfo(path);
        Check(fi.Exists && fi.Length > 70_000_000, "download: real installer downloaded", path + " " + (fi.Exists ? fi.Length.ToString() : "missing"));
        Check(logLines.Any(m => m.Contains("SHA256 verified")), "download: SHA256 verified by service", string.Join(" | ", logLines));
        using var sha = SHA256.Create();
        await using var f = File.OpenRead(path);
        var actual = Convert.ToHexString(await sha.ComputeHashAsync(f)).ToLowerInvariant();
        Check(actual == exeSha, "download: SHA256 re-verified independently", actual);
        try { File.Delete(path); } catch { }
    }
    catch (Exception ex)
    {
        if (!hasEnvProxy && directBlocked) Skip("download", "direct egress blocked here — direct download is PC-only");
        else Check(false, "download", Full(ex));
    }
}

// 5. Download with a WRONG hash — must throw and DELETE the file.
//    Uses the small extension file (29 KB) from the same release, so
//    this stays fast. Proxy: env proxy when present, else direct.
var crxUrl = exeUrl.Replace("-Setup-", "-Extension-", StringComparison.Ordinal).Replace(".exe", ".crx", StringComparison.Ordinal);
var crxName = exeName.Replace("-Setup-", "-Extension-", StringComparison.Ordinal).Replace(".exe", ".crx", StringComparison.Ordinal);
try
{
    var info = new UpdateInfo { DownloadUrl = crxUrl, FileName = crxName, Sha256 = new string('0', 64), LatestVersion = "0.14" };
    var path = await svc.DownloadUpdateAsync(info, null,
        hasEnvProxy ? envProxyArg : null, CancellationToken.None, null,
        hasEnvProxy ? envProxyUser : null, hasEnvProxy ? envProxyPass : null);
    Check(false, "download/bad-hash: must throw", "returned " + path);
    try { File.Delete(path); } catch { }
}
catch (InvalidOperationException ex)
{
    Check(ex.Message.Contains("hash check"), "download/bad-hash: throws InvalidOperationException (hash)", ex.Message);
}
catch (Exception ex)
{
    if (!hasEnvProxy && directBlocked) Skip("download/bad-hash", "direct egress blocked here — hash-delete is gate-covered (check-updater.ps1 Rule 1)");
    else Check(false, "download/bad-hash", Full(ex));
}
var leftovers = Directory.EnumerateFiles(Path.GetTempPath(), "OutlookAccountManager-Setup-*.exe")
    .Concat(Directory.EnumerateFiles(Path.GetTempPath(), "OutlookAccountManager-Extension-*.crx"))
    .Where(f => !tempBefore.Contains(f)).ToList();
Check(leftovers.Count == 0, "download/bad-hash: bad file deleted", string.Join(",", leftovers));

// 6. User cancel mid-download — must STILL propagate as cancel
//    (OperationCanceledException), never as a network/hash error.
//    Cancels 200 ms in, long before a 71 MB download can finish.
try
{
    var info = new UpdateInfo { DownloadUrl = exeUrl, FileName = exeName, Sha256 = null, LatestVersion = "0.14" };
    using var cts = new CancellationTokenSource();
    cts.CancelAfter(TimeSpan.FromMilliseconds(200));
    var path = await svc.DownloadUpdateAsync(info, null,
        hasEnvProxy ? envProxyArg : null, cts.Token, null,
        hasEnvProxy ? envProxyUser : null, hasEnvProxy ? envProxyPass : null);
    Check(false, "download/cancel: must throw OperationCanceledException", "returned " + path);
    try { File.Delete(path); } catch { }
}
catch (OperationCanceledException)
{
    Check(true, "download/cancel: user cancel still propagates as cancel");
}
catch (Exception ex)
{
    if (!hasEnvProxy && directBlocked) Skip("download/cancel", "direct egress blocked here");
    else Check(false, "download/cancel", Full(ex));
}

// 7. Download via a DEAD proxy — the v0.12/v0.15 fallback: the proxy
//    attempt must fail, the log must show the direct retry, and then
//    EITHER the direct download succeeds (direct egress works) OR the
//    call fails as a network error (direct blocked in this sandbox).
//    The fallback EXECUTING is what this test proves — the log line.
//    Uses the small CRX file so it stays fast.
var fbLines = new List<string>();
try
{
    var info = new UpdateInfo { DownloadUrl = crxUrl, FileName = crxName, Sha256 = null, LatestVersion = "0.14" };
    var path = await svc.DownloadUpdateAsync(info, null, "http://127.0.0.1:9", CancellationToken.None, m => fbLines.Add(m));
    var fi = new FileInfo(path);
    Check(fi.Exists, "download/dead-proxy: falls back direct and succeeds", path);
    Check(fbLines.Any(m => m.Contains("direct try kar raha hun")), "download/dead-proxy: fallback logged", string.Join(" | ", fbLines));
    try { File.Delete(path); } catch { }
}
catch (InvalidOperationException ex)
{
    // Direct also failed (expected in this sandbox) — but the fallback
    // must still have RUN: the proxy-failure log line proves it.
    Check(fbLines.Any(m => m.Contains("direct try kar raha hun")),
        "download/dead-proxy: fallback executed (direct failed after it)", "log: " + string.Join(" | ", fbLines) + " / ex: " + ex.Message);
}
catch (Exception ex) { Check(false, "download/dead-proxy", Full(ex)); }

// Cleanup: remove every installer this run left in %TEMP%.
foreach (var f in Directory.EnumerateFiles(Path.GetTempPath(), "OutlookAccountManager-Setup-*.exe")
    .Concat(Directory.EnumerateFiles(Path.GetTempPath(), "OutlookAccountManager-Extension-*.crx")))
{
    if (!tempBefore.Contains(f)) { try { File.Delete(f); } catch { } }
}

Console.WriteLine(failures == 0
    ? "ALL UPDATER TESTS PASSED (" + skips + " skipped: sandbox-blocked direct paths, PC-only)"
    : failures + " UPDATER TEST(S) FAILED (" + skips + " skipped)");
return failures == 0 ? 0 : 1;
