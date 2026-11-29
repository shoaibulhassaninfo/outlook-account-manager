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
// three SECURITY DEFINER RPCs below — direct table reads are BLOCKED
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

    // The app's live settings (IP Mode + proxy fields). Wired by
    // MainWindow once at startup; null in tests / before wiring
    // means System mode (default handler, system proxy).
    public Func<AppSettings>? SettingsProvider { get; set; }
    public sealed record LicenseResult(bool Ok, string Reason, int DeviceLimit, int DevicesUsed, DateTime? ExpiresAt, string LicenseId);
    public sealed record LicenseCheck(bool Activated, string Reason, bool Offline, DateTime? ExpiresAt, string LicenseId);
    public sealed record StoredActivation(string Key, string LicenseId, DateTime ValidatedUtc, DateTime? ExpiresAt, int DeviceLimit, int DevicesUsed);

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
            return new LicenseResult(false, MapFailureReason(ex, HasNetworkInterface()), 0, 0, null, "");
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
            return new LicenseCheck(false, MapFailureReason(ex, HasNetworkInterface()), false, stored.ExpiresAt, stored.LicenseId);
        }
        catch
        {
            return new LicenseCheck(false, "error", false, null, "");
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

    // One RPC call: a FRESH client per attempt (the handler depends
    // on the live IP Mode setting, so a static client cannot adapt
    // when the user changes proxy mode; activation / validation run
    // a few times per session and the heartbeat every 5 minutes —
    // no socket-exhaustion risk at that rate). One retry on
    // transient failures only (a proxy-auth or TLS failure will not
    // fix itself in a second) after a 1 s pause.
    private async Task<string> CallRpcAsync(string function, string jsonBody)
    {
        Exception? last = null;
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            try
            {
                using var client = new HttpClient(await BuildHandlerAsync()) { Timeout = RequestTimeout };
                using var req = new HttpRequestMessage(HttpMethod.Post, ProjectUrl + "/rest/v1/rpc/" + function);
                req.Headers.Add("apikey", AnonKey);
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", AnonKey);
                req.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
                using var res = await client.SendAsync(req);
                res.EnsureSuccessStatusCode();
                return await res.Content.ReadAsStringAsync();
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                last = ex;
                if (attempt == 1 && IsTransientReason(MapFailureReason(ex, HasNetworkInterface())))
                {
                    await Task.Delay(1000);
                    continue;
                }
                throw;
            }
        }
        throw last ?? new HttpRequestException("License RPC failed");
    }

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
    // reports the real cause.
    private async Task<HttpClientHandler> BuildHandlerAsync()
    {
        try
        {
            var settings = SettingsProvider?.Invoke();
            var mode = settings?.IpMode ?? ProxyModes.System;
            if (mode == ProxyModes.Custom)
            {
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
