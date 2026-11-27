using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace OutlookAccountManager.Services;

// IP / Proxy selection (v0.04).
//   System — no proxy, the PC's own IP (default).
//   Custom — the user's own proxy (host/port/user/pass; the password lives
//            ONLY in Windows Credential Manager, never in settings or logs).
//   Free — a public free proxy from a free list, filtered by country and
//          connectivity-tested before use.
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
            // Fallback: proxy-list.download — plain "ip:port" lines, country-filtered.
            var fallback = "https://www.proxy-list.download/api/v1/get?type=http&country=" + Uri.EscapeDataString(countryCode);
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

    // Fetch + test for one country (or "Random" = try US, GB, BD, IN in order).
    // Tests up to 10 candidates; returns the first working one, or null when
    // nothing works (caller falls back to System IP with a clear message).
    public static async Task<ProxyEndpoint?> GetWorkingFreeProxyAsync(string countryCode, CancellationToken ct = default)
    {
        var countries = string.Equals(countryCode, "Random", StringComparison.OrdinalIgnoreCase)
            ? FreeCountries
            : new[] { countryCode };
        foreach (var cc in countries)
        {
            if (ct.IsCancellationRequested) return null;
            var list = await FetchFreeProxiesAsync(cc, ct);
            foreach (var candidate in list.Take(10))
            {
                if (ct.IsCancellationRequested) return null;
                if (await TestProxyAsync(candidate, ct: ct)) return candidate;
            }
        }
        return null;
    }
}
