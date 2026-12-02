using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using OutlookAccountManager.Models;

namespace OutlookAccountManager.Services;

// License / activation system (v0.20, Shoaib 2026-11-29).
//
// The desktop app talks to Shoaib's Supabase project ONLY through the
// four SECURITY DEFINER RPCs below — direct table reads are BLOCKED
// by Row Level Security (anon gets 401 on the tables, by design).
// The publishable (anon) key below is a PUBLIC client key by design
// (same key a Supabase web app ships in the browser); it is NOT a
// secret. There is NO service_role key anywhere in this codebase —
// never add one: it would bypass RLS for everyone who decompiles it.
//
// Flow (FORAN LOCK — his explicit decision, no grace, no auto free
// key): on launch the app validates the stored key online. No stored
// key, or a revoked/expired/unbound key, means the activation window
// FIRST and no tab or function works until a key activates. Offline
// the app only trusts a cached activation younger than 7 days; older
// than that it asks for a key again (which needs internet).
//
// v0.21 (Item 4) — the license client follows the app's IP Mode
// (proxy) setting instead of always going direct: Shoaib's internet
// was connected, yet activation said "No internet", because the old
// client bypassed the proxy entirely while his traffic goes through
// one. System = the system proxy (default handler); Custom = his
// configured host/port + Credential Manager credentials; Free = a
// tested working free proxy (same selection as the browser path).
// A failure now reports its REAL cause (timeout / dns / proxy_auth
// / tls / server / connect_failed / network) — "offline" is returned
// ONLY when no network interface is up at all. One retry on
// transient failures; 30 s per attempt (slow network, Pakistan ->
// Supabase).
//
// The activated KEY lives ONLY in Windows Credential Manager
// (target OutlookAccountManager:license) — never in the database,
// never in settings.json, never in logs. The hardware id is a SHA256
// hash of local machine identifiers — the raw identifiers never
// leave the machine, so no PII is sent to Supabase.
public sealed class LicenseService
{
    public const string ProjectUrl = "https://yqfkynhbwlxjslyetdpt.supabase.co";

    // Publishable (anon) key — public by design, embedded in the app
    // exactly like a Supabase web app embeds it in the browser.
    // NEVER replace this with the service_role key.
    public const string AnonKey = "sb_publishable_HV2s28Rhj-9tLZ140Rezrg_-_jfCDm2";

    // Offline grace (his design): a cached activation younger than
    // this is trusted when the network is down; older must re-check.
    public static readonly TimeSpan OfflineGrace = TimeSpan.FromDays(7);

    // Request timeout (v0.21, Item 4): 15 s was too short on a slow
    // network (Pakistan -> Supabase) — 30 s per attempt, one retry
    // on transient failures (see CallRpcAsync).
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    // Connection-test timeout (v0.22): the activation window's
    // "Test connection" button tries three routes — 10 s each keeps
    // the worst case at 30 s total instead of 90 s.
    public static readonly TimeSpan ConnectionTestTimeout = TimeSpan.FromSeconds(10);

    // The app's live settings (IP Mode + proxy fields). Wired by
    // MainWindow once at startup; null in tests / before wiring
    // means System mode (default handler, system proxy).
    public Func<AppSettings>? SettingsProvider { get; set; }
    public sealed record LicenseResult(bool Ok, string Reason, int DeviceLimit, int DevicesUsed, DateTime? ExpiresAt, string LicenseId, string Detail = "");
    public sealed record LicenseCheck(bool Activated, string Reason, bool Offline, DateTime? ExpiresAt, string LicenseId, string Detail = "");
    public sealed record StoredActivation(string Key, string LicenseId, DateTime ValidatedUtc, DateTime? ExpiresAt, int DeviceLimit, int DevicesUsed);
    public sealed record DeactivateResult(bool Ok, string Reason, string Detail = "");

