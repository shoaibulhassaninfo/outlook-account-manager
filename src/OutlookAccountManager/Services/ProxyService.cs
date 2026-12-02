using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace OutlookAccountManager.Services;

// IP / Proxy selection (v0.04, fixed v0.05).
//   System — no proxy, the PC's own IP (default).
//   Custom — the user's own proxy (host/port/user/pass; the password lives
//            ONLY in Windows Credential Manager, never in settings or logs).
//   Free — a public free proxy from a free list, filtered by country and
//          connectivity-tested before use.
//
// v0.05 fixes (Shoaib: "Free IP / random proxy kaam nahi kar rahi"):
//   (1) The old fallback source (proxy-list.download) is DEAD (HTTP 502,
//       verified 2026-11-27) — replaced with ProxyScrape v2 (verified
//       live the same day). Geonode stays the primary source.
//   (2) Free proxies are now tested CONCURRENTLY (up to 5 at a time)
//       instead of one-by-one — a fresh proxy is found in seconds, not
//       up to 80s. A dead proxy is never used.
//   (3) GetVisibleIpAsync: the real visible IP + country fetched THROUGH
//       the proxy (ipify + ip-api), so the UI shows the actual IP instead
//       of just the mode name — and a clear error when the proxy is dead.
//
// HONEST LIMIT (also shown in the UI): free proxies are often slow or dead
// and Microsoft may flag signups coming from them — there is no guarantee.
// They are for testing; the reliable routes are System IP or your own proxy.
// Pakistan is EXCLUDED from free-proxy countries by the user's instruction:
// free lists are only ever queried for US / GB / BD / IN (or Random across
// those four), and any PK entry that slips in is filtered out defensively.
public static class ProxyModes
{
    public const string System = "System";
    public const string Custom = "Custom";
    public const string Free = "Free";
    // Per-account override value meaning "use the global IP Mode setting".
    public const string Global = "Global";
}

// Proxy TYPE (v0.25, Item 12): the app assumed HTTP everywhere —
// a SOCKS5 proxy could never be used (no setting, no UI, and the
// connectivity test spoke HTTP to a SOCKS port and declared it
// dead). "Http" (default) keeps every old settings file working.
public static class ProxyTypes
{
    public const string Http = "Http";
    public const string Socks5 = "Socks5";
}

public sealed record ProxyEndpoint(string Host, int Port, string Country);

// One resolved proxy for a single browser open: the --proxy-server value
// (already normalized, never carrying credentials), the login for the
// browser's proxy-auth prompt (answered via BasicAuthenticationRequested,
// never embedded in the flag), the country for display, and FailedMode
// ("Free"/"Custom") when the mode wanted a proxy but none worked — the
// caller then opens on System IP with ONE warning. Arg == null means
// System IP (no proxy at all).
// v0.18 (Item 7): a silent fallback is gone — FailedReason names WHY
// (below) and FailedTarget names the proxy that failed ("host:port",
// "" when nothing was configured), so the warning + the log can say
// exactly what did not apply instead of a generic "proxy not working".
public sealed record ResolvedProxy(string? Arg, string? User, string? Pass, string? Country, string? FailedMode, string? FailedReason = null, string? FailedTarget = null);

// Why a wanted proxy did not apply (v0.18, Item 7). Codes, not text —
// the dialog localizes them (MainWindow.ProxyFailReasonText).
public static class ProxyFailReasons
{
    // Custom mode is on but no host/port was ever saved.
    public const string NotConfigured = "not-configured";
    // The host:port value cannot be normalized into a proxy arg.
    public const string BadFormat = "bad-format";
    // The connectivity test found the proxy dead / unanswering.
    public const string ConnectionTestFailed = "connection-test-failed";
    // The resolution itself threw (settings read, credential read…).
    public const string ResolutionError = "resolution-error";
    // Free mode: no working free proxy could be found or fetched.
    public const string NoWorkingFreeProxy = "no-working-free-proxy";
    // v0.25 (Item 12): the configured proxy is SOCKS5, which the
    // updater/license HttpClient cannot speak — the caller goes
    // direct instead. Browsers CAN use it (flag / Firefox user.js),
    // so this reason is only ever returned by the SYNC resolver.
    public const string UnsupportedType = "unsupported-type";
}

