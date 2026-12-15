// CDP attach-stage test (v0.17, Task 3) — drives the REAL
// Services/CdpBrowserService.cs (linked, not a copy) against stub
// /json/list endpoints on Linux: no browser, no WPF. Exit 0 = all
// pass, 1 = any failure.
//
// A. TryPickPageTarget (pure /json classifier): empty body,
//    unparsable body, non-array shape, object-with-targets shape,
//    empty array, targets but no page, page without a
//    webSocketDebuggerUrl, page without a "type" but with a ws url
//    (Firefox tolerance), normal page target.
// B. DiscoverWebSocketUrlAsync (private, via reflection) against a
//    minimal TcpListener stub server, kind "Chrome" (30 s deadline):
//      1. no listener at all -> stage PortListening
//      2. stub serves [] -> stage JsonTargets, detail "0 targets"
//      3. stub serves {"status":"ok"} -> stage JsonTargets, bad shape
//      4. stub accepts TCP but never answers HTTP -> stage
//         FirstRunStall (fresh-profile first-run stall)
//      5. stub serves a page target -> returns the ws url (fast)
//    The four failure cases run in parallel (Task.WhenAll) so the
//    whole run takes ~30 s, not 2 minutes. NOTE: this Linux sandbox
//    blocks loopback TCP from .NET processes ("Other TCP connections
//    is turned off"), so sections B/C SKIP here with that reason
//    instead of failing — the live stub-endpoint run happens on
//    Windows CI / the user's PC. The stage MAPPING itself is proven
//    here without a socket (section A12, ClassifyAttachStage).
// C. ConnectAndNavigateAsync (private, via reflection) against a
//    dead ws endpoint -> InvalidOperationException naming
//    "Stage: WebSocket".
// D. DescribeFailure: finds a "Stage: ..." line in a wrapped
//    message, "" when there is none.
// E. Firefox profile-lock prober (v0.18, Item 1): pure file-system
//    checks, no browser — a stale lock (killed process) must be
//    cleared so the launch goes ahead; a LIVE lock must send the
//    launch to a fresh suffixed dir.
// J. Firefox BiDi-first discovery (v0.41): the pure /session URL
//    helpers (derived url, normalize) plus a live stub BiDi
//    server proving the REAL Firefox discovery returns the
//    /session url and never asks /json. Same sandbox SKIP as B/C.
// K. Vivaldi target picking (v0.56, live error 2026-12-15: the
//    driver attached to Vivaldi's internal UI page target and
//    Page.enable timed out after 30 s): pure classifier cases —
//    internal pages (vivaldi://, chrome-extension://, edge://…)
//    are never picked, about:blank stays usable, only-internal
//    lists report "all internal browser pages".
// L. Vivaldi mock CDP endpoint (v0.56): a stub /json/list +
//    /json/new + WebSocket server whose UI target never answers
//    Page.enable — discovery must skip it, the handshake must
//    fall through to the next candidate, only-internal discovery
//    must create a real tab, and a lone silent target must attach
//    degraded (no Page.enable). Same sandbox SKIP as B/C.
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OutlookAccountManager.Services;

var failures = 0;
void Check(bool ok, string name)
{
    Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
    if (!ok) failures++;
}

// --- A. /json classifier ------------------------------------------------
bool Pick(string body, out string? ws, out string detail) =>
    CdpBrowserService.TryPickPageTarget(body, out ws, out detail);

Check(!Pick("", out _, out var d1) && d1.Contains("empty body"), "A1 empty body -> no target, 'empty body'");
Check(!Pick("not json", out _, out var d2) && d2.Contains("unparsable"), "A2 unparsable body -> no target, 'unparsable'");
Check(!Pick("42", out _, out var d3) && d3.Contains("unexpected shape"), "A3 scalar body -> no target, 'unexpected shape'");
Check(!Pick("{\"status\":\"ok\"}", out _, out var d4) && d4.Contains("unexpected shape"), "A4 object without targets -> no target, 'unexpected shape'");
Check(!Pick("{\"targets\":[]}", out _, out var d5) && d5.Contains("0 targets"), "A5 object-with-targets, empty -> '0 targets'");
Check(!Pick("[]", out _, out var d6) && d6.Contains("0 targets"), "A6 empty array -> '0 targets'");
Check(!Pick("[{\"type\":\"background\",\"webSocketDebuggerUrl\":\"ws://x/\"}]", out _, out var d7) && d7.Contains("0 page targets"), "A7 non-page targets only -> '0 page targets'");
Check(!Pick("[{\"type\":\"page\",\"url\":\"https://example.com\"}]", out _, out var d8) && d8.Contains("none with a webSocketDebuggerUrl"), "A8 page target without ws url -> 'none with a webSocketDebuggerUrl'");
Check(Pick("[{\"url\":\"https://example.com\",\"webSocketDebuggerUrl\":\"ws://127.0.0.1:9/page/1\"}]", out var ws9, out _) && ws9 == "ws://127.0.0.1:9/page/1", "A9 page target without 'type' but with ws url is picked (Firefox tolerance)");
Check(Pick("[{\"type\":\"page\",\"webSocketDebuggerUrl\":\"ws://127.0.0.1:9/page/1\"}]", out var ws10, out _) && ws10 == "ws://127.0.0.1:9/page/1", "A10 normal page target picked");
Check(Pick("{\"targets\":[{\"type\":\"page\",\"webSocketDebuggerUrl\":\"ws://127.0.0.1:9/page/2\"}]}", out var ws11, out _) && ws11 == "ws://127.0.0.1:9/page/2", "A11 object-with-targets shape picked");
Check(!Pick("[{\"type\":5,\"webSocketDebuggerUrl\":\"ws://127.0.0.1:9/page/1\"}]", out _, out var d12) && d12.Contains("0 page targets"), "A12 non-string 'type' does not throw, not a page target");
Check(!Pick("[{\"type\":\"page\",\"webSocketDebuggerUrl\":123}]", out _, out var d13) && d13.Contains("none with a webSocketDebuggerUrl"), "A13 non-string ws url is not usable");

// --- A12. Stage mapping (pure, no socket) -------------------------------
Check(CdpBrowserService.ClassifyAttachStage(true, false, false, false) == CdpBrowserService.AttachStage.ProcessExited, "A14 exited process -> ProcessExited");
Check(CdpBrowserService.ClassifyAttachStage(false, false, false, false) == CdpBrowserService.AttachStage.PortListening, "A15 port never listened -> PortListening");
Check(CdpBrowserService.ClassifyAttachStage(false, true, false, false) == CdpBrowserService.AttachStage.JsonEndpoint, "A16 port open, /json silent, no stall -> JsonEndpoint");
Check(CdpBrowserService.ClassifyAttachStage(false, true, false, true) == CdpBrowserService.AttachStage.FirstRunStall, "A17 port open, /json silent, stalled -> FirstRunStall");
Check(CdpBrowserService.ClassifyAttachStage(false, true, true, false) == CdpBrowserService.AttachStage.JsonTargets, "A18 /json answered, no usable target -> JsonTargets");
Check(CdpBrowserService.ClassifyAttachStage(false, true, true, true) == CdpBrowserService.AttachStage.JsonTargets, "A19 /json answered, no usable target (stall flag irrelevant) -> JsonTargets");

