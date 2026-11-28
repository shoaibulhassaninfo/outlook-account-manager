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

    // "host:port" for --proxy-server, or "http://user:pass@host:port" when the
    // proxy needs credentials (credentials are URL-encoded). Chromium-based
    // browsers (Edge/Chrome/WebView2) accept credentials in the proxy URL;
    // some builds still show a proxy-auth prompt once per session instead.
    public static string BuildProxyArg(string host, int port, string? user = null, string? password = null)
    {
        host = (host ?? "").Trim();
        if (string.IsNullOrEmpty(user)) return host + ":" + port;
        return "http://" + Uri.EscapeDataString(user) + ":" + Uri.EscapeDataString(password ?? "") + "@" + host + ":" + port;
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
    // GET https://api.ipify.org through the proxy with an 8s timeout.
    // Never throws — false on any failure.
    public static async Task<bool> TestProxyAsync(ProxyEndpoint endpoint, string? user = null, string? password = null, CancellationToken ct = default)
    {
        try
        {
            var proxy = new WebProxy($"http://{endpoint.Host}:{endpoint.Port}");
            if (!string.IsNullOrEmpty(user))
                proxy.Credentials = new NetworkCredential(user, password ?? "");
            using var handler = new HttpClientHandler { Proxy = proxy, UseProxy = true };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8) };
            using var resp = await http.GetAsync("https://api.ipify.org?format=json", ct);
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