    // One route of the multi-route fallback (v0.22): Key is
    // "configured" | "system" | "direct"; Mode is the IP Mode of the
    // configured route ("System" / "Custom" / "Free"), "" otherwise.
    internal sealed record RouteHandler(string Key, string Mode, HttpClientHandler Handler);
    // One line of the connection test: the route, whether the server
    // answered, and the mapped reason + sanitized detail on failure.
    public sealed record RouteTestResult(string RouteKey, string Mode, bool Ok, string Reason, string Detail);

    // The sanitized detail of the last failed RPC chain (route name +
    // real exception text, proxy credentials stripped — see
    // SanitizeDetail). Read by the activation window + the license
    // log after a failed ActivateAsync / ValidateAsync.
    public string LastFailureDetail { get; private set; } = "";
    public string LastFailureRoute { get; private set; } = "";
    // True when the last RPC chain tried EVERY route and all failed
    // (v0.22): the window + log then show the firewall hint — if the
    // browser reaches Supabase but no app route does, Windows
    // Firewall / antivirus is the likely blocker. The app never
    // touches the firewall itself; it only says what to allow.
    public bool LastAllRoutesFailed { get; private set; }

    private static string _hardwareId = "";

    // Hardware id: SHA256 of (machine GUID + sorted MAC addresses).
    // Stable across reboots; the raw values never leave the machine.
    public static string HardwareId()
    {
        if (!string.IsNullOrEmpty(_hardwareId)) return _hardwareId;
        _hardwareId = ComputeHardwareId(ReadMachineGuid(), ReadMacs());
        return _hardwareId;
    }

