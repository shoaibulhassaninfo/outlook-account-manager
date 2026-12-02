using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace OutlookAccountManager.Services;

// v0.43 (Item 15): IP-country auto-detect. Microsoft detects the
// country from the IP the signup runs on — so the tool detects the
// country from that SAME IP and uses it as the account's country.
//
// Lookup service: ip-api.com free tier, HTTP (NOT HTTPS — verified
// 2026-12-01 from this machine: https://ip-api.com/json/8.8.8.8
// answers {"status":"fail"} while http:// answers success with
// countryCode "US"). One bare GET to the lookup URL, no IP in the
// URL — the service geolocates the connection's egress IP, which
// is the whole point. PRIVACY: no account data is ever sent — no
// email, name, or account fields in the request, only the egress
// IP the service must see to geolocate. The lookup is also why
// ProxyService.GetVisibleIpAsync's country is always empty on the
// free tier (it calls the HTTPS endpoint) — that pre-existing path
// is left untouched; this service is the one the creation flow uses.
//
// Per-IP-mode behaviour (the detection must reflect the IP the
// BROWSER will actually use):
//   System IP / VPN -> lookup direct (no proxy arg).
//   Apni Proxy      -> lookup THROUGH that proxy (HTTP(S) only —
//                      HttpClient cannot speak SOCKS5, so a SOCKS5
//                      proxy yields no detection, never a fake one).
//   Free IP         -> the proxy list's country for the chosen
//                      proxy (already known — no lookup needed).
// Fallback: detection fails (timeout / error / SOCKS / a country
// the form does not offer) -> the manual/default country (United States) is
// used and the UI says so plainly. Creation is NEVER blocked on a
// failed lookup. Detected countries are cached per session; a new
// IP mode (new cache key) re-detects.
//
// Pure C# (no WPF) so the IpCountryTest project links this file
// directly and drives it with a stubbed lookup — no real network
// in tests.
public static class IpCountryService
{
    // The free ip-api.com endpoint. Only the fields the tool needs:
    // status (must be "success") + the 2-letter countryCode.
    public const string LookupUrl = "http://ip-api.com/json/?fields=status,countryCode";

    // ~5 s timeout, per the item-15 spec (enforced on the HTTP call
    // AND on the linked cancellation token below).
    public static readonly TimeSpan LookupTimeout = TimeSpan.FromSeconds(5);

    public const string DefaultCountry = "United States";