// --- K. Vivaldi internal-page target picking (v0.56) ---------------------
// The live shape: Vivaldi's HTML UI is a type=page target listed
// FIRST; the real tab is second. The old picker took the UI page.
Check(Pick("[{\"type\":\"page\",\"url\":\"vivaldi://startpage\",\"webSocketDebuggerUrl\":\"ws://127.0.0.1:9/devtools/page/UI\"},{\"type\":\"page\",\"url\":\"https://signup.live.com/signup\",\"webSocketDebuggerUrl\":\"ws://127.0.0.1:9/devtools/page/REAL\"}]", out var wsK1, out var dK1)
    && wsK1 == "ws://127.0.0.1:9/devtools/page/REAL" && dK1.Contains("1 internal page(s) skipped"),
    "K1 vivaldi:// UI target first -> real tab picked, internal skipped (got: " + wsK1 + " / " + dK1 + ")");
Check(Pick("[{\"type\":\"page\",\"url\":\"chrome-extension://mpognobbkildjkofajifpdfhcoklimli/main.html\",\"webSocketDebuggerUrl\":\"ws://127.0.0.1:9/devtools/page/UI\"},{\"type\":\"page\",\"url\":\"about:blank\",\"webSocketDebuggerUrl\":\"ws://127.0.0.1:9/devtools/page/BLANK\"}]", out var wsK2, out _)
    && wsK2 == "ws://127.0.0.1:9/devtools/page/BLANK",
    "K2 chrome-extension:// UI first -> about:blank tab picked (about:blank stays usable)");
Check(!Pick("[{\"type\":\"page\",\"url\":\"vivaldi://startpage\",\"webSocketDebuggerUrl\":\"ws://127.0.0.1:9/devtools/page/UI\"},{\"type\":\"page\",\"url\":\"chrome://newtab/\",\"webSocketDebuggerUrl\":\"ws://127.0.0.1:9/devtools/page/NT\"}]", out _, out var dK3)
    && dK3.Contains("all internal browser pages"),
    "K3 only internal page targets -> no pick, 'all internal browser pages' (got: " + dK3 + ")");
var candsK4 = CdpBrowserService.PickPageTargetCandidates(
    "[{\"type\":\"page\",\"url\":\"vivaldi://startpage\",\"webSocketDebuggerUrl\":\"ws://127.0.0.1:9/devtools/page/UI\"},{\"type\":\"page\",\"url\":\"https://a.example/\",\"webSocketDebuggerUrl\":\"ws://127.0.0.1:9/devtools/page/A\"},{\"type\":\"page\",\"url\":\"https://b.example/\",\"webSocketDebuggerUrl\":\"ws://127.0.0.1:9/devtools/page/B\"}]", out _);
Check(candsK4.Count == 2 && candsK4[0].EndsWith("/A") && candsK4[1].EndsWith("/B"),
    "K4 candidates keep list order, internal excluded (got: " + string.Join(",", candsK4) + ")");
Check(CdpBrowserService.IsInternalPageUrl("vivaldi://startpage")
    && CdpBrowserService.IsInternalPageUrl("chrome://settings")
    && CdpBrowserService.IsInternalPageUrl("edge://newtab/")
    && CdpBrowserService.IsInternalPageUrl("devtools://devtools/bundled/inspector.html")
    && CdpBrowserService.IsInternalPageUrl("about:config")
    && CdpBrowserService.IsInternalPageUrl("view-source:https://example.com")
    && !CdpBrowserService.IsInternalPageUrl("https://signup.live.com/signup")
    && !CdpBrowserService.IsInternalPageUrl("about:blank")
    && !CdpBrowserService.IsInternalPageUrl("")
    && !CdpBrowserService.IsInternalPageUrl(null),
    "K5 IsInternalPageUrl table (internal schemes yes; https/about:blank/empty/null no)");
Check(Pick("[{\"type\":\"page\",\"url\":\"https://signup.live.com/signup\",\"webSocketDebuggerUrl\":\"ws://127.0.0.1:9/devtools/page/REAL\"}]", out var wsK6, out _)
    && wsK6 == "ws://127.0.0.1:9/devtools/page/REAL",
    "K6 CONTROL normal single real tab still picked");
Check(Pick("[{\"type\":\"page\",\"url\":\"edge://newtab/\",\"webSocketDebuggerUrl\":\"ws://127.0.0.1:9/devtools/page/NT\"},{\"type\":\"page\",\"url\":\"https://signup.live.com/signup\",\"webSocketDebuggerUrl\":\"ws://127.0.0.1:9/devtools/page/REAL\"}]", out var wsK7, out _)
    && wsK7 == "ws://127.0.0.1:9/devtools/page/REAL",
    "K7 edge://newtab first -> real tab picked (Edge/Chrome newtab never attached)");

// --- B/C. Live stub-endpoint discovery (reflection) ----------------------
// Skip flag: this Linux sandbox blocks loopback TCP from .NET
// processes — a live section that hits that block reports SKIP,
// not FAIL (see the header note). The skip is loud, never silent.
var skippedLive = false;
bool IsSandboxBlocked(string s) => s.Contains("Other TCP connections is turned off");

static int FreePort()
{
    var l = new TcpListener(IPAddress.Loopback, 0);
    l.Start();
    var p = ((IPEndPoint)l.LocalEndpoint).Port;
    l.Stop();
    return p;
}

// Sandbox pre-check for the live BiDi section (J7-J9): a
// ClientWebSocket connect to a KNOWN-listening stub that fails
// with the sandbox block ("Other TCP connections is turned off")
// proves this machine cannot reach a stub server at all — SKIP
// without running the discovery (which would burn the whole 60 s
// Firefox deadline and then fail on a missing sandbox marker).
// A bare TcpClient connect is NOT proof here: raw TCP works in
// this sandbox while ClientWebSocket/HttpClient are blocked, so
// the pre-check must use the transport the probe itself uses.
// Any OTHER failure (or a success) means "proceed" — a broken
// stub must FAIL loudly in J7, never hide behind a SKIP.
static async Task<bool> IsLoopbackBlockedAsync(int port)
{
    try
    {
        using var ws = new ClientWebSocket();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await ws.ConnectAsync(new Uri("ws://127.0.0.1:" + port + "/session"), cts.Token);
        return false;
    }
    catch (Exception ex)
    {
        if (ex.ToString().Contains("Other TCP connections is turned off", StringComparison.Ordinal))
        {
            Console.WriteLine("loopback pre-check: sandbox blocks ClientWebSocket (" + ex.Message + ")");
            return true;
        }
        return false;
    }
}

static void SetPrivate(object o, string name, object? value) =>
    typeof(CdpBrowserService).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(o, value);

static Task<string> DiscoverAsync(CdpBrowserService svc, string kind)
{
    var m = typeof(CdpBrowserService).GetMethod("DiscoverWebSocketUrlAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
    return (Task<string>)m.Invoke(svc, new object[] { kind })!;
}

static CdpBrowserService ServiceOnPort(int port)
{
    var svc = new CdpBrowserService();
    typeof(CdpBrowserService).GetProperty("Port")!.GetSetMethod(nonPublic: true)!.Invoke(svc, new object[] { port });
    // NOTE: UseProxy = false — this sandbox sets an egress proxy in
    // the environment and .NET's HttpClient would route even
    // 127.0.0.1 through it; the stub server is on loopback and must
    // be reached directly. The shipped service keeps the plain
    // `new HttpClient` (on the user's PC the default proxy bypasses
    // local addresses).
    SetPrivate(svc, "_http", new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(5) });
    return svc;
}

