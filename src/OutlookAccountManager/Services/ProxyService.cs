using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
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
}

public static class ProxyService
{
    // Countries the user allows for free proxies. Pakistan is NOT in this list.
    public static readonly string[] FreeCountries = { "US", "GB", "BD", "IN" };

    public static string CountryName(string code) => code switch
    {
        "US" => "USA",
        "GB" => "UK",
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
    public static string BuildProxyArg(string host, int port)
    {
        host = (host ?? "").Trim();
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
    public static async Task<bool> TestProxyAsync(ProxyEndpoint endpoint, string? user = null, string? password = null, CancellationToken ct = default, string? probeUrl = null)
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
        catch { return false; }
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
}