    // Pure function (testable without Windows APIs): hash the inputs.
    internal static string ComputeHardwareId(string machineGuid, string[] macs)
    {
        var input = (machineGuid ?? "") + "|" + string.Join(",", (macs ?? Array.Empty<string>()).OrderBy(m => m, StringComparer.Ordinal));
        if (string.IsNullOrWhiteSpace(input.Replace("|", "").Replace(",", "")))
            input = "fallback|" + Environment.MachineName + "|" + Environment.UserName;
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input))).ToLowerInvariant();
    }

    private static string ReadMachineGuid()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            return key?.GetValue("MachineGuid")?.ToString() ?? "";
        }
        catch { return ""; }
    }

    private static string[] ReadMacs()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up
                    && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .Select(n => n.GetPhysicalAddress().ToString())
                .Where(m => !string.IsNullOrEmpty(m))
                .ToArray();
        }
        catch { return Array.Empty<string>(); }
    }

    public static string DeviceName() => Environment.MachineName;

    // Key shape: OAM-XXXX-XXXX-XXXX (dashboard generates exactly this).
    public static bool IsKeyShape(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;
        return Regex.IsMatch(key.Trim(), @"^OAM-[A-Z0-9]{4}-[A-Z0-9]{4}-[A-Z0-9]{4}$", RegexOptions.IgnoreCase);
    }

    public static string NormalizeKey(string key) => key.Trim().ToUpperInvariant();

    // Cached activation younger than the offline grace?
    public static bool IsCacheFresh(DateTime validatedUtc, DateTime now) =>
        validatedUtc <= now && (now - validatedUtc) <= OfflineGrace;

    public StoredActivation? ReadStored()
    {
        try
        {
            var json = CredentialService.ReadLicense();
            if (string.IsNullOrWhiteSpace(json)) return null;
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            return new StoredActivation(
                r.GetProperty("key").GetString() ?? "",
                r.TryGetProperty("licenseId", out var lid) ? lid.GetString() ?? "" : "",
                r.TryGetProperty("validatedUtc", out var vu) && DateTime.TryParse(vu.GetString(), out var vdt) ? vdt : DateTime.MinValue,
                r.TryGetProperty("expiresAt", out var ea) && DateTime.TryParse(ea.GetString(), out var edt) ? edt : null,
                r.TryGetProperty("deviceLimit", out var dl) ? dl.GetInt32() : 0,
                r.TryGetProperty("devicesUsed", out var du) ? du.GetInt32() : 0);
        }
        catch { return null; }
    }

    private void SaveStored(string key, string licenseId, DateTime validatedUtc, DateTime? expiresAt, int deviceLimit, int devicesUsed)
    {
        var json = JsonSerializer.Serialize(new
        {
            key,
            licenseId,
            validatedUtc = validatedUtc.ToString("o"),
            expiresAt = expiresAt?.ToString("o"),
            deviceLimit,
            devicesUsed
        });
        CredentialService.SaveLicense(json);
    }

    // Activate a key on THIS device (binds the hardware id server-side).
    public async Task<LicenseResult> ActivateAsync(string rawKey)
    {
        var key = NormalizeKey(rawKey ?? "");
        if (!IsKeyShape(key)) return new LicenseResult(false, "invalid_shape", 0, 0, null, "");
        try
        {
            var body = JsonSerializer.Serialize(new
            {
                p_key = key,
                p_hwid = HardwareId(),
                p_device_name = DeviceName()
            });
            var json = await CallRpcAsync("activate_license", body);
            var result = ParseActivateResponse(json);
            if (result.Ok)
                SaveStored(key, result.LicenseId, DateTime.UtcNow, result.ExpiresAt, result.DeviceLimit, result.DevicesUsed);
            return result;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // v0.21 (Item 4): the REAL cause, never a blanket
            // "offline" — a connected machine can still fail on DNS,
            // proxy auth, TLS or a timeout (see MapFailureReason).
            // v0.22: + the sanitized detail (route + exception text)
            // so the window can show WHY, not just the reason code.
            return new LicenseResult(false, MapFailureReason(ex, HasNetworkInterface()), 0, 0, null, "", FailureDetail(ex));
        }
        catch
        {
            return new LicenseResult(false, "error", 0, 0, null, "");
        }
    }

    // Validate the stored key on launch. Online first; offline falls
    // back to the cached activation only while it is fresh (< 7 days).
    public async Task<LicenseCheck> ValidateAsync()
    {
        var stored = ReadStored();
        if (stored == null || string.IsNullOrWhiteSpace(stored.Key))
            return new LicenseCheck(false, "not_activated", false, null, "");
        try
        {
            var body = JsonSerializer.Serialize(new { p_key = stored.Key, p_hwid = HardwareId() });
            var json = await CallRpcAsync("validate_license", body);
            var check = ParseValidateResponse(json);
            if (check.Activated)
            {
                SaveStored(stored.Key, check.LicenseId, DateTime.UtcNow, check.ExpiresAt, stored.DeviceLimit, stored.DevicesUsed);
                return check;
            }
            return check;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // The server could not be reached at all: trust the cache
            // only while it is fresh. When the cache is stale the
            // caller gets the REAL failure reason (v0.21, Item 4) —
            // not a blank "offline_expired" prompt — so the activation
            // window can say WHY (proxy 407, DNS, timeout, ...).
            if (IsCacheFresh(stored.ValidatedUtc, DateTime.UtcNow))
                return new LicenseCheck(true, "offline", true, stored.ExpiresAt, stored.LicenseId);
            return new LicenseCheck(false, MapFailureReason(ex, HasNetworkInterface()), false, stored.ExpiresAt, stored.LicenseId, FailureDetail(ex));
        }
        catch
        {
            return new LicenseCheck(false, "error", false, null, "");
        }
    }

    // Deactivate the stored key on THIS device (v0.50 item 3 — before a
    // Windows reinstall, so the 1-device slot frees up; otherwise the
    // old hardware id stays bound and re-activation fails with
    // "limit_reached"). ORDER MATTERS: the local cached activation is
    // wiped ONLY after the server confirms the delete (DeleteLicense
    // runs after result.Ok, never before). Server unreachable / RPC
    // missing (Postgres 42883 — the migration was never run) → the
    // real failure reason, everything stays as-is. The key itself is
    // never deleted — only this device's binding row.
    public async Task<DeactivateResult> DeactivateAsync()
    {
        var stored = ReadStored();
        if (stored == null || string.IsNullOrWhiteSpace(stored.Key))
            return new DeactivateResult(false, "not_activated");
        try
        {
            var body = JsonSerializer.Serialize(new { p_key = stored.Key, p_hwid = HardwareId() });
            var json = await CallRpcAsync("deactivate_license", body);
            var result = ParseDeactivateResponse(json);
            if (result.Ok)
                CredentialService.DeleteLicense();
            return result;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new DeactivateResult(false, MapFailureReason(ex, HasNetworkInterface()), FailureDetail(ex));
        }
        catch
        {
            return new DeactivateResult(false, "error");
        }
    }

    // Usage heartbeat: every 5 minutes + on close. Silent by design —
    // a failed beat is logged by the caller, never blocks the app.
    // license_id is null for unkeyed installs (they still count in
    // the dashboard's "bina key wale users" stat).
    public async Task HeartbeatAsync(Guid installId, int secondsUsed, string appVersion)
    {
        try
        {
            var stored = ReadStored();
            Guid? licenseId = null;
            if (stored != null && Guid.TryParse(stored.LicenseId, out var lid)) licenseId = lid;
            var body = JsonSerializer.Serialize(new
            {
                p_install_id = installId,
                p_hwid = HardwareId(),
                p_license_id = licenseId,
                p_seconds = Math.Max(0, secondsUsed),
                p_app_version = appVersion ?? ""
            });
            await CallRpcAsync("heartbeat", body);
        }
        catch
        {
            // Heartbeat must never throw into the app — the caller
            // treats a missed beat as lost telemetry, not an error.
        }
    }

    // One RPC call across ALL routes (v0.22 multi-route fallback,
    // v0.23 order): the LOCAL IP first — system proxy, then direct —
    // then the configured settings proxy as the last resort. The first
    // route that answers wins, so activation works on VPN, on a proxy,
    // or on the bare system IP without the user switching anything.
    // Each route gets the usual one transient retry; a route that fails
    // is logged (route name + sanitized detail) and the next route is
    // tried. Only when every route fails does the last exception
    // escape — its reason + detail are what the activation window
    // shows.
    private async Task<string> CallRpcAsync(string function, string jsonBody)
    {
        var routes = await BuildRouteHandlersAsync();
        return await TryRoutesAsync(routes, handler => SendRpcOnceAsync(handler, function, jsonBody));
    }

    // One HTTP send of one RPC on one route's handler (no retry — the
    // retry lives in TryRoutesAsync, one level up).
    private async Task<string> SendRpcOnceAsync(HttpClientHandler handler, string function, string jsonBody)
    {
        using var client = new HttpClient(handler) { Timeout = RequestTimeout };
        using var req = new HttpRequestMessage(HttpMethod.Post, ProjectUrl + "/rest/v1/rpc/" + function);
        req.Headers.Add("apikey", AnonKey);
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", AnonKey);
        req.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
        using var res = await client.SendAsync(req);
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadAsStringAsync();
    }

    // The fallback loop (internal so LicenseTest can drive it with a
    // fake attempt function — no network needed): routes in order,
    // up to 2 attempts per route on transient failures (1 s pause
    // between attempts), first success wins. EXCEPTION (v0.22,
    // Shoaib's evidence: a dead/slow free proxy must not hold the
    // chain up): the CONFIGURED route in Free mode gets ONE attempt
    // only — it fails fast and the loop moves on to system + direct.
    // On total failure the LAST route's exception is thrown and
    // LastFailureDetail / LastFailureRoute hold its sanitized text
    // for the window + log; LastAllRoutesFailed is set so the
    // firewall hint can be shown.
    internal async Task<string> TryRoutesAsync(List<RouteHandler> routes, Func<HttpClientHandler, Task<string>> attempt)
    {
        Exception? last = null;
        foreach (var route in routes)
        {
            var maxAttempts = route.Key == "configured" && route.Mode == ProxyModes.Free ? 1 : 2;
            for (var a = 1; a <= maxAttempts; a++)
            {
                try
                {
                    LastAllRoutesFailed = false;
                    return await attempt(route.Handler);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                {
                    last = ex;
                    LastFailureRoute = route.Key;
                    LastFailureDetail = route.Key + ": " + SanitizeDetail(ex.Message);
                    if (a == 1 && maxAttempts == 2 && IsTransientReason(MapFailureReason(ex, HasNetworkInterface())))
                    {
                        await Task.Delay(1000);
                        continue;
                    }
                    break;
                }
            }
        }
        LastAllRoutesFailed = true;
        throw last ?? new HttpRequestException("License RPC failed");
    }

    // The detail shown after a failure: the last route's sanitized
    // exception text if the fallback loop ran, else the caught
    // exception itself. Never contains proxy credentials.
    private string FailureDetail(Exception ex) =>
        !string.IsNullOrEmpty(LastFailureDetail) ? LastFailureDetail : SanitizeDetail(ex.Message);

    // Strips proxy credentials (userinfo) from any message — a proxy
    // password must NEVER reach the window, the logs, or an error
    // string. Same rule as UpdateService.SanitizeProxyMessage
    // (v0.12 lesson): "http://user:pass@host:port" becomes
    // "http://host:port". Also flattens line breaks and caps the
    // length so the detail stays one readable line.
    internal static string SanitizeDetail(string? message)
    {
        if (string.IsNullOrEmpty(message)) return "";
        var clean = Regex.Replace(message, @"://[^/\s@]+@", "://");
        clean = clean.Replace("\r", " ").Replace("\n", " ").Trim();
        while (clean.Contains("  ", StringComparison.Ordinal)) clean = clean.Replace("  ", " ");
        return clean.Length > 300 ? clean[..300] + "…" : clean;
    }

    // Builds the route list (internal static, unit-tested) — v0.23
    // ORDER (his explicit instruction, 0.22 live test): the LOCAL IP
    // first — system proxy, then direct — i.e. the IP he is sitting
    // on (VPN or local), whichever answers. The settings proxy
    // (configured Apni/Free) is the LAST resort, only when system +
    // direct both fail. A configured route that IS the default
    // handler (System mode, or Custom/Free that fell back) is a
    // duplicate of the system route and is skipped, never tried twice.
    internal static List<RouteHandler> BuildRouteList(string mode, HttpClientHandler configured)
    {
        var routes = new List<RouteHandler>
        {
            new("system", "", new HttpClientHandler()),
            new("direct", "", new HttpClientHandler { UseProxy = false }),
        };
        if (configured.Proxy != null)
            routes.Add(new("configured", mode, configured));
        return routes;
    }

    // Resolves the route list from the live settings: the system +
    // direct routes first (the local IP), the configured handler as
    // the last resort (see BuildConfiguredHandlerAsync). Never throws
    // — any resolution failure still yields the default handler as
    // the configured route (which BuildRouteList then skips as a
    // duplicate of the system route).
    private async Task<List<RouteHandler>> BuildRouteHandlersAsync()
    {
        var settings = SettingsProvider?.Invoke();
        var mode = settings?.IpMode ?? ProxyModes.System;
        var configured = await BuildConfiguredHandlerAsync();
        return BuildRouteList(mode, configured);
    }

    // Connection test (v0.22, activation window button): GETs the
    // Supabase REST root on EVERY route and reports per route whether
    // the server answered. ANY HTTP response counts as reachable —
    // the root answers 401 without a key, which still proves the
    // server is there. A route that throws reports its mapped reason
    // + sanitized detail. 10 s per route, worst case 30 s total.
    public async Task<List<RouteTestResult>> TestConnectionAsync()
    {
        var results = new List<RouteTestResult>();
        var routes = await BuildRouteHandlersAsync();
        foreach (var route in routes)
        {
            try
            {
                using var client = new HttpClient(route.Handler) { Timeout = ConnectionTestTimeout };
                using var res = await client.GetAsync(ProjectUrl + "/rest/v1/");
                results.Add(new RouteTestResult(route.Key, route.Mode, true, "ok", ""));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                results.Add(new RouteTestResult(route.Key, route.Mode, false,
                    MapFailureReason(ex, HasNetworkInterface()), SanitizeDetail(ex.Message)));
            }
            catch
            {
                results.Add(new RouteTestResult(route.Key, route.Mode, false, "error", ""));
            }
        }
        return results;
    }

    // Route key -> i18n key (unit-tested). Shared by the activation
    // window so the connection-test lines use the same words as the
    // rest of the UI.
    internal static string RouteI18nKey(string routeKey) => routeKey switch
    {
        "configured" => "Lic_RouteConfigured",
        "system" => "Lic_RouteSystem",
        "direct" => "Lic_RouteDirect",
        _ => "Lic_RouteConfigured",
    };

    // IP Mode value -> its existing label key (unit-tested): the
    // connection test header shows the CURRENT mode (System IP /
    // Apni Proxy / Free IP) so Shoaib can see what was actually set
    // — his 0.21 test ran with an unknown mode.
    internal static string IpModeI18nKey(string mode) => mode switch
    {
        ProxyModes.Custom => "Ip_Custom",
        ProxyModes.Free => "Ip_Free",
        _ => "Ip_System",
    };

    // Pure handler builder (unit-tested): a null/blank arg means the
    // DEFAULT handler (system proxy, UseProxy true — the same proxy
    // the browsers use when no --proxy-server flag is passed). An
    // arg means WebProxy with credentials via WebProxy.Credentials
    // ONLY — never in the URI (.NET ignores URI userinfo for proxy
    // auth, v0.12 lesson); an arg carrying '@' is rejected to the
    // default handler rather than trusted.
    internal static HttpClientHandler BuildHandler(string? proxyArg, string? user, string? pass)
    {
        var arg = (proxyArg ?? "").Trim();
        if (string.IsNullOrWhiteSpace(arg) || arg.Contains('@')) return new HttpClientHandler();
        // v0.25 (Item 12): HttpClient has no SOCKS support — a
        // socks5:// arg must never reach WebProxy (it fails at
        // request time with a confusing error instead of failing fast).
        if (arg.StartsWith("socks5://", StringComparison.OrdinalIgnoreCase)) return new HttpClientHandler();
        var uri = arg.Contains("://", StringComparison.Ordinal) ? arg : "http://" + arg;
        var proxy = new WebProxy(uri);
        if (!string.IsNullOrEmpty(user))
            proxy.Credentials = new NetworkCredential(user, pass ?? "");
        return new HttpClientHandler { Proxy = proxy, UseProxy = true };
    }

    // Resolves the proxy for ONE license call from the app's IP Mode
    // setting — the same resolution as the browser opens
    // (MainWindow.ResolveProxyArgAsync), minus the connectivity
    // probe: a dead proxy fails the RPC with its real reason instead
    // of being pre-tested. System -> default handler (system proxy).
    // Custom -> the configured host/port + Credential Manager
    // credentials ("Proxy:<host>:<user>"); not configured / bad
    // format -> default handler (the browser path's System-IP
    // fallback). Free -> a tested working free proxy (same selection
    // as the browser path); none found -> default handler (same
    // fallback). Never throws: any resolution failure falls back to
    // the default handler, and the RPC's own failure mapping still
    // reports the real cause. v0.22: this is only the CONFIGURED
    // route now; v0.23: it is tried LAST, after system + direct.
    private async Task<HttpClientHandler> BuildConfiguredHandlerAsync()
    {
        try
        {
            var settings = SettingsProvider?.Invoke();
            var mode = settings?.IpMode ?? ProxyModes.System;
            if (mode == ProxyModes.Custom)
            {
                // v0.25 (Item 12): HttpClient cannot speak SOCKS — a
                // SOCKS5 configured proxy is skipped here (the System
                // + Direct routes already ran first); the browsers
                // still use it via --proxy-server / Firefox user.js.
                if (string.Equals(settings?.ProxyType, ProxyTypes.Socks5, StringComparison.OrdinalIgnoreCase))
                    return new HttpClientHandler();
                var host = (settings?.ProxyHost ?? "").Trim();
                var port = settings?.ProxyPort ?? 0;
                var arg = ProxyService.NormalizeProxyArg(ProxyService.BuildProxyArg(host, port));
                if (arg != null)
                {
                    var user = (settings?.ProxyUsername ?? "").Trim();
                    string? pass = null;
                    if (!string.IsNullOrEmpty(user))
                    {
                        try { pass = CredentialService.Read("Proxy:" + host + ":" + user); } catch { }
                    }
                    return BuildHandler(arg, string.IsNullOrEmpty(user) ? null : user, pass);
                }
            }
            else if (mode == ProxyModes.Free)
            {
                var country = string.IsNullOrEmpty(settings?.ProxyCountry) ? "Random" : settings.ProxyCountry;
                ProxyEndpoint? found = null;
                try { found = await ProxyService.GetWorkingFreeProxyAsync(country); } catch { }
                if (found != null)
                    return BuildHandler("http://" + found.Host + ":" + found.Port, null, null);
            }
        }
        catch { }
        return new HttpClientHandler();
    }

    // Any non-loopback interface up? "No internet" is ONLY true when
    // this is false — a connected machine that cannot reach Supabase
    // has a real cause (see MapFailureReason). Unknown (enumeration
    // threw) assumes online so the mapped reason still applies.
    internal static bool HasNetworkInterface()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Any(n => n.OperationalStatus == OperationalStatus.Up
                    && n.NetworkInterfaceType != NetworkInterfaceType.Loopback);
        }
        catch { return true; }
    }

    // Failure -> reason code (pure, unit-tested). "offline" ONLY when
    // no network interface is up — every other failure names its
    // real cause: timeout (TaskCanceledException = the 30 s request
    // timeout; no CancellationToken is ever passed, so a cancel here
    // is always a timeout), proxy_auth (407), server (HTTP 4xx/5xx
    // from Supabase), dns / connect_failed / network (socket causes),
    // tls (handshake / certificate). "error" is the last resort for
    // an unclassified failure.
    internal static string MapFailureReason(Exception ex, bool anyInterfaceUp)
    {
        if (!anyInterfaceUp) return "offline";
        if (ex is TaskCanceledException) return "timeout";
        if (ex is HttpRequestException http)
        {
            if (http.StatusCode == HttpStatusCode.ProxyAuthenticationRequired) return "proxy_auth";
            if (http.StatusCode.HasValue) return "server";
            var inner = http.InnerException;
            if (inner is SocketException sock)
            {
                return sock.SocketErrorCode switch
                {
                    SocketError.HostNotFound => "dns",
                    SocketError.TimedOut => "timeout",
                    SocketError.ConnectionRefused or SocketError.NetworkUnreachable or SocketError.HostUnreachable => "connect_failed",
                    _ => "network",
                };
            }
            if (inner is AuthenticationException) return "tls";
            if (inner is System.IO.IOException io && io.InnerException is AuthenticationException) return "tls";
            // Last resort: TLS failures also surface as a plain
            // IOException / HttpRequestException carrying "SSL" /
            // "TLS" / "authentication" in the message.
            var msg = inner?.Message ?? http.Message ?? "";
            if (msg.Contains("SSL", StringComparison.OrdinalIgnoreCase)
                || msg.Contains("TLS", StringComparison.OrdinalIgnoreCase)
                || msg.Contains("certificate", StringComparison.OrdinalIgnoreCase))
                return "tls";
            return "network";
        }
        return "error";
    }

    // Retry-worthy failures: a second attempt a second later can fix
    // these. proxy_auth (credentials will not fix themselves), tls
    // and offline are NOT retried.
    internal static bool IsTransientReason(string reason) => reason is "timeout" or "dns" or "connect_failed" or "network" or "server";

    // Reasons for which the activation window shows the invalid-key
    // guidance + the attempted key (v0.23): "invalid" (the server
    // answered: the key is not in the dashboard's Keys table) and
    // "invalid_shape" (the typed key is not even OAM-XXXX-XXXX-XXXX
    // shaped — showing it back helps spot the typo). Unit-tested.
    internal static bool ShowsInvalidHelp(string reason) => reason is "invalid" or "invalid_shape";

    // Reason code -> i18n key (unit-tested). Shared by the activation
    // window and the MainWindow license log so both show the same text.
    // "offline_expired" is kept as a defensive mapping (ValidateAsync
    // no longer returns it — a stale cache now surfaces the real
    // failure reason instead of a blank prompt).
    internal static string ReasonI18nKey(string reason) => reason switch
    {
        "invalid" or "invalid_shape" => "Lic_Invalid",
        "revoked" => "Lic_Revoked",
        "expired" => "Lic_Expired",
        "limit_reached" => "Lic_LimitReached",
        "not_bound" => "Lic_NotBound",
        "offline" or "offline_expired" => "Lic_Offline",
        "timeout" => "Lic_Timeout",
        "dns" => "Lic_Dns",
        "proxy_auth" => "Lic_ProxyAuth",
        "tls" => "Lic_Tls",
        "server" => "Lic_Server",
        "connect_failed" => "Lic_ConnectFailed",
        "network" => "Lic_Network",
        _ => "Lic_Invalid",
    };

    // Pure parsers (unit-tested in tests/LicenseTest): the RPCs return
    // a one-row JSON array; anything else means "invalid", never a throw.
    internal static LicenseResult ParseActivateResponse(string? json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json ?? "");
            var row = FirstRow(doc);
            if (row == null) return new LicenseResult(false, "invalid", 0, 0, null, "");
            var ok = row.Value.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
            var reason = row.Value.TryGetProperty("reason", out var rEl) && rEl.ValueKind == JsonValueKind.String
                ? rEl.GetString() ?? "invalid" : "invalid";
            var limit = row.Value.TryGetProperty("device_limit", out var dl) && dl.ValueKind == JsonValueKind.Number ? dl.GetInt32() : 0;
            var used = row.Value.TryGetProperty("devices_used", out var du) && du.ValueKind == JsonValueKind.Number ? du.GetInt32() : 0;
            return new LicenseResult(ok, ok ? "ok" : reason, limit, used, ReadExpires(row.Value), ReadLicenseId(row.Value));
        }
        catch { return new LicenseResult(false, "invalid", 0, 0, null, ""); }
    }

    internal static LicenseCheck ParseValidateResponse(string? json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json ?? "");
            var row = FirstRow(doc);
            if (row == null) return new LicenseCheck(false, "invalid", false, null, "");
            var ok = row.Value.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
            var reason = row.Value.TryGetProperty("reason", out var rEl) && rEl.ValueKind == JsonValueKind.String
                ? rEl.GetString() ?? "invalid" : "invalid";
            return new LicenseCheck(ok, ok ? "ok" : reason, false, ReadExpires(row.Value), ReadLicenseId(row.Value));
        }
        catch { return new LicenseCheck(false, "invalid", false, null, ""); }
    }

    // v0.50 item 3: deactivate returns a one-row JSON array (ok, reason)
    // like the other RPCs; anything else means "invalid", never a throw.
    internal static DeactivateResult ParseDeactivateResponse(string? json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json ?? "");
            var row = FirstRow(doc);
            if (row == null) return new DeactivateResult(false, "invalid");
            var ok = row.Value.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
            var reason = row.Value.TryGetProperty("reason", out var rEl) && rEl.ValueKind == JsonValueKind.String
                ? rEl.GetString() ?? "invalid" : "invalid";
            return new DeactivateResult(ok, ok ? "ok" : reason);
        }
        catch { return new DeactivateResult(false, "invalid"); }
    }

    private static JsonElement? FirstRow(JsonDocument doc)
    {
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0) return null;
        var first = root[0];
        return first.ValueKind == JsonValueKind.Object ? first : null;
    }

    private static DateTime? ReadExpires(JsonElement row)
    {
        if (row.TryGetProperty("expires_at", out var e) && e.ValueKind == JsonValueKind.String
            && DateTime.TryParse(e.GetString(), out var dt)) return dt.ToUniversalTime();
        return null;
    }

    // license_id comes back from the RPCs (migration 1, v0.20) — the
    // heartbeat needs it so keyed installs count as keyed. Older
    // servers without the column return "" (heartbeat sends null).
    private static string ReadLicenseId(JsonElement row)
    {
        if (row.TryGetProperty("license_id", out var e) && e.ValueKind == JsonValueKind.String)
            return e.GetString() ?? "";
        return "";
    }
}
