using System;
using System.Linq;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32;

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

    private static readonly HttpClient Http = new(new HttpClientHandler { UseProxy = false })
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    // Reason codes returned by ActivateAsync / ValidateAsync:
    // ok, invalid, revoked, expired, limit_reached, not_bound,
    // invalid_shape (client-side key format), offline (cached
    // activation trusted), offline_expired (cache too old + no net),
    // not_activated (no key stored), error (unexpected failure).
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
            return new LicenseResult(false, "offline", 0, 0, null, "");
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
            if (IsCacheFresh(stored.ValidatedUtc, DateTime.UtcNow))
                return new LicenseCheck(true, "offline", true, stored.ExpiresAt, stored.LicenseId);
            return new LicenseCheck(false, "offline_expired", false, stored.ExpiresAt, stored.LicenseId);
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

    private static async Task<string> CallRpcAsync(string function, string jsonBody)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, ProjectUrl + "/rest/v1/rpc/" + function);
        req.Headers.Add("apikey", AnonKey);
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", AnonKey);
        req.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
        using var res = await Http.SendAsync(req);
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadAsStringAsync();
    }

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
