// License system test (v0.20).
//   1. HWID: SHA256 hex, stable for the same inputs, different inputs
//      give different ids, empty inputs fall back (never empty).
//   2. RPC parsing: activate/validate responses for ok / invalid /
//      revoked / expired / limit_reached / not_bound, plus empty array
//      and garbage JSON (never a throw, always "invalid").
//   3. license_id flows through the parsers (heartbeat needs it) and
//      is "" on old servers that do not return the column.
//   4. Offline grace: 6 days fresh, 8 days stale, future stamp stale.
//   5. Key shape: OAM-XXXX-XXXX-XXXX only.
//   6. Credential target: OutlookAccountManager:license.
//   7. Key-store round-trip: Windows only (advapi32); SKIP on Linux.
// Runs on plain .NET 8 (no WPF): links the REAL service files.
// Exit 0 only if every case passes.
using System.Runtime.InteropServices;
using OutlookAccountManager.Models;
using OutlookAccountManager.Services;

namespace OutlookAccountManager.Services;

internal static class Program
{
    private static int _failures;

    private static void Check(bool ok, string name)
    {
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + name);
        if (!ok) _failures++;
    }

    private static bool IsHex64(string s) =>
        s.Length == 64 && s.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'));

    private static int Main()
    {
        // --- 1. HWID ---
        var h1 = LicenseService.ComputeHardwareId("guid-1", new[] { "AABBCCDDEEFF", "001122334455" });
        var h2 = LicenseService.ComputeHardwareId("guid-1", new[] { "001122334455", "AABBCCDDEEFF" });
        var h3 = LicenseService.ComputeHardwareId("guid-2", new[] { "AABBCCDDEEFF", "001122334455" });
        Check(IsHex64(h1), "HWID is 64 lowercase hex chars");
        Check(h1 == h2, "HWID ignores MAC order (sorted before hashing)");
        Check(h1 != h3, "HWID changes when the machine guid changes");
        var hEmpty = LicenseService.ComputeHardwareId("", Array.Empty<string>());
        Check(IsHex64(hEmpty), "HWID falls back (never empty) with no identifiers");
        var hLive = LicenseService.HardwareId();
        Check(IsHex64(hLive) && LicenseService.HardwareId() == hLive, "HardwareId() is stable within the run");

        // --- 2. activate parsing ---
        const string okJson = """[{"ok":true,"reason":"ok","device_limit":2,"devices_used":1,"expires_at":null,"license_id":"11111111-2222-3333-4444-555555555555"}]""";
        var ok = LicenseService.ParseActivateResponse(okJson);
        Check(ok.Ok && ok.Reason == "ok" && ok.DeviceLimit == 2 && ok.DevicesUsed == 1
            && ok.ExpiresAt == null && ok.LicenseId == "11111111-2222-3333-4444-555555555555",
            "activate ok: limits, no expiry, license_id flows through");
        const string expJson = """[{"ok":true,"reason":"ok","device_limit":1,"devices_used":1,"expires_at":"2027-01-15T00:00:00+00:00","license_id":"aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"}]""";
        var exp = LicenseService.ParseActivateResponse(expJson);
        Check(exp.Ok && exp.ExpiresAt.HasValue && exp.ExpiresAt.Value.Year == 2027,
            "activate ok: expiry date parses to UTC");
        var inv = LicenseService.ParseActivateResponse("""[{"ok":false,"reason":"invalid","device_limit":0,"devices_used":0,"expires_at":null,"license_id":null}]""");
        Check(!inv.Ok && inv.Reason == "invalid", "activate invalid key");
        var rev = LicenseService.ParseActivateResponse("""[{"ok":false,"reason":"revoked","device_limit":2,"devices_used":0,"expires_at":null,"license_id":"11111111-2222-3333-4444-555555555555"}]""");
        Check(!rev.Ok && rev.Reason == "revoked", "activate revoked key");
        var lim = LicenseService.ParseActivateResponse("""[{"ok":false,"reason":"limit_reached","device_limit":1,"devices_used":1,"expires_at":null,"license_id":"11111111-2222-3333-4444-555555555555"}]""");
        Check(!lim.Ok && lim.Reason == "limit_reached" && lim.DeviceLimit == 1 && lim.DevicesUsed == 1,
            "activate limit_reached carries used/limit");
        var old = LicenseService.ParseActivateResponse("""[{"ok":true,"reason":"ok","device_limit":1,"devices_used":1,"expires_at":null}]""");
        Check(old.Ok && old.LicenseId == "", "activate without license_id column (old server) -> empty id, still ok");
        Check(!LicenseService.ParseActivateResponse("[]").Ok, "activate empty array -> invalid");
        Check(!LicenseService.ParseActivateResponse("not json").Ok, "activate garbage JSON -> invalid, no throw");
        Check(!LicenseService.ParseActivateResponse(null).Ok, "activate null -> invalid, no throw");

        // --- 2b. validate parsing ---
        var vok = LicenseService.ParseValidateResponse("""[{"ok":true,"reason":"ok","expires_at":null,"license_id":"11111111-2222-3333-4444-555555555555"}]""");
        Check(vok.Activated && vok.Reason == "ok" && vok.LicenseId == "11111111-2222-3333-4444-555555555555",
            "validate ok: activated + license_id");
        var vnb = LicenseService.ParseValidateResponse("""[{"ok":false,"reason":"not_bound","expires_at":null,"license_id":"11111111-2222-3333-4444-555555555555"}]""");
        Check(!vnb.Activated && vnb.Reason == "not_bound", "validate not_bound (key exists, this device is not on it)");
        Check(!LicenseService.ParseValidateResponse("[]").Activated, "validate empty array -> not activated");
        Check(!LicenseService.ParseValidateResponse("{bad").Activated, "validate garbage JSON -> not activated, no throw");

        // --- 4. Offline grace ---
        var now = DateTime.UtcNow;
        Check(LicenseService.IsCacheFresh(now.AddDays(-6), now), "cache 6 days old is fresh (< 7 day grace)");
        Check(!LicenseService.IsCacheFresh(now.AddDays(-8), now), "cache 8 days old is stale (> 7 day grace)");
        Check(!LicenseService.IsCacheFresh(now.AddDays(1), now), "cache stamped in the future is stale");
        Check(LicenseService.IsCacheFresh(now, now), "cache stamped just now is fresh");

        // --- 5. Key shape ---
        Check(LicenseService.IsKeyShape("OAM-ABCD-1234-EFGH"), "key shape accepts OAM-XXXX-XXXX-XXXX");
        Check(LicenseService.IsKeyShape("oam-abcd-1234-efgh"), "key shape accepts lowercase (normalized on send)");
        Check(LicenseService.IsKeyShape("  OAM-ABCD-1234-EFGH  "), "key shape accepts surrounding spaces");
        Check(!LicenseService.IsKeyShape("OAM-ABC-1234-EFGH"), "key shape rejects a 3-char group");
        Check(!LicenseService.IsKeyShape("OAM-ABCD-1234-EFGH-EXTRA"), "key shape rejects a 4th group");
        Check(!LicenseService.IsKeyShape("hello"), "key shape rejects garbage");
        Check(!LicenseService.IsKeyShape(""), "key shape rejects empty");
        Check(!LicenseService.IsKeyShape(null), "key shape rejects null");
        Check(LicenseService.NormalizeKey("oam-abcd-1234-efgh") == "OAM-ABCD-1234-EFGH", "NormalizeKey uppercases + trims");

        // --- 6. Credential target ---
        Check(CredentialService.LicenseTarget == "OutlookAccountManager:license",
            "license target is OutlookAccountManager:license");
        Check(CredentialService.LicenseTarget != CredentialService.TwoFactorTarget("x@outlook.com"),
            "license target differs from the 2FA target");

        // --- 7. Key-store round-trip: Windows only ---
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            const string probe = "{\"key\":\"OAM-TEST-0000-0000\",\"licenseId\":\"\",\"validatedUtc\":\"2026-11-29T00:00:00.0000000Z\",\"expiresAt\":null,\"deviceLimit\":1,\"devicesUsed\":0}";
            CredentialService.SaveLicense(probe);
            var back = CredentialService.ReadLicense();
            Check(back == probe, "license JSON round-trips through Credential Manager");
            CredentialService.DeleteLicense();
            Check(CredentialService.ReadLicense() == null, "license entry deletes cleanly");
        }
        else
        {
            Console.WriteLine("SKIP  Credential Manager round-trip (Windows only)");
        }

        Console.WriteLine(_failures == 0 ? "LicenseTest OK" : $"LicenseTest FAILED: {_failures} failure(s)");
        return _failures == 0 ? 0 : 1;
    }
}