    // The display names the Create/Bulk country combos offer. A
    // detected code outside this table (e.g. DE) cannot be the
    // account's country — the fallback (United States) applies with a note.
    public static readonly IReadOnlyDictionary<string, string> CodeToDisplay = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["US"] = "United States",
        ["GB"] = "United Kingdom",
        ["CA"] = "Canada",
        ["AU"] = "Australia",
        ["IE"] = "Ireland",
        ["NZ"] = "New Zealand",
        ["BD"] = "Bangladesh",
        ["IN"] = "India",
    };

    public static string? DisplayNameForCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        return CodeToDisplay.TryGetValue(code.Trim(), out var name) ? name : null;
    }

    // Source: "lookup" (ip-api), "free-proxy" (proxy list country),
    // "manual" (fallback — the lookup returned a country the form
    // does not offer; Note is "unsupported:XX"). A null result means
    // no detection at all (lookup failed / SOCKS / Free-Random) and
    // the caller keeps the manual/default country.
    public sealed record DetectedCountry(string DisplayName, string Source, string? Note);

    // Injectable lookup for tests: (proxyArg, user, pass, ct) -> the
    // 2-letter country code, or null when it cannot be determined.
    // The default is the real HTTP lookup below. Tests replace it
    // with a stub and restore it afterwards.
    public static Func<string?, string?, string?, CancellationToken, Task<string?>> LookupCountryCodeAsync = DefaultLookupCountryCodeAsync;

    public static async Task<string?> DefaultLookupCountryCodeAsync(string? proxyArg, string? user, string? password, CancellationToken ct)
    {
        try
        {
            // HttpClient cannot fetch through a SOCKS proxy — return
            // null (no detection) instead of a wrong country. The
            // caller falls back to the manual/default country.
            if (!string.IsNullOrWhiteSpace(proxyArg) && proxyArg.TrimStart().StartsWith("socks5://", StringComparison.OrdinalIgnoreCase)) return null;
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
            using var http = new HttpClient(handler) { Timeout = LookupTimeout };
            using var resp = await http.GetAsync(LookupUrl, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var json = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("status", out var st) || st.GetString() != "success") return null;
            if (!doc.RootElement.TryGetProperty("countryCode", out var cEl)) return null;
            var code = cEl.GetString();
            return string.IsNullOrWhiteSpace(code) ? null : code.Trim().ToUpperInvariant();
        }
        catch { return null; }
    }

    // Per-session cache keyed by (mode | proxyArg | user). A failed
    // lookup (null) is cached too — the fallback is the manual
    // country anyway, and a new IP mode (new key) re-detects.
    private static readonly Dictionary<string, DetectedCountry?> _cache = new(StringComparer.OrdinalIgnoreCase);
    public static void ClearCache() { lock (_cache) _cache.Clear(); }

    // Form-display detection. mode is the EFFECTIVE IP mode
    // ("System"/"Custom"/"Free" — "Global" already resolved by the
    // caller). freeCountry is the Free-IP country preference
    // ("Random"/"US"/"GB"/"BD"/"IN") or null when not Free.
    public static async Task<DetectedCountry?> DetectAsync(string? mode, string? proxyArg, string? proxyUser, string? proxyPass, string? freeCountry, CancellationToken ct = default)
    {
        mode = string.IsNullOrWhiteSpace(mode) ? "System" : mode.Trim();
        if (mode.Equals("Free", StringComparison.OrdinalIgnoreCase))
        {
            // The proxy list's country is already known — no lookup.
            if (!string.IsNullOrWhiteSpace(freeCountry) && !freeCountry.Equals("Random", StringComparison.OrdinalIgnoreCase)
                && DisplayNameForCode(freeCountry) is string freeName)
                return new DetectedCountry(freeName, "free-proxy", null);
            return null; // Random: unknown until a proxy is resolved at Start.
        }
        var key = mode + "|" + (proxyArg ?? "") + "|" + (proxyUser ?? "");
        lock (_cache) { if (_cache.TryGetValue(key, out var hit)) return hit; }
        DetectedCountry? result = null;
        string? code = null;
        try
        {
            using var timeout = new CancellationTokenSource(LookupTimeout);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
            code = await LookupCountryCodeAsync(proxyArg, proxyUser, proxyPass, linked.Token);
        }
        catch
        {
            // A throwing lookup is a failed lookup: the caller keeps
            // the manual/default country. Detection never throws —
            // creation must never block on it.
            code = null;
        }
        if (!string.IsNullOrWhiteSpace(code) && DisplayNameForCode(code) is string name)
            result = new DetectedCountry(name, "lookup", null);
        else if (!string.IsNullOrWhiteSpace(code))
            result = new DetectedCountry(DefaultCountry, "manual", "unsupported:" + code.Trim().ToUpperInvariant());
        // Lookup failure (null code): result stays null — the caller
        // keeps the manual/default country.
        lock (_cache) _cache[key] = result;
        return result;
    }

    // Start-time resolution: the resolved proxy is known here.
    // resolvedCountry is ResolvedProxy.Country (the Free proxy list
    // country, or null). A null proxy arg means the browser goes
    // direct (proxy failed / not configured) — the mode is treated
    // as System so the lookup matches the IP actually used.
    public static async Task<DetectedCountry?> DetectForStartAsync(string? mode, string? proxyArg, string? proxyUser, string? proxyPass, string? resolvedCountry, string? freeCountry, CancellationToken ct = default)
    {
        mode = string.IsNullOrWhiteSpace(mode) ? "System" : mode.Trim();
        if (mode.Equals("Free", StringComparison.OrdinalIgnoreCase))
        {
            var c = string.IsNullOrWhiteSpace(resolvedCountry) ? freeCountry : resolvedCountry;
            if (!string.IsNullOrWhiteSpace(c) && !c.Equals("Random", StringComparison.OrdinalIgnoreCase)
                && DisplayNameForCode(c) is string freeName)
                return new DetectedCountry(freeName, "free-proxy", null);
            return null;
        }
        if (string.IsNullOrWhiteSpace(proxyArg)) mode = "System";
        return await DetectAsync(mode, proxyArg, proxyUser, proxyPass, null, ct);
    }
}