static string StageOf(Exception ex)
{
    var inner = ex is TargetInvocationException tie ? tie.InnerException ?? ex : ex;
    return CdpBrowserService.DescribeFailure(inner);
}

// B5 first (fast): a good stub returns the ws url at once.
const string goodWs = "ws://127.0.0.1:9/devtools/page/ABC";
using (var good = new StubJsonServer("[{\"type\":\"page\",\"url\":\"https://signup.live.com/signup\",\"webSocketDebuggerUrl\":\"" + goodWs + "\"}]"))
{
    var svc = ServiceOnPort(good.Port);
    try
    {
        var ws = await DiscoverAsync(svc, "Chrome");
        Check(ws == goodWs, "B5 stub page target -> ws url returned");
    }
    catch (Exception ex)
    {
        var stage = StageOf(ex);
        if (IsSandboxBlocked(stage)) { skippedLive = true; Console.WriteLine("SKIP B5 stub page target (sandbox blocks loopback TCP from dotnet processes)"); }
        else Check(false, "B5 stub page target -> ws url returned (got: " + stage + ")");
    }
}

// B1-B4 in parallel: each waits out the 30 s Chrome deadline, so the
// batch takes ~30 s total, not 2 minutes.
var noListenerPort = FreePort();
using var emptyServer = new StubJsonServer("[]");
using var badShapeServer = new StubJsonServer("{\"status\":\"ok\"}");
using var stallServer = new StubJsonServer(null);

async Task<string> RunDiscoveryAsync(CdpBrowserService svc)
{
    try { await DiscoverAsync(svc, "Chrome"); return "<no failure — unexpected success>"; }
    catch (Exception ex) { return StageOf(ex); }
}

var batch = await Task.WhenAll(
    RunDiscoveryAsync(ServiceOnPort(noListenerPort)),
    RunDiscoveryAsync(ServiceOnPort(emptyServer.Port)),
    RunDiscoveryAsync(ServiceOnPort(badShapeServer.Port)),
    RunDiscoveryAsync(ServiceOnPort(stallServer.Port)));
void CheckBatch(int i, string wantStage, string wantDetail, string name)
{
    if (IsSandboxBlocked(batch[i])) { skippedLive = true; Console.WriteLine("SKIP " + name + " (sandbox blocks loopback TCP from dotnet processes)"); return; }
    Check(batch[i].StartsWith("Stage: " + wantStage, StringComparison.Ordinal) && batch[i].Contains(wantDetail),
        name + " (got: " + batch[i] + ")");
}
CheckBatch(0, "PortListening", "never started listening", "B1 no listener -> Stage: PortListening");
CheckBatch(1, "JsonTargets", "0 targets", "B2 empty /json -> Stage: JsonTargets, '0 targets'");
CheckBatch(2, "JsonTargets", "unexpected shape", "B3 bad /json shape -> Stage: JsonTargets, 'unexpected shape'");
CheckBatch(3, "FirstRunStall", "never answered", "B4 port open, /json silent -> Stage: FirstRunStall");