public static class ProxyService
{
    // Countries the user allows for free proxies. Pakistan is NOT in this list.
    public static readonly string[] FreeCountries = { "US", "GB", "BD", "IN" };

    public static string CountryName(string code) => code switch
    {
        "US" => "United States",
        "GB" => "United Kingdom",
        "BD" => "Bangladesh",
        "IN" => "India",
        _ => "Random",
    };

    // Normalize a --proxy-server value for Chromium (WebView2/Edge/Chrome),
    // or null when the value must NEVER be used. Chromium only accepts
    // scheme://host:port with http/https/socks4/socks5, or bare host:port
    // (HTTP). Everything else is dropped by Chromium and the page fails
    // with ERR_NO_SUPPORTED_PROXIES ("no entry in its proxy setting was
    // in a form it can use") — the error is about the FORMAT, not about
    // the proxy being dead (a dead proxy gives ERR_PROXY_CONNECTION_FAILED
    // instead). Rules:
    //   - null/empty/whitespace -> null (no proxy)
    //   - bare "host:port" -> "http://host:port"
    //   - "http://", "https://", "socks4://", "socks5://" + host:port -> kept
    //   - ANY user:pass@ in the value -> REJECTED (Chrome 156+ fails EVERY
    //     page with ERR_NO_SUPPORTED_PROXIES when credentials are embedded
    //     in --proxy-server; the login is answered through the browser's
    //     proxy-auth prompt instead — BrowserWindow.BasicAuthenticationRequested)
    //   - socks5h://, socks4a://, quic://, any other scheme -> rejected
    //   - a trailing slash is stripped; any other path, quotes, spaces,
    //     a second colon, an empty host or a bad port -> rejected
    //   - IPv6 without brackets -> rejected
    // Pure function (no I/O) — covered by the proxy gate test.
    public static string? NormalizeProxyArg(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim();
        if (v.Contains('@') || v.Contains('"') || v.Contains('\'') || v.Contains(' ') || v.Contains('\t')) return null;
        while (v.EndsWith("/", StringComparison.Ordinal)) v = v[..^1];
        string scheme;
        string rest;
        var schemeEnd = v.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd >= 0)
        {
            scheme = v[..schemeEnd].ToLowerInvariant();
            if (scheme is not ("http" or "https" or "socks4" or "socks5")) return null;
            rest = v[(schemeEnd + 3)..];
            if (rest.Contains('/')) return null;
        }
        else
        {
            if (v.Contains('/')) return null;
            scheme = "http";
            rest = v;
        }
        // rest must be host:port (IPv6 in brackets) with an explicit port.
        string host;
        int port;
        if (rest.StartsWith("[", StringComparison.Ordinal))
        {
            var close = rest.IndexOf(']');
            if (close <= 1) return null;
            host = rest[..(close + 1)];
            if (close + 1 >= rest.Length || rest[close + 1] != ':') return null;
            if (!int.TryParse(rest[(close + 2)..], out port)) return null;
            if (!IPAddress.TryParse(host.Trim('[', ']'), out _)) return null;
        }
        else
        {
            var colon = rest.LastIndexOf(':');
            if (colon <= 0 || rest.IndexOf(':') != colon) return null; // no colon, or more than one (bare IPv6)
            host = rest[..colon];
            if (!int.TryParse(rest[(colon + 1)..], out port)) return null;
            if (string.IsNullOrWhiteSpace(host) || host.Any(c => !(char.IsLetterOrDigit(c) || c == '.' || c == '-'))) return null;
        }
        if (port < 1 || port > 65535) return null;
        return scheme + "://" + host + ":" + port;
    }

    // "host:port" for --proxy-server. Credentials are NEVER embedded here:
    // Chrome 156+ fails EVERY page with ERR_NO_SUPPORTED_PROXIES when the
    // flag carries user:pass@ (the old comment claiming Chromium accepts
    // credentials in the proxy URL was wrong for current Chrome/WebView2).
    // An authenticated proxy's login is answered through the browser's
    // proxy-auth prompt (BrowserWindow handles BasicAuthenticationRequested
    // with the stored credentials) — the flag itself carries host and port
    // only. (HttpClient-based code — updater downloads, IP checks — takes
    // credentials separately via WebProxy.Credentials and is unaffected.
    // v0.12: the old BuildHttpClientProxyArg helper (which embedded
    // user:pass@ in a URI) is DELETED — .NET ignores URI userinfo for
    // proxy auth, so that helper was the direct cause of the updater's
    // 407 failure: credentials were in the URL and never sent.)
    public static string BuildProxyArg(string host, int port, string? proxyType = null)
    {
        host = (host ?? "").Trim();
        // v0.25 (Item 12): SOCKS5 proxies need their scheme in the
        // --proxy-server value — a bare host:port is always HTTP to
        // Chromium, and NormalizeProxyArg would force http:// onto a
        // SOCKS port. The type comes from the saved setting (see
        // ProxyTypes); anything else means HTTP, as before.
        if (string.Equals(proxyType, ProxyTypes.Socks5, StringComparison.OrdinalIgnoreCase))
            return "socks5://" + host + ":" + port;
        return host + ":" + port;
    }

    // Fetch free HTTP(S) proxies for one country code ("US"/"GB"/"BD"/"IN").
    // Never throws: on any failure it returns an empty list.
    public static async Task<List<ProxyEndpoint>> FetchFreeProxiesAsync(string countryCode, CancellationToken ct = default)
    {
        var list = new List<ProxyEndpoint>();
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            // Primary: Geonode — structured JSON with a country per proxy.
            var url = "https://proxylist.geonode.com/api/proxy-list?limit=50&page=1&sort_by=lastChecked&sort_type=desc&country="
                + Uri.EscapeDataString(countryCode) + "&protocols=http,https";
            using var resp = await http.GetAsync(url, ct);
            if (resp.IsSuccessStatusCode)
            {
                var json = await resp.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("data", out var data))
                {
                    foreach (var item in data.EnumerateArray())
                    {
                        var ip = item.TryGetProperty("ip", out var ipEl) ? ipEl.GetString() : null;
                        var port = item.TryGetProperty("port", out var portEl) && portEl.TryGetInt32(out var p) ? p : 0;
                        var country = item.TryGetProperty("country", out var cEl) ? cEl.GetString() ?? "" : "";
                        if (string.IsNullOrWhiteSpace(ip) || port <= 0) continue;
                        if (country.Equals("PK", StringComparison.OrdinalIgnoreCase)) continue; // Pakistan excluded
                        list.Add(new ProxyEndpoint(ip.Trim(), port, country));
                    }
                }
            }
            if (list.Count > 0) return list;
            // Fallback: ProxyScrape v2 — plain "ip:port" lines,
            // country-filtered. (The old fallback, proxy-list.download,
            // is DEAD — HTTP 502, verified 2026-11-27.)
            var fallback = "https://api.proxyscrape.com/v2/?request=getproxies&protocol=http&timeout=10000&country="
                + Uri.EscapeDataString(countryCode) + "&anonymity=all&ssl=all";
            using var resp2 = await http.GetAsync(fallback, ct);
            if (resp2.IsSuccessStatusCode)
            {
                var text = await resp2.Content.ReadAsStringAsync(ct);
                foreach (var line in text.Split('\n'))
                {
                    var parts = line.Trim().Split(':');
                    if (parts.Length != 2) continue;
                    if (!int.TryParse(parts[1], out var port) || port <= 0) continue;
                    if (string.IsNullOrWhiteSpace(parts[0])) continue;
                    list.Add(new ProxyEndpoint(parts[0].Trim(), port, countryCode));
                }
            }
        }
        catch { /* network trouble -> empty list, caller falls back to System IP */ }
        return list;
    }

    // Connectivity test: can this proxy actually reach the internet?
    // GET through the proxy with an 8s timeout. Never throws — false
    // on any failure.
    // v0.18 (Item 7): the probe TARGET matters — a proxy that reaches
    // ipify may still be blocked for Microsoft. A Custom proxy is
    // probed against the ACTUAL signup host (signup.live.com); any
    // HTTP answer there proves the proxy carries traffic, so any
    // status counts (except 407 — a proxy demanding auth the user
    // did not provide is not carrying traffic). The default probe
    // (ipify, used for Free proxies) still requires 2xx, as before.
    // v0.25 (Item 12): (a) SOCKS5 speaks no HTTP — the old code built
    // WebProxy("http://host:port") for EVERY proxy, so a live SOCKS5
    // proxy always failed this test and the app fell back to System
    // IP before any browser opened. SOCKS5 gets a real SOCKS5
    // handshake (TestSocks5ProxyAsync) instead. (b) ONE 8s attempt
    // declared slow-but-live proxies dead — retry ONCE, but only on
    // a timeout; a fast refusal / 407 is a real failure, not slowness.
    public static async Task<bool> TestProxyAsync(ProxyEndpoint endpoint, string? user = null, string? password = null, CancellationToken ct = default, string? probeUrl = null, string? proxyType = null)
    {
        if (string.Equals(proxyType, ProxyTypes.Socks5, StringComparison.OrdinalIgnoreCase))
        {
            var probe = string.IsNullOrEmpty(probeUrl) ? "https://api.ipify.org/" : probeUrl;
            var probeHost = "api.ipify.org";
            try { probeHost = new Uri(probe).Host; } catch { }
            return await TestSocks5ProxyAsync(endpoint.Host, endpoint.Port, user, password, probeHost, 443, ct);
        }
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                var proxy = new WebProxy($"http://{endpoint.Host}:{endpoint.Port}");
                if (!string.IsNullOrEmpty(user))
                    proxy.Credentials = new NetworkCredential(user, password ?? "");
                using var handler = new HttpClientHandler { Proxy = proxy, UseProxy = true };
                using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8) };
                var url = string.IsNullOrEmpty(probeUrl) ? "https://api.ipify.org?format=json" : probeUrl;
                using var resp = await http.GetAsync(url, ct);
                if (probeUrl != null) return resp.StatusCode != HttpStatusCode.ProxyAuthenticationRequired;
                return resp.IsSuccessStatusCode;
            }
            catch (Exception ex) when (attempt == 0 && IsTimeoutLike(ex) && !ct.IsCancellationRequested)
            {
                // Slow proxy — one retry; a fast failure is not retried.
            }
            catch { return false; }
        }
        return false;
    }

    // A timeout (not a refusal / 407 / bad host): HttpClient surfaces
    // its own 8s timeout as TaskCanceledException (inner
    // TimeoutException), and TcpClient as TimeoutException. A caller
    // cancelling the token is NOT a timeout. Internal so the linked
    // test project can cover it (same pattern as LicenseTest).
    internal static bool IsTimeoutLike(Exception ex) => ex is TimeoutException
        || ex is TaskCanceledException;

    // Pure SOCKS5 message builders / parsers (v0.25, Item 12):
    // factored out of TestSocks5ProxyAsync so the protocol bytes are
    // unit-testable without a socket (tests/ProxySocksTest) — this
    // sandbox blocks loopback TCP, so no fake server can run here.
    internal static byte[] BuildSocks5Greeting(bool hasAuth) =>
        new byte[] { 0x05, 0x01, (byte)(hasAuth ? 0x02 : 0x00) };

    internal static byte[] BuildSocks5AuthRequest(string user, string? password)
    {
        var u = Encoding.UTF8.GetBytes(user ?? "");
        var p = Encoding.UTF8.GetBytes(password ?? "");
        var auth = new byte[3 + u.Length + p.Length];
        auth[0] = 0x01;
        auth[1] = (byte)u.Length;
        Array.Copy(u, 0, auth, 2, u.Length);
        auth[2 + u.Length] = (byte)p.Length;
        Array.Copy(p, 0, auth, 3 + u.Length, p.Length);
        return auth;
    }

    internal static byte[] BuildSocks5ConnectRequest(string host, int port)
    {
        var hostBytes = Encoding.UTF8.GetBytes(host);
        var req = new byte[7 + hostBytes.Length];
        req[0] = 0x05;
        req[1] = 0x01;
        req[2] = 0x00;
        req[3] = 0x03;
        req[4] = (byte)hostBytes.Length;
        Array.Copy(hostBytes, 0, req, 5, hostBytes.Length);
        req[5 + hostBytes.Length] = (byte)(port >> 8);
        req[6 + hostBytes.Length] = (byte)(port & 0xFF);
        return req;
    }

    // Method-selection reply: true when the server picked a method we
    // can speak (0x00 no-auth, or 0x02 user/pass when we HAVE a user);
    // needsAuth tells the caller whether to send credentials.
    internal static bool TryParseSocks5MethodReply(byte[]? reply, bool hasAuth, out bool needsAuth)
    {
        needsAuth = false;
        if (reply == null || reply.Length < 2 || reply[0] != 0x05) return false;
        if (reply[1] == 0x00) return true;
        if (reply[1] == 0x02 && hasAuth) { needsAuth = true; return true; }
        return false;
    }

    // CONNECT reply header (first 4 bytes): true only on REP 0x00;
    // restBytes is how many more bytes the bound address takes
    // (ATYP 0x01 IPv4 = 6, 0x04 IPv6 = 18, 0x03 domain = -1, meaning
    // "read one length byte, then that many + 2").
    internal static bool TryParseSocks5ConnectReply(byte[]? header, out int restBytes)
    {
        restBytes = 0;
        if (header == null || header.Length < 4 || header[0] != 0x05 || header[1] != 0x00) return false;
        switch (header[3])
        {
            case 0x01: restBytes = 6; return true;
            case 0x04: restBytes = 18; return true;
            case 0x03: restBytes = -1; return true;
            default: return false;
        }
    }

    // SOCKS5 liveness test (v0.25, Item 12): a real SOCKS5 handshake
    // + CONNECT to the probe host — proves the proxy answers, the
    // login works, and it can reach the signup host. HttpClient
    // cannot speak SOCKS, so this is raw TCP (no NuGet). Never
    // throws; false on any failure. 8s per attempt, one retry on
    // timeout only (same slow-proxy rule as the HTTP test).
    public static async Task<bool> TestSocks5ProxyAsync(string host, int port, string? user, string? password, string probeHost, int probePort = 443, CancellationToken ct = default)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
                var token = linked.Token;
                using var client = new TcpClient();
                await client.ConnectAsync(host, port, token);
                var stream = client.GetStream();
                var hasAuth = !string.IsNullOrEmpty(user);
                // Greeting: VER 0x05, NMETHODS 0x01, METHOD (0x00
                // no-auth, 0x02 user/pass).
                await stream.WriteAsync(BuildSocks5Greeting(hasAuth), token);
                var greet = await ReadExactAsync(stream, 2, token);
                if (!TryParseSocks5MethodReply(greet, hasAuth, out var needsAuth)) return false;
                if (needsAuth)
                {
                    await stream.WriteAsync(BuildSocks5AuthRequest(user!, password), token);
                    var authResp = await ReadExactAsync(stream, 2, token);
                    if (authResp == null || authResp[0] != 0x01 || authResp[1] != 0x00) return false;
                }
                // CONNECT: VER 0x05, CMD 0x01, RSV 0x00, ATYP 0x03
                // (domain), LEN + host + port.
                await stream.WriteAsync(BuildSocks5ConnectRequest(probeHost, probePort), token);
                var resp = await ReadExactAsync(stream, 4, token);
                if (!TryParseSocks5ConnectReply(resp, out var rest)) return false;
                // Skip the bound address (ATYP 0x01 = 4 bytes, 0x03 =
                // 1 + length, 0x04 = 16) + 2 port bytes.
                if (rest == -1)
                {
                    var len = await ReadExactAsync(stream, 1, token);
                    if (len == null) return false;
                    rest = len[0] + 2;
                }
                _ = await ReadExactAsync(stream, rest, token);
                return true;
            }
            catch (Exception ex) when (attempt == 0 && IsTimeoutLike(ex) && !ct.IsCancellationRequested)
            {
                // Slow proxy — one retry.
            }
            catch { return false; }
        }
        return false;
    }

    private static async Task<byte[]?> ReadExactAsync(NetworkStream stream, int count, CancellationToken ct)
    {
        var buf = new byte[count];
        var read = 0;
        while (read < count)
        {
            var n = await stream.ReadAsync(buf.AsMemory(read, count - read), ct);
            if (n == 0) return null;
            read += n;
        }
        return buf;
    }

    // The REAL visible IP + country, fetched through the given proxy
    // (or direct when proxyArg is null = System IP). Uses api.ipify.org
    // for the IP and ip-api.com for the country, both through the same
    // proxy. Returns null when the proxy is dead / unreachable — never
    // throws, and never returns a fake "System IP" for a dead proxy.
    public static async Task<(string Ip, string Country)?> GetVisibleIpAsync(string? proxyArg, string? user = null, string? password = null, CancellationToken ct = default)
    {
        try
        {
            using var handler = new HttpClientHandler();
            if (!string.IsNullOrWhiteSpace(proxyArg))
            {
                // v0.25 (Item 12): HttpClient cannot fetch through a
                // SOCKS proxy — and the old code built
                // "http://socks5://host:port" here (a malformed URI).
                // SOCKS liveness is proven by TestSocks5ProxyAsync;
                // the status display uses that instead of this fetch.
                if (proxyArg.TrimStart().StartsWith("socks5://", StringComparison.OrdinalIgnoreCase)) return null;
                var proxyUri = proxyArg.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                    ? proxyArg
                    : "http://" + proxyArg.Trim();
                var proxy = new WebProxy(proxyUri);
                if (!string.IsNullOrEmpty(user))
                    proxy.Credentials = new NetworkCredential(user, password ?? "");
                handler.Proxy = proxy;
                handler.UseProxy = true;
            }
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8) };
            using var resp = await http.GetAsync("https://api.ipify.org?format=json", ct);
            if (!resp.IsSuccessStatusCode) return null;
            var json = await resp.Content.ReadAsStringAsync(ct);
            string? ip = null;
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("ip", out var ipEl)) ip = ipEl.GetString();
            }
            catch { }
            if (string.IsNullOrWhiteSpace(ip)) return null;
            string country = "";
            try
            {
                using var resp2 = await http.GetAsync("https://ip-api.com/json/" + Uri.EscapeDataString(ip) + "?fields=countryCode", ct);
                if (resp2.IsSuccessStatusCode)
                {
                    var json2 = await resp2.Content.ReadAsStringAsync(ct);
                    using var doc2 = JsonDocument.Parse(json2);
                    if (doc2.RootElement.TryGetProperty("countryCode", out var cEl)) country = cEl.GetString() ?? "";
                }
            }
            catch { /* country is nice-to-have; the IP is the proof */ }
            return (ip.Trim(), country);
        }
        catch { return null; }
    }

    // Fetch + test for one country (or "Random" = try US, GB, BD, IN in order).
    // Candidates are tested CONCURRENTLY (up to 5 at a time); returns the
    // first working one, or null when nothing works (caller falls back to
    // System IP with a clear message).
    public static async Task<ProxyEndpoint?> GetWorkingFreeProxyAsync(string countryCode, CancellationToken ct = default)
    {
        var found = await GetWorkingFreeProxiesAsync(countryCode, 1, ct);
        return found.Count > 0 ? found[0] : null;
    }

    // Same as GetWorkingFreeProxyAsync, but returns up to `count` working
    // proxies — so a bulk batch can give each window its OWN proxy instead
    // of sharing one (or re-testing the same dead one per entry).
    public static async Task<List<ProxyEndpoint>> GetWorkingFreeProxiesAsync(string countryCode, int count, CancellationToken ct = default)
    {
        var working = new List<ProxyEndpoint>();
        if (count <= 0) count = 1;
        var countries = string.Equals(countryCode, "Random", StringComparison.OrdinalIgnoreCase)
            ? FreeCountries
            : new[] { countryCode };
        foreach (var cc in countries)
        {
            if (ct.IsCancellationRequested) return working;
            var list = await FetchFreeProxiesAsync(cc, ct);
            // Test up to 12 candidates, 5 at a time; keep order (fastest
            // responders first is fine, but the list order is the freshest).
            var candidates = list.Take(12).ToList();
            var gate = new SemaphoreSlim(5);
            var tasks = candidates.Select(async cand =>
            {
                await gate.WaitAsync(ct);
                try { return await TestProxyAsync(cand, ct: ct) ? cand : null; }
                finally { gate.Release(); }
            }).ToList();
            var results = await Task.WhenAll(tasks);
            foreach (var ok in results)
            {
                if (ok != null && working.Count < count) working.Add(ok);
            }
            if (working.Count >= count) return working;
        }
        return working;
    }

    // --- Block ledger (v0.27, Item 3 extension) --------------------
    // Shoaib's own test: the same custom proxy kept blocking while a
    // VPN IP worked — a datacenter/shared proxy IP has a bad
    // reputation with Microsoft, so signups from it get blocked. The
    // app cannot prove an IP is "datacenter" from here (no IP-intel
    // service), so the ledger records what IS provable: which proxy
    // targets Microsoft actually blocked, and how many times. A target
    // with >= 1 block is FLAGGED: the next creation on it warns the
    // user (Roman Urdu, log + one dialog per session) and a blocked
    // row never retries on it. The key is "host:port" ONLY — never a
    // username, password, or full proxy URL. File: %LocalAppData%\
    // OutlookAccountManager\proxy-blocks.json (best effort, never throws).
    private static readonly string BlockLedgerPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OutlookAccountManager", "proxy-blocks.json");
    private static readonly object BlockLedgerLock = new();

    // "scheme://host:port" or "host:port" -> "host:port" (lowercased
    // host). "" when nothing usable is there — a bad target is never
    // recorded under a garbage key.
    public static string BlockLedgerKey(string? proxyArgOrTarget)
    {
        try
        {
            var v = (proxyArgOrTarget ?? "").Trim();
            if (v.Length == 0) return "";
            var schemeEnd = v.IndexOf("://", StringComparison.Ordinal);
            if (schemeEnd >= 0) v = v[(schemeEnd + 3)..];
            var at = v.IndexOf('@');
            if (at >= 0) v = v[(at + 1)..]; // never keep userinfo
            var slash = v.IndexOf('/');
            if (slash >= 0) v = v[..slash];
            var colon = v.LastIndexOf(':');
            if (colon <= 0) return "";
            var host = v[..colon].Trim().Trim('[', ']').ToLowerInvariant();
            var port = v[(colon + 1)..].Trim();
            if (host.Length == 0 || !int.TryParse(port, out var p) || p <= 0 || p > 65535) return "";
            return host + ":" + p;
        }
        catch { return ""; }
    }

    private static Dictionary<string, (int Blocks, string LastBlockUtc)> ReadBlockLedger()
    {
        var out_ = new Dictionary<string, (int, string)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(BlockLedgerPath)) return out_;
            using var doc = JsonDocument.Parse(File.ReadAllText(BlockLedgerPath));
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return out_;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                var key = BlockLedgerKey(prop.Name);
                if (key.Length == 0) continue;
                var blocks = 0;
                var last = "";
                if (prop.Value.ValueKind == JsonValueKind.Object)
                {
                    if (prop.Value.TryGetProperty("blocks", out var b) && b.ValueKind == JsonValueKind.Number) blocks = b.GetInt32();
                    if (prop.Value.TryGetProperty("lastBlockUtc", out var l) && l.ValueKind == JsonValueKind.String) last = l.GetString() ?? "";
                }
                out_[key] = (blocks, last);
            }
        }
        catch { /* a corrupt ledger reads as empty — never a crash */ }
        return out_;
    }

    // Record one Microsoft block against a proxy target. No-op on a
    // bad/empty target. Thread-safe; file write is best effort.
    public static void RecordProxyBlock(string? proxyArgOrTarget)
    {
        var key = BlockLedgerKey(proxyArgOrTarget);
        if (key.Length == 0) return;
        lock (BlockLedgerLock)
        {
            try
            {
                var ledger = ReadBlockLedger();
                var prev = ledger.TryGetValue(key, out var cur) ? cur.Blocks : 0;
                ledger[key] = (prev + 1, DateTime.UtcNow.ToString("o"));
                Directory.CreateDirectory(Path.GetDirectoryName(BlockLedgerPath)!);
                using var ms = new MemoryStream();
                using (var w = new Utf8JsonWriter(ms))
                {
                    w.WriteStartObject();
                    foreach (var kv in ledger)
                    {
                        w.WritePropertyName(kv.Key);
                        w.WriteStartObject();
                        w.WriteNumber("blocks", kv.Value.Blocks);
                        w.WriteString("lastBlockUtc", kv.Value.LastBlockUtc);
                        w.WriteEndObject();
                    }
                    w.WriteEndObject();
                }
                File.WriteAllText(BlockLedgerPath, Encoding.UTF8.GetString(ms.ToArray()));
            }
            catch { /* ledger is diagnostic — never break a creation */ }
        }
    }

    public static int ProxyBlockCount(string? proxyArgOrTarget)
    {
        var key = BlockLedgerKey(proxyArgOrTarget);
        if (key.Length == 0) return 0;
        lock (BlockLedgerLock)
        {
            return ReadBlockLedger().TryGetValue(key, out var cur) ? cur.Blocks : 0;
        }
    }

    // True when Microsoft blocked at least one signup on this target.
    public static bool IsProxyFlagged(string? proxyArgOrTarget) => ProxyBlockCount(proxyArgOrTarget) > 0;
}