// --- C. WebSocket stage ---------------------------------------------------
{
    var svc = new CdpBrowserService();
    var m = typeof(CdpBrowserService).GetMethod("ConnectAndNavigateAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
    string wsStage = "";
    try
    {
        await (Task)m.Invoke(svc, new object[] { "ws://127.0.0.1:1/", "https://signup.live.com/signup" })!;
        wsStage = "<no failure — unexpected success>";
    }
    catch (Exception ex)
    {
        var inner = ex is TargetInvocationException tie ? tie.InnerException ?? ex : ex;
        wsStage = inner.Message;
    }
    if (IsSandboxBlocked(wsStage)) { skippedLive = true; Console.WriteLine("SKIP C dead ws endpoint (sandbox blocks loopback TCP from dotnet processes)"); }
    else Check(wsStage.Contains("Stage: WebSocket"), "C dead ws endpoint -> Stage: WebSocket (got: " + wsStage + ")");
}

// --- L. Vivaldi mock CDP endpoint (v0.56) --------------------------------
// MockCdpServer serves /json/list + PUT /json/new and per-target
// WebSockets; a "silent" target swallows Page.enable without a
// reply — the exact Vivaldi UI behaviour from the live error.
// Pre-check first (same pattern as J): when this sandbox blocks
// .NET loopback, SKIP fast instead of burning discovery deadlines.
async Task ConnectAsync(CdpBrowserService svc, string wsUrl)
{
    var m = typeof(CdpBrowserService).GetMethod("ConnectAndNavigateAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
    await (Task)m.Invoke(svc, new object[] { wsUrl, "https://signup.live.com/signup" })!;
}
using (var probeMock = new MockCdpServer(new[] { ("REAL", "https://signup.live.com/signup", true) }))
{
    if (await IsLoopbackBlockedAsync(probeMock.Port))
    {
        skippedLive = true;
        Console.WriteLine("SKIP L1-L4 Vivaldi mock CDP endpoint (sandbox blocks loopback TCP from dotnet processes)");
    }
    else
    {
        // L1: discovery skips the vivaldi:// UI target.
        using (var mock = new MockCdpServer(new[]
        {
            ("UI", "vivaldi://startpage", false),
            ("REAL", "https://signup.live.com/signup", true),
        }))
        {
            try
            {
                var ws = await DiscoverAsync(ServiceOnPort(mock.Port), "Vivaldi");
                Check(ws == mock.WsUrl("REAL"), "L1 discovery skips vivaldi:// UI target, returns real tab (got: " + ws + ")");
            }
            catch (Exception ex) { Check(false, "L1 discovery skips vivaldi:// UI target (got: " + StageOf(ex) + ")"); }
        }
        // L2: handshake falls through a silent-Page.enable target.
        using (var mock = new MockCdpServer(new[]
        {
            ("SLOW", "https://example.com/", false),
            ("REAL", "https://signup.live.com/signup", true),
        }))
        {
            var svc = ServiceOnPort(mock.Port);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                await ConnectAsync(svc, mock.WsUrl("SLOW"));
                Check(svc.LastAttachDetail.Contains("page target 2 of 2") && sw.Elapsed < TimeSpan.FromSeconds(20),
                    "L2 silent Page.enable on target 1 -> attaches target 2 in " + sw.Elapsed.TotalSeconds.ToString("0.0") + " s (detail: " + svc.LastAttachDetail + ")");
            }
            catch (Exception ex) { Check(false, "L2 silent Page.enable fallback (got: " + ex.Message + ")"); }
        }
        // L3: only internal targets -> discovery creates a real tab.
        using (var mock = new MockCdpServer(new[] { ("UI", "vivaldi://startpage", false) }))
        {
            try
            {
                var ws = await DiscoverAsync(ServiceOnPort(mock.Port), "Vivaldi");
                Check(mock.SawCreateNew && ws == mock.WsUrl("CREATED"),
                    "L3 only internal targets -> /json/new creates a tab, discovery returns it (got: " + ws + ")");
            }
            catch (Exception ex) { Check(false, "L3 only-internal create-tab (got: " + StageOf(ex) + ")"); }
        }
        // L4: lone silent target -> degraded attach without Page.enable.
        using (var mock = new MockCdpServer(new[] { ("ONLY", "https://example.com/", false) }))
        {
            var svc = ServiceOnPort(mock.Port);
            try
            {
                await ConnectAsync(svc, mock.WsUrl("ONLY"));
                Check(svc.LastAttachDetail.Contains("without Page.enable"),
                    "L4 lone silent target -> degraded attach without Page.enable (detail: " + svc.LastAttachDetail + ")");
            }
            catch (Exception ex) { Check(false, "L4 degraded attach (got: " + ex.Message + ")"); }
        }
    }
}

// --- D. DescribeFailure ----------------------------------------------------
Check(CdpBrowserService.DescribeFailure(new InvalidOperationException("Could not attach (CDP): Stage: WebSocket — boom")) == "Stage: WebSocket — boom",
    "D1 DescribeFailure finds a Stage line in a wrapped message");
Check(CdpBrowserService.DescribeFailure(new InvalidOperationException("plain failure")) == "",
    "D2 DescribeFailure returns empty when there is no stage");

// --- E. Firefox profile-lock prober (v0.18, Item 1) ----------------------
// Pure file-system checks, no browser: a stale lock (killed process)
// must be cleared so the launch goes ahead; a LIVE lock must send
// the launch to a fresh suffixed dir. The live-lock probe is
// platform-specific (Windows: delete probe; Unix: flock via
// FileShare.None) — the test first proves the platform enforces
// FileShare.None before trusting the live case, and SKIPs it when
// it does not (same pattern as the B/C sandbox skips).
var tmpRoot = Path.Combine(Path.GetTempPath(), "oam-profile-lock-" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(tmpRoot);
try
{
    var dirNoLock = Path.Combine(tmpRoot, "nolock");
    Directory.CreateDirectory(dirNoLock);
    Check(!CdpBrowserService.IsProfileLockLive(dirNoLock, out var lf1) && lf1 == "", "E1 no lock file -> not live");
    Check(!CdpBrowserService.TryClearStaleProfileLock(dirNoLock), "E2 no lock file -> nothing to clear");

    var dirStale = Path.Combine(tmpRoot, "stale");
    Directory.CreateDirectory(dirStale);
    File.WriteAllText(Path.Combine(dirStale, "parent.lock"), "");
    Check(CdpBrowserService.TryClearStaleProfileLock(dirStale), "E3 stale parent.lock -> cleared");
    Check(!File.Exists(Path.Combine(dirStale, "parent.lock")), "E4 stale parent.lock file is gone after clear");

    var dirStaleDot = Path.Combine(tmpRoot, "staledot");
    Directory.CreateDirectory(dirStaleDot);
    File.WriteAllText(Path.Combine(dirStaleDot, ".parentlock"), "");
    Check(CdpBrowserService.TryClearStaleProfileLock(dirStaleDot), "E5 stale .parentlock -> cleared");
    Check(!File.Exists(Path.Combine(dirStaleDot, ".parentlock")), "E6 stale .parentlock file is gone after clear");

    // Live lock: hold parent.lock open exclusively, then probe.
    var dirLive = Path.Combine(tmpRoot, "live");
    Directory.CreateDirectory(dirLive);
    var livePath = Path.Combine(dirLive, "parent.lock");
    File.WriteAllText(livePath, "");
    using (var holder = new FileStream(livePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
    {
        // Does this platform enforce FileShare.None at all?
        var enforced = false;
        try { using var probe = new FileStream(livePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { enforced = true; }
        if (!enforced)
        {
            Console.WriteLine("SKIP E7-E11 live lock (this platform does not enforce FileShare.None — the live probe cannot be proven here; Windows CI proves it)");
            skippedLive = true;
        }
        else
        {
            Check(CdpBrowserService.IsProfileLockLive(dirLive, out var lf7) && lf7 == livePath, "E7 live parent.lock -> live, names the file");
            Check(!CdpBrowserService.TryClearStaleProfileLock(dirLive), "E8 live parent.lock -> NOT cleared");
            Check(File.Exists(livePath), "E9 live parent.lock file still there after a refused clear");
            // Resolver: live dir -> suffixed dir, liveLocked set.
            var resolveArgs = new object[] { dirLive, false, false };
            var resolved = (string)typeof(CdpBrowserService).GetMethod("ResolveLaunchProfileDirLocked", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, resolveArgs)!;
            Check(resolved == dirLive + "-2", "E10 live dir -> resolver picks suffixed dir (got: " + resolved + ")");
            Check((bool)resolveArgs[1], "E11 resolver reports liveLocked for a live dir");
            // Release the reservation the resolver made, so a later
            // run in this process is not affected.
            typeof(CdpBrowserService).GetMethod("ReleaseProfileDir", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, new object[] { resolved });
        }
    }
}
finally { try { Directory.Delete(tmpRoot, true); } catch { } }

// --- F. WebDriver BiDi (v0.27, Item 1) ----------------------------------
// Pure helpers, no browser: the stderr line from the 2026-11-30
// screenshot, the getTree context picker, and the new stages.
Check(CdpBrowserService.TryParseBidiUrl("WebDriver BiDi listening on ws://127.0.0.1:53833", out var bidi1) && bidi1 == "ws://127.0.0.1:53833/session",
    "F1 BiDi stderr line -> ws url parsed, /session path added");
Check(CdpBrowserService.TryParseBidiUrl("Dynamically enable window occlusion 0, WebDriver BiDi listening on ws://127.0.0.1:53833, [ERROR shell_windows...]", out var bidi2) && bidi2 == "ws://127.0.0.1:53833/session",
    "F2 screenshot stderr line (BiDi buried in other text) -> ws url parsed, trailing text cut, /session path added");
Check(!CdpBrowserService.TryParseBidiUrl("Dynamically enable window occlusion 0", out _),
    "F3 stderr without a BiDi line -> no url");
Check(!CdpBrowserService.TryParseBidiUrl(null, out _) && !CdpBrowserService.TryParseBidiUrl("", out _),
    "F4 null/empty stderr -> no url");
Check(!CdpBrowserService.TryParseBidiUrl("WebDriver BiDi listening on http://127.0.0.1:9/", out _),
    "F5 BiDi line with a non-ws url -> no url");

bool PickCtx(string json, out string? ctx, out string detail)
{
    using var doc = JsonDocument.Parse(json);
    return CdpBrowserService.TryPickBidiContext(doc.RootElement, out ctx, out detail);
}
Check(PickCtx("{\"contexts\":[{\"context\":\"abc\",\"url\":\"about:blank\"},{\"context\":\"def\",\"url\":\"https://signup.live.com/signup\"}]}", out var ctx6, out _) && ctx6 == "def",
    "F6 getTree: about:blank skipped, real page context picked");
Check(PickCtx("{\"contexts\":[{\"context\":\"only\",\"url\":\"https://signup.live.com/signup\"}]}", out var ctx7, out _) && ctx7 == "only",
    "F7 getTree: single context picked");
Check(PickCtx("{\"contexts\":[{\"context\":\"top\",\"url\":\"about:blank\",\"children\":[{\"context\":\"kid\",\"url\":\"https://login.live.com/\"}]}]}", out var ctx8, out _) && ctx8 == "kid",
    "F8 getTree: page context nested in children picked");
Check(PickCtx("{\"contexts\":[{\"context\":\"blank\",\"url\":\"about:blank\"}]}", out var ctx9, out _) && ctx9 == "blank",
    "F9 getTree: only about:blank -> first context as fallback");
Check(!PickCtx("{\"contexts\":[]}", out _, out var d10) && d10.Contains("0 contexts"),
    "F10 getTree: empty contexts -> no context, '0 contexts'");
Check(!PickCtx("{}", out _, out var d11) && d11.Contains("no \"contexts\" array"),
    "F11 getTree: no contexts array -> no context");
Check(CdpBrowserService.AttachStage.BidiListening == "BidiListening" && CdpBrowserService.AttachStage.BidiSession == "BidiSession",
    "F12 AttachStage has BidiListening + BidiSession");

// --- J. Firefox BiDi-first discovery (v0.41) ---------------------------
// v0.41 root-cause proof: Firefox 141 removed CDP (/json -> HTTP
// 404), so Firefox discovery is BiDi-only and the BiDi websocket
// lives at ws://127.0.0.1:{port}/session on the SAME port as
// --remote-debugging-port. The pre-0.41 code connected to the bare
// stderr URL (no /session) so the handshake failed and discovery
// burned the whole 60 s on /json. Pure URL helpers first, then a
// live stub BiDi server proving the REAL discovery path returns
// the /session URL without any /json request at all.
Check(CdpBrowserService.BuildFirefoxBidiUrl(53833) == "ws://127.0.0.1:53833/session",
    "J1 derived BiDi url carries the /session path on the debugging port");
Check(CdpBrowserService.NormalizeBidiUrl("ws://127.0.0.1:53833") == "ws://127.0.0.1:53833/session",
    "J2 bare BiDi url -> /session appended");
Check(CdpBrowserService.NormalizeBidiUrl("ws://127.0.0.1:53833/session") == "ws://127.0.0.1:53833/session",
    "J3 BiDi url already on /session -> unchanged");
Check(CdpBrowserService.NormalizeBidiUrl("ws://127.0.0.1:53833/") == "ws://127.0.0.1:53833/session",
    "J4 BiDi url with a trailing slash -> /session, never //session");
Check(CdpBrowserService.NormalizeBidiUrl("http://127.0.0.1:53833") == "ws://127.0.0.1:53833/session",
    "J5 http:// BiDi url -> ws:// + /session");
Check(CdpBrowserService.NormalizeBidiUrl("ws://127.0.0.1:53833/other") == "ws://127.0.0.1:53833/other",
    "J6 BiDi url with an unknown path -> left alone, never guessed at");

// J7-J9 live: a stub BiDi server (TcpListener, speaks the websocket
// handshake + a canned session.new success) proves the REAL
// DiscoverWebSocketUrlAsync for kind "Firefox" returns the
// /session URL — and never asks /json. The sandbox pre-check below
// SKIPs this section here (loopback blocked) instead of burning
// the 60 s Firefox deadline; the live run happens on Windows CI /
// the user's PC.
using (var bidiStub = new StubBidiServer())
{
    if (await IsLoopbackBlockedAsync(bidiStub.Port))
    {
        skippedLive = true;
        Console.WriteLine("SKIP J7-J9 stub BiDi server (sandbox blocks loopback TCP from dotnet processes)");
    }
    else
    {
        var svc = ServiceOnPort(bidiStub.Port);
        try
        {
            var ws = await DiscoverAsync(svc, "Firefox");
            Check(ws == "ws://127.0.0.1:" + bidiStub.Port + "/session",
                "J7 stub BiDi server -> derived /session url returned (got: " + ws + ")");
            Check(bidiStub.SawSessionPath, "J8 probe hit the /session path");
            Check(!bidiStub.SawJsonRequest, "J9 Firefox discovery never asked /json");
        }
        catch (Exception ex)
        {
            var stage = StageOf(ex);
            if (IsSandboxBlocked(stage)) { skippedLive = true; Console.WriteLine("SKIP J7-J9 stub BiDi server (sandbox blocks loopback TCP from dotnet processes)"); }
            else Check(false, "J7 stub BiDi server -> /session url returned (got: " + stage + ")");
        }
    }
}

// --- G. Fetch proxy auth (v0.27, Item 4-CDP) ----------------------------
// Pure builders, no browser: the continueWithAuth params shape,
// the proxy-only challenge gate, and credential redaction.
{
    var pars = CdpBrowserService.BuildFetchContinueWithAuthParams("req-42", "bob", "s3cret");
    var okG1 = pars.TryGetProperty("requestId", out var rid) && rid.GetString() == "req-42"
        && pars.TryGetProperty("authChallengeResponse", out var acr)
        && acr.TryGetProperty("response", out var resp) && resp.GetString() == "ProvideCredentials"
        && acr.TryGetProperty("username", out var un) && un.GetString() == "bob"
        && acr.TryGetProperty("password", out var pw) && pw.GetString() == "s3cret";
    Check(okG1, "G1 Fetch.continueWithAuth params: requestId + ProvideCredentials + username + password");
}
Check(CdpBrowserService.ShouldAnswerProxyAuth("Proxy"), "G2 authChallenge source 'Proxy' -> answer");
Check(!CdpBrowserService.ShouldAnswerProxyAuth("Server"), "G3 authChallenge source 'Server' (site basic auth) -> NEVER answer with the proxy login");
Check(!CdpBrowserService.ShouldAnswerProxyAuth(null) && !CdpBrowserService.ShouldAnswerProxyAuth(""), "G4 authChallenge source missing -> do not answer");
Check(CdpBrowserService.ShouldAnswerProxyAuth("proxy"), "G5 authChallenge source 'proxy' (case-insensitive) -> answer");
{
    var red = CdpBrowserService.RedactProxyCredentials("407 from http://bob:s3cret@proxy.example:8080 for bob", "bob", "s3cret");
    Check(!red.Contains("bob") && !red.Contains("s3cret") && red.Contains("proxy.example:8080"),
        "G6 redaction strips userinfo + stored user/pass from a message, host stays (got: " + red + ")");
    Check(CdpBrowserService.RedactProxyCredentials(null, "bob", "s3cret") == "",
        "G7 redaction of null -> empty, no throw");
}
Check(CdpBrowserService.FirefoxAuthProxyNeedsExtensionFor("Firefox", "bob", "s3cret"),
    "G8 Firefox + auth proxy -> needs the Extension method (BiDi has no proxy-auth API)");
Check(!CdpBrowserService.FirefoxAuthProxyNeedsExtensionFor("Chrome", "bob", "s3cret")
    && !CdpBrowserService.FirefoxAuthProxyNeedsExtensionFor("Edge", "bob", "s3cret"),
    "G9 Chromium + auth proxy -> CDP Fetch answers it, no Extension note");
Check(!CdpBrowserService.FirefoxAuthProxyNeedsExtensionFor("Firefox", null, null)
    && !CdpBrowserService.FirefoxAuthProxyNeedsExtensionFor("Firefox", "bob", null),
    "G10 Firefox without proxy credentials -> no Extension note");

// --- H. Chrome pacing + Firefox temp profile (v0.27, Items 3a + 1b) -----
// Pure pacing + file-system checks, no browser.
{
    var (chromeMin, chromeJit) = CdpBrowserService.TickPacingFor("Chrome");
    Check(chromeMin == 3000 && chromeJit == 1200, "H1 Chrome pacing is 3000 ms + 0-1200 ms jitter (3.0-4.2 s per tick)");
    var (edgeMin, edgeJit) = CdpBrowserService.TickPacingFor("Edge");
    Check(edgeMin == 1700 && edgeJit == 900, "H2 Edge pacing stays 1700 ms + 0-900 ms (1.7-2.6 s)");
    var (ffMin, ffJit) = CdpBrowserService.TickPacingFor("Firefox");
    Check(ffMin == 1700 && ffJit == 900, "H3 Firefox pacing stays 1700 ms + 0-900 ms (1.7-2.6 s)");
    Check(chromeMin > edgeMin && chromeMin + chromeJit > edgeMin + edgeJit, "H4 Chrome is strictly slower than Edge/Firefox");
    var (otherMin, _) = CdpBrowserService.TickPacingFor("SomethingElse");
    Check(otherMin == 1700, "H5 unknown browser kind falls back to the default pacing");
}
{
    var tmpDir = CdpBrowserService.CreateFirefoxTempProfileDir();
    Check(Directory.Exists(tmpDir) && Path.GetFileName(tmpDir).StartsWith("OAM-Firefox-", StringComparison.Ordinal)
        && Path.GetFullPath(tmpDir).StartsWith(Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase),
        "H6 temp profile: fresh dir under temp path with OAM-Firefox- prefix (got: " + tmpDir + ")");
    Check(CdpBrowserService.TryDeleteFirefoxTempProfileDir(tmpDir) && !Directory.Exists(tmpDir),
        "H7 temp profile: best-effort delete removes it");
    Check(CdpBrowserService.TryDeleteFirefoxTempProfileDir(tmpDir),
        "H8 temp profile: deleting an already-gone dir still returns true, no throw");
    var notTemp = Path.Combine(Path.GetTempPath(), "oam-not-temp-" + Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(notTemp);
    Check(!CdpBrowserService.TryDeleteFirefoxTempProfileDir(notTemp) && Directory.Exists(notTemp),
        "H9 delete refuses a dir without the OAM-Firefox- prefix (never deletes user data)");
    Directory.Delete(notTemp, true);
    Check(!CdpBrowserService.TryDeleteFirefoxTempProfileDir(null) && !CdpBrowserService.TryDeleteFirefoxTempProfileDir(""),
        "H10 delete of null/empty -> false, no throw");
}
{
    var count = -1;
    var threw = false;
    try { count = CdpBrowserService.CountRunningFirefoxProcesses(); } catch { threw = true; }
    Check(!threw && count >= 0, "H11 already-running Firefox probe returns a count (>= 0), never throws");
}

// --- I. DuckDuckGo alias launch (v0.38) ---------------------------------
// Pure helpers + stub mirrors, no browser: the alias-launch routing,
// the DDG launch args (debugging port, NO Chrome-only switches),
// the per-browser failure text, and the already-running fast-fail.
Check(BrowserService.IsAliasLaunchedBrowser("DuckDuckGo"), "I1 DuckDuckGo is alias-launched");
Check(BrowserService.IsAliasLaunchedBrowser("duckduckgo"), "I2 alias check is case-insensitive");
Check(!BrowserService.IsAliasLaunchedBrowser("Edge")
    && !BrowserService.IsAliasLaunchedBrowser("Chrome")
    && !BrowserService.IsAliasLaunchedBrowser("Firefox")
    && !BrowserService.IsAliasLaunchedBrowser("BuiltIn")
    && !BrowserService.IsAliasLaunchedBrowser(null)
    && !BrowserService.IsAliasLaunchedBrowser(""), "I3 Edge/Chrome/Firefox/BuiltIn/null/empty are NOT alias-launched");
{
    var ddgArgs = CdpBrowserService.BuildDuckDuckGoLaunchArgs(61251, "https://signup.live.com/signup", null);
    Check(ddgArgs.Contains("--remote-debugging-port=61251") && ddgArgs.Contains("https://signup.live.com/signup"),
        "I4 DDG args carry the debugging port + the URL (got: " + ddgArgs + ")");
    Check(!ddgArgs.Contains("--user-data-dir") && !ddgArgs.Contains("--new-window") && !ddgArgs.Contains("--load-extension"),
        "I5 DDG args carry NO Chrome-only switches (--user-data-dir / --new-window / --load-extension)");
    Check(ddgArgs.Contains("--window-size=360,780"),
        "I6 DDG args keep the mobile window size");
    var ddgArgsProxy = CdpBrowserService.BuildDuckDuckGoLaunchArgs(61251, "https://signup.live.com/signup", "http://1.2.3.4:8080");
    Check(ddgArgsProxy.Contains("--proxy-server=\"http://1.2.3.4:8080\""),
        "I7 DDG args carry --proxy-server when a proxy is set");
    Check(!ddgArgs.Contains("--proxy-server"),
        "I8 DDG args carry NO --proxy-server when no proxy is set");
}
{
    var ddg = CdpBrowserService.BuildAttachFailureMessage("DuckDuckGo", "Stage: ProcessExited — The browser closed (exit code 0) before its debugging port answered.", false);
    Check(ddg.Contains("DuckDuckGo") && ddg.Contains("debugging port") && ddg.Contains("Store app"),
        "I9 DDG failure names DuckDuckGo + the Store alias + the debugging port (got: " + ddg + ")");
    Check(!ddg.Contains("another copy of the browser already running on this profile"),
        "I10 DDG failure NEVER says 'another copy already running on this profile'");
    var chrome = CdpBrowserService.BuildAttachFailureMessage("Chrome", "Stage: ProcessExited — boom", false);
    Check(chrome.Contains("another copy of the browser already running on this profile"),
        "I11 Chrome failure keeps the profile text");
    var ff = CdpBrowserService.BuildAttachFailureMessage("Firefox", "Stage: ProcessExited — boom", false);
    Check(ff.Contains("Firefox no longer speaks CDP") && ff.Contains("WebDriver BiDi"),
        "I12 Firefox failure names the removed CDP + WebDriver BiDi (got: " + ff + ")");
    var retried = CdpBrowserService.BuildAttachFailureMessage("Edge", "Stage: ProcessExited — boom", true);
    Check(retried.Contains("Tried twice with different ports."),
        "I13 retried failure notes the second attempt");
}
{
    var count = -1;
    var threw = false;
    try { count = CdpBrowserService.CountRunningDuckDuckGoProcesses(); } catch { threw = true; }
    Check(!threw && count >= 0, "I14 already-running DuckDuckGo probe returns a count (>= 0), never throws");
}
Check(CdpBrowserService.AliasLaunchShouldFailFast(true, TimeSpan.FromSeconds(6)), "I15 already running + 6 s silent -> fail fast");
Check(!CdpBrowserService.AliasLaunchShouldFailFast(true, TimeSpan.FromSeconds(4)), "I16 already running + 4 s silent -> NOT yet (grace is 5 s)");
Check(!CdpBrowserService.AliasLaunchShouldFailFast(false, TimeSpan.FromSeconds(60)), "I17 NOT already running + 60 s silent -> NEVER fail fast (fresh launch gets the whole deadline)");

Console.WriteLine(failures == 0 ? "ALL PASS" : failures + " FAILURE(S)");
if (skippedLive) Console.WriteLine("SKIPPED live stub-endpoint stages (B/C) and/or live-lock stages (E7-E11): this sandbox blocks loopback TCP from .NET processes (other_tcp denied) or does not enforce FileShare.None — the live run must happen on Windows CI / the user's PC.");
return failures == 0 ? 0 : 1;

// Minimal stub /json/list server: answers every GET with the fixed
// body, or (body == null) accepts the TCP connection and never
// answers — the fresh-profile first-run stall shape. (Declared after
// all top-level statements: C# requires types to follow them.)
sealed class StubJsonServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly string? _body;
    private readonly CancellationTokenSource _cts = new();
    public int Port { get; }
    public StubJsonServer(string? body)
    {
        _body = body;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = AcceptLoopAsync();
    }
    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_cts.Token); }
            catch { return; }
            _ = HandleAsync(client);
        }
    }
    private async Task HandleAsync(TcpClient client)
    {
        using var _ = client;
        try
        {
            var stream = client.GetStream();
            // Read the request headers (until the blank line).
            var buf = new byte[4096];
            var got = new StringBuilder();
            while (!got.ToString().Contains("\r\n\r\n"))
            {
                var n = await stream.ReadAsync(buf, _cts.Token);
                if (n == 0) return;
                got.Append(Encoding.ASCII.GetString(buf, 0, n));
                if (got.Length > 8192) return;
            }
            if (_body == null)
            {
                // Stall: hold the connection open, never answer.
                await Task.Delay(Timeout.Infinite, _cts.Token);
                return;
            }
            var payload = Encoding.UTF8.GetBytes(_body);
            var head = Encoding.ASCII.GetBytes(
                "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: " + payload.Length + "\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(head, _cts.Token);
            await stream.WriteAsync(payload, _cts.Token);
        }
        catch { /* client went away / server stopping */ }
    }
    public void Dispose() { _cts.Cancel(); _listener.Stop(); }
}

// Minimal stub WebDriver BiDi server (v0.41, section J): accepts one
// websocket upgrade on /session, answers session.new with a canned
// session id, and records whether the probe hit /session (and
// whether anything asked /json — Firefox must never do that). Raw
// TcpListener + hand-rolled handshake/framing: no HttpListener, no
// packages. (Declared after all top-level statements: C# requires
// types to follow them.)
sealed class StubBidiServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    public int Port { get; }
    public bool SawSessionPath { get; private set; }
    public bool SawJsonRequest { get; private set; }
    public StubBidiServer()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = AcceptLoopAsync();
    }
    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_cts.Token); }
            catch { return; }
            _ = HandleAsync(client);
        }
    }
    private async Task HandleAsync(TcpClient client)
    {
        using var _ = client;
        try
        {
            var stream = client.GetStream();
            // Read the HTTP request headers (until the blank line).
            var buf = new byte[4096];
            var got = new StringBuilder();
            while (!got.ToString().Contains("\r\n\r\n"))
            {
                var n = await stream.ReadAsync(buf, _cts.Token);
                if (n == 0) return;
                got.Append(Encoding.ASCII.GetString(buf, 0, n));
                if (got.Length > 8192) return;
            }
            var head = got.ToString();
            var firstLine = head.Split("\r\n")[0];
            if (firstLine.Contains("/json", StringComparison.Ordinal)) { SawJsonRequest = true; return; }
            if (!firstLine.Contains("/session", StringComparison.Ordinal)) return;
            SawSessionPath = true;
            // WebSocket handshake: Sec-WebSocket-Accept =
            // base64(SHA1(key + GUID)).
            var key = "";
            foreach (var line in head.Split("\r\n"))
            {
                if (line.StartsWith("Sec-WebSocket-Key:", StringComparison.OrdinalIgnoreCase))
                    key = line["Sec-WebSocket-Key:".Length..].Trim();
            }
            if (key.Length == 0) return;
            using var sha1 = System.Security.Cryptography.SHA1.Create();
            var accept = Convert.ToBase64String(sha1.ComputeHash(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
            var resp = Encoding.ASCII.GetBytes(
                "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: " + accept + "\r\n\r\n");
            await stream.WriteAsync(resp, _cts.Token);
            // Read ONE masked client text frame (session.new).
            var frame = await ReadFrameAsync(stream);
            if (frame == null) return;
            var id = 0;
            try
            {
                using var doc = JsonDocument.Parse(frame);
                if (doc.RootElement.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number)
                    id = idEl.GetInt32();
            }
            catch { return; }
            // Reply: one unmasked text frame with the session id.
            var payload = Encoding.UTF8.GetBytes("{\"id\":" + id + ",\"type\":\"success\",\"result\":{\"sessionId\":\"stub-session-1\"}}");
            var header = new List<byte> { 0x81 };
            if (payload.Length < 126) header.Add((byte)payload.Length);
            else if (payload.Length <= ushort.MaxValue) { header.Add(126); header.AddRange(BitConverter.GetBytes((ushort)payload.Length).Reverse()); }
            else { header.Add(127); header.AddRange(BitConverter.GetBytes((ulong)payload.Length).Reverse()); }
            await stream.WriteAsync(header.ToArray(), _cts.Token);
            await stream.WriteAsync(payload, _cts.Token);
        }
        catch { /* client went away / server stopping */ }
    }
    // Reads one complete masked client frame, returns its text.
    private async Task<string?> ReadFrameAsync(NetworkStream stream)
    {
        var h = new byte[2];
        if (await ReadExactAsync(stream, h, 2) < 2) return null;
        var masked = (h[1] & 0x80) != 0;
        var len = h[1] & 0x7F;
        long payloadLen = len;
        if (len == 126)
        {
            var ext = new byte[2];
            if (await ReadExactAsync(stream, ext, 2) < 2) return null;
            payloadLen = (ext[0] << 8) | ext[1];
        }
        else if (len == 127)
        {
            var ext = new byte[8];
            if (await ReadExactAsync(stream, ext, 8) < 8) return null;
            payloadLen = BitConverter.ToInt64(ext.Reverse().ToArray(), 0);
        }
        var mask = new byte[4];
        if (masked && await ReadExactAsync(stream, mask, 4) < 4) return null;
        if (payloadLen > 1_000_000) return null;
        var payload = new byte[payloadLen];
        if (await ReadExactAsync(stream, payload, (int)payloadLen) < payloadLen) return null;
        if (masked)
            for (long i = 0; i < payloadLen; i++) payload[i] ^= mask[i % 4];
        return Encoding.UTF8.GetString(payload);
    }
    private async Task<int> ReadExactAsync(NetworkStream stream, byte[] buf, int count)
    {
        var got = 0;
        while (got < count)
        {
            var n = await stream.ReadAsync(buf.AsMemory(got, count - got), _cts.Token);
            if (n == 0) break;
            got += n;
        }
        return got;
    }
    public void Dispose() { _cts.Cancel(); _listener.Stop(); }
}

// Mock CDP endpoint (v0.56, section L): serves GET /json/list and
// PUT /json/new over raw TCP and per-target WebSockets at
// /devtools/page/<id>. A target whose PageEnableReplies is false
// SWALLOWS Page.enable without any reply — the Vivaldi UI page
// behaviour from the 2026-12-15 live error; every other command
// gets {"id":N,"result":{}}. PUT /json/new adds a CREATED
// about:blank target that answers everything. Any other websocket
// path (the loopback pre-check's /session) is accepted and
// drained so the pre-check can tell "blocked" from "broken stub".
sealed class MockCdpServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<(string Id, string Url, bool PageEnableReplies)> _targets;
    private readonly object _lock = new();
    public int Port { get; }
    public bool SawCreateNew { get; private set; }
    public MockCdpServer(IEnumerable<(string Id, string Url, bool PageEnableReplies)> targets)
    {
        _targets = targets.ToList();
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = AcceptLoopAsync();
    }
    public string WsUrl(string id) => "ws://127.0.0.1:" + Port + "/devtools/page/" + id;
    private string TargetJson((string Id, string Url, bool PageEnableReplies) t) =>
        "{\"id\":\"" + t.Id + "\",\"type\":\"page\",\"url\":\"" + t.Url
        + "\",\"webSocketDebuggerUrl\":\"" + WsUrl(t.Id) + "\"}";
    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_cts.Token); }
            catch { return; }
            _ = HandleAsync(client);
        }
    }
    private async Task HandleAsync(TcpClient client)
    {
        using var _ = client;
        try
        {
            var stream = client.GetStream();
            var buf = new byte[4096];
            var got = new StringBuilder();
            while (!got.ToString().Contains("\r\n\r\n"))
            {
                var n = await stream.ReadAsync(buf, _cts.Token);
                if (n == 0) return;
                got.Append(Encoding.ASCII.GetString(buf, 0, n));
                if (got.Length > 8192) return;
            }
            var head = got.ToString();
            var firstLine = head.Split("\r\n")[0];
            if (firstLine.StartsWith("GET /json/list", StringComparison.Ordinal))
            {
                string body;
                lock (_lock) body = "[" + string.Join(",", _targets.Select(TargetJson)) + "]";
                await WriteHttpJsonAsync(stream, body);
                return;
            }
            if (firstLine.StartsWith("PUT /json/new", StringComparison.Ordinal))
            {
                (string, string, bool) created;
                lock (_lock)
                {
                    SawCreateNew = true;
                    created = ("CREATED", "about:blank", true);
                    if (!_targets.Any(t => t.Id == "CREATED")) _targets.Add(created);
                }
                await WriteHttpJsonAsync(stream, TargetJson(created));
                return;
            }
            if (!head.Contains("Upgrade: websocket", StringComparison.OrdinalIgnoreCase)) return;
            // WebSocket handshake.
            var key = "";
            foreach (var line in head.Split("\r\n"))
                if (line.StartsWith("Sec-WebSocket-Key:", StringComparison.OrdinalIgnoreCase))
                    key = line["Sec-WebSocket-Key:".Length..].Trim();
            if (key.Length == 0) return;
            using var sha1 = System.Security.Cryptography.SHA1.Create();
            var accept = Convert.ToBase64String(sha1.ComputeHash(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
            await stream.WriteAsync(Encoding.ASCII.GetBytes(
                "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: " + accept + "\r\n\r\n"), _cts.Token);
            var path = firstLine.Split(' ')[1];
            var targetId = path.StartsWith("/devtools/page/", StringComparison.Ordinal)
                ? path["/devtools/page/".Length..] : "";
            bool pageEnableReplies;
            lock (_lock) pageEnableReplies = _targets.FirstOrDefault(t => t.Id == targetId).PageEnableReplies;
            // Command loop: reply to everything except a swallowed
            // Page.enable on a silent target.
            while (true)
            {
                var frame = await ReadFrameAsync(stream);
                if (frame == null) return;
                var id = 0;
                var method = "";
                try
                {
                    using var doc = JsonDocument.Parse(frame);
                    if (doc.RootElement.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number)
                        id = idEl.GetInt32();
                    if (doc.RootElement.TryGetProperty("method", out var mEl) && mEl.ValueKind == JsonValueKind.String)
                        method = mEl.GetString() ?? "";
                }
                catch { return; }
                if (method == "Page.enable" && !pageEnableReplies) continue; // swallowed — no reply, ever
                var payload = Encoding.UTF8.GetBytes("{\"id\":" + id + ",\"result\":{}}");
                var header = new List<byte> { 0x81 };
                if (payload.Length < 126) header.Add((byte)payload.Length);
                else if (payload.Length <= ushort.MaxValue) { header.Add(126); header.AddRange(BitConverter.GetBytes((ushort)payload.Length).Reverse()); }
                else { header.Add(127); header.AddRange(BitConverter.GetBytes((ulong)payload.Length).Reverse()); }
                await stream.WriteAsync(header.ToArray(), _cts.Token);
                await stream.WriteAsync(payload, _cts.Token);
            }
        }
        catch { /* client went away / server stopping */ }
    }
    private async Task WriteHttpJsonAsync(NetworkStream stream, string body)
    {
        var payload = Encoding.UTF8.GetBytes(body);
        var head = Encoding.ASCII.GetBytes(
            "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: " + payload.Length + "\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(head, _cts.Token);
        await stream.WriteAsync(payload, _cts.Token);
    }
    private async Task<string?> ReadFrameAsync(NetworkStream stream)
    {
        var h = new byte[2];
        if (await ReadExactAsync(stream, h, 2) < 2) return null;
        var masked = (h[1] & 0x80) != 0;
        var len = h[1] & 0x7F;
        long payloadLen = len;
        if (len == 126)
        {
            var ext = new byte[2];
            if (await ReadExactAsync(stream, ext, 2) < 2) return null;
            payloadLen = (ext[0] << 8) | ext[1];
        }
        else if (len == 127)
        {
            var ext = new byte[8];
            if (await ReadExactAsync(stream, ext, 8) < 8) return null;
            payloadLen = BitConverter.ToInt64(ext.Reverse().ToArray(), 0);
        }
        var mask = new byte[4];
        if (masked && await ReadExactAsync(stream, mask, 4) < 4) return null;
        if (payloadLen > 1_000_000) return null;
        var payload = new byte[payloadLen];
        if (await ReadExactAsync(stream, payload, (int)payloadLen) < payloadLen) return null;
        if (masked)
            for (long i = 0; i < payloadLen; i++) payload[i] ^= mask[i % 4];
        return Encoding.UTF8.GetString(payload);
    }
    private async Task<int> ReadExactAsync(NetworkStream stream, byte[] buf, int count)
    {
        var got = 0;
        while (got < count)
        {
            var n = await stream.ReadAsync(buf.AsMemory(got, count - got), _cts.Token);
            if (n == 0) break;
            got += n;
        }
        return got;
    }
    public void Dispose() { _cts.Cancel(); _listener.Stop(); }
}
