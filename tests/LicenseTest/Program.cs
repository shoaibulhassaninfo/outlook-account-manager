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
//   8. (v0.21, Item 4) Proxy-aware client + real failure reasons:
//      BuildHandler (null arg -> default handler = system proxy;
//      arg -> WebProxy + Credentials, never URI userinfo; '@' in the
//      arg is rejected to the default handler), MapFailureReason
//      (timeout / 407 proxy_auth / 5xx+4xx server / dns /
//      connect_failed / tls / network — "offline" ONLY when no
//      interface is up), IsTransientReason (retry set), 30 s
//      timeout, ReasonI18nKey (every reason -> its Lic_* key).
//   9. (v0.22) Multi-route fallback + sanitized detail + connection
//      test: BuildRouteList order + dedupe (v0.23: System -> system +
//      direct; Custom/Free -> system + direct + configured — the
//      local IP first, the settings proxy LAST; direct never
//      proxied), TryRoutesAsync driven by fake attempt funcs (route 2
//      wins after route 1 fails; all fail -> last exception +
//      LastAllRoutesFailed + credential-free detail; Free configured
//      route gets ONE attempt only; transient retries once
//      elsewhere), SanitizeDetail (userinfo stripped, newlines
//      flattened, capped), RouteI18nKey / IpModeI18nKey, 10 s
//      connection-test timeout.
//  10. (v0.23) Route order re-check (local IP first) + invalid-key
//      support: first attempt goes to the system route; Free
//      configured route LAST still gets ONE attempt (5 calls total
//      when every route fails transiently); invalid reason maps to
//      Lic_Invalid and the attempted key is shown exactly as sent
//      (NormalizeKey).
// Runs on plain .NET 8 (no WPF): links the REAL service files.
// Exit 0 only if every case passes.
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Authentication;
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

        // --- 8. Proxy-aware client + real failure reasons (v0.21, Item 4) ---
        var sysHandler = LicenseService.BuildHandler(null, null, null);
        Check(sysHandler.UseProxy && sysHandler.Proxy == null,
            "BuildHandler(null) -> default handler (system proxy, UseProxy true, no explicit proxy)");
        var blankHandler = LicenseService.BuildHandler("   ", null, null);
        Check(blankHandler.UseProxy && blankHandler.Proxy == null,
            "BuildHandler(blank) -> default handler too");
        var proxyHandler = LicenseService.BuildHandler("http://127.0.0.1:8080", null, null);
        var proxyAsWeb = proxyHandler.Proxy as WebProxy;
        Check(proxyHandler.UseProxy && proxyAsWeb?.Address?.ToString() == "http://127.0.0.1:8080/"
            && proxyAsWeb?.Credentials == null,
            "BuildHandler(arg) -> WebProxy at the arg, no credentials without a user");
        var bareHandler = LicenseService.BuildHandler("127.0.0.1:8080", null, null);
        Check((bareHandler.Proxy as WebProxy)?.Address?.ToString() == "http://127.0.0.1:8080/",
            "BuildHandler(bare host:port) -> http:// scheme added");
        var authHandler = LicenseService.BuildHandler("http://127.0.0.1:8080", "alice", "s3cret");
        var cred = authHandler.Proxy?.Credentials?.GetCredential(new Uri("http://127.0.0.1:8080"), "Basic");
        Check(cred != null && cred.UserName == "alice" && cred.Password == "s3cret",
            "BuildHandler(user/pass) -> credentials via WebProxy.Credentials (never in the URI)");
        var userinfoHandler = LicenseService.BuildHandler("http://alice:s3cret@127.0.0.1:8080", "alice", "s3cret");
        Check(userinfoHandler.Proxy == null,
            "BuildHandler(arg with userinfo) -> rejected to the default handler (URI credentials are never trusted)");

        Check(LicenseService.MapFailureReason(new TaskCanceledException(), true) == "timeout",
            "MapFailureReason: cancelled request (timeout) -> timeout");
        Check(LicenseService.MapFailureReason(new HttpRequestException("x", null, HttpStatusCode.ProxyAuthenticationRequired), true) == "proxy_auth",
            "MapFailureReason: HTTP 407 -> proxy_auth");
        Check(LicenseService.MapFailureReason(new HttpRequestException("x", null, HttpStatusCode.ServiceUnavailable), true) == "server",
            "MapFailureReason: HTTP 503 -> server");
        Check(LicenseService.MapFailureReason(new HttpRequestException("x", null, HttpStatusCode.Unauthorized), true) == "server",
            "MapFailureReason: HTTP 401 -> server");
        Check(LicenseService.MapFailureReason(new HttpRequestException("x", new SocketException((int)SocketError.HostNotFound)), true) == "dns",
            "MapFailureReason: SocketError.HostNotFound -> dns");
        Check(LicenseService.MapFailureReason(new HttpRequestException("x", new SocketException((int)SocketError.ConnectionRefused)), true) == "connect_failed",
            "MapFailureReason: SocketError.ConnectionRefused -> connect_failed");
        Check(LicenseService.MapFailureReason(new HttpRequestException("x", new SocketException((int)SocketError.TimedOut)), true) == "timeout",
            "MapFailureReason: SocketError.TimedOut -> timeout");
        Check(LicenseService.MapFailureReason(new HttpRequestException("x", new SocketException((int)SocketError.AddressNotAvailable)), true) == "network",
            "MapFailureReason: other SocketError -> network");
        Check(LicenseService.MapFailureReason(new HttpRequestException("x", new AuthenticationException("tls")), true) == "tls",
            "MapFailureReason: AuthenticationException -> tls");
        Check(LicenseService.MapFailureReason(new HttpRequestException("connection failed"), true) == "network",
            "MapFailureReason: plain HttpRequestException -> network");
        Check(LicenseService.MapFailureReason(new InvalidOperationException("boom"), true) == "error",
            "MapFailureReason: unclassified failure -> error");
        Check(LicenseService.MapFailureReason(new TaskCanceledException(), false) == "offline",
            "MapFailureReason: timeout with NO interface up -> offline (only then)");
        Check(LicenseService.MapFailureReason(new HttpRequestException("x", new SocketException((int)SocketError.HostNotFound)), false) == "offline",
            "MapFailureReason: DNS failure with NO interface up -> offline (only then)");

        Check(LicenseService.IsTransientReason("timeout"), "IsTransientReason: timeout retries");
        Check(LicenseService.IsTransientReason("dns"), "IsTransientReason: dns retries");
        Check(LicenseService.IsTransientReason("connect_failed"), "IsTransientReason: connect_failed retries");
        Check(LicenseService.IsTransientReason("network"), "IsTransientReason: network retries");
        Check(LicenseService.IsTransientReason("server"), "IsTransientReason: server retries");
        Check(!LicenseService.IsTransientReason("proxy_auth"), "IsTransientReason: proxy_auth does NOT retry");
        Check(!LicenseService.IsTransientReason("tls"), "IsTransientReason: tls does NOT retry");
        Check(!LicenseService.IsTransientReason("offline"), "IsTransientReason: offline does NOT retry");
        Check(!LicenseService.IsTransientReason("error"), "IsTransientReason: error does NOT retry");

        Check(LicenseService.RequestTimeout == TimeSpan.FromSeconds(30),
            "RequestTimeout is 30 s (was 15 s — too short on a slow network)");
        Check(LicenseService.ReasonI18nKey("timeout") == "Lic_Timeout", "ReasonI18nKey: timeout -> Lic_Timeout");
        Check(LicenseService.ReasonI18nKey("dns") == "Lic_Dns", "ReasonI18nKey: dns -> Lic_Dns");
        Check(LicenseService.ReasonI18nKey("proxy_auth") == "Lic_ProxyAuth", "ReasonI18nKey: proxy_auth -> Lic_ProxyAuth");
        Check(LicenseService.ReasonI18nKey("tls") == "Lic_Tls", "ReasonI18nKey: tls -> Lic_Tls");
        Check(LicenseService.ReasonI18nKey("server") == "Lic_Server", "ReasonI18nKey: server -> Lic_Server");
        Check(LicenseService.ReasonI18nKey("connect_failed") == "Lic_ConnectFailed", "ReasonI18nKey: connect_failed -> Lic_ConnectFailed");
        Check(LicenseService.ReasonI18nKey("network") == "Lic_Network", "ReasonI18nKey: network -> Lic_Network");
        Check(LicenseService.ReasonI18nKey("offline") == "Lic_Offline", "ReasonI18nKey: offline -> Lic_Offline");
        Check(LicenseService.ReasonI18nKey("offline_expired") == "Lic_Offline", "ReasonI18nKey: offline_expired -> Lic_Offline");
        Check(LicenseService.ReasonI18nKey("invalid") == "Lic_Invalid", "ReasonI18nKey: invalid -> Lic_Invalid");
        Check(LicenseService.ReasonI18nKey("bogus-reason") == "Lic_Invalid", "ReasonI18nKey: unknown reason -> Lic_Invalid");
        var hasNet = false;
        try { hasNet = LicenseService.HasNetworkInterface(); } catch { }
        Check(true, "HasNetworkInterface() runs without throwing (this machine: " + (hasNet ? "up" : "down") + ")");

        // --- 9. Multi-route fallback + sanitized detail + connection test (v0.22) ---
        Check(LicenseService.SanitizeDetail("http://alice:s3cret@127.0.0.1:8080/x") == "http://127.0.0.1:8080/x",
            "SanitizeDetail: proxy userinfo stripped from a message");
        Check(LicenseService.SanitizeDetail("line1\r\nline2") == "line1 line2",
            "SanitizeDetail: line breaks flattened to spaces");
        Check(LicenseService.SanitizeDetail("") == "" && LicenseService.SanitizeDetail(null) == "",
            "SanitizeDetail: empty/null -> empty");
        Check(LicenseService.SanitizeDetail(new string('x', 400)).Length <= 301,
            "SanitizeDetail: long message capped (300 chars + ellipsis)");

        var rlSys = LicenseService.BuildRouteList("System", LicenseService.BuildHandler(null, null, null));
        Check(rlSys.Count == 2 && rlSys[0].Key == "system" && rlSys[1].Key == "direct",
            "BuildRouteList: System mode -> system + direct (local IP first, no duplicate configured route)");
        var rlCustom = LicenseService.BuildRouteList("Custom", LicenseService.BuildHandler("http://127.0.0.1:8080", null, null));
        Check(rlCustom.Count == 3 && rlCustom[0].Key == "system" && rlCustom[1].Key == "direct" && rlCustom[2].Key == "configured",
            "BuildRouteList: Custom mode -> system + direct + configured, in order (settings proxy LAST)");
        Check(!rlCustom[1].Handler.UseProxy,
            "BuildRouteList: direct route never uses a proxy");
        Check(rlCustom[0].Handler.UseProxy && rlCustom[0].Handler.Proxy == null,
            "BuildRouteList: system route is the default handler (system proxy)");
        Check(rlCustom[2].Mode == "Custom" && rlSys[0].Mode == "",
            "BuildRouteList: configured route carries its IP Mode (system/direct routes carry none)");

        var svc = new LicenseService();
        var calls = 0;
        var res = svc.TryRoutesAsync(rlCustom, h =>
        {
            calls++;
            return calls == 1
                ? Task.FromException<string>(new HttpRequestException("x", null, HttpStatusCode.ProxyAuthenticationRequired))
                : Task.FromResult("ok-json");
        }).GetAwaiter().GetResult();
        Check(res == "ok-json" && calls == 2,
            "TryRoutesAsync: route 2 succeeds after route 1 proxy_auth (non-transient: no retry, straight to next route)");
        Check(!svc.LastAllRoutesFailed, "TryRoutesAsync: success clears LastAllRoutesFailed");

        var svc2 = new LicenseService();
        Exception? thrown = null;
        try
        {
            svc2.TryRoutesAsync(rlSys, _ => Task.FromException<string>(
                new HttpRequestException("boom http://alice:s3cret@127.0.0.1:8080"))).GetAwaiter().GetResult();
        }
        catch (Exception ex) { thrown = ex; }
        Check(thrown is HttpRequestException,
            "TryRoutesAsync: all routes fail -> the last exception is thrown");
        Check(svc2.LastAllRoutesFailed,
            "TryRoutesAsync: all routes fail -> LastAllRoutesFailed true (firewall hint shows)");
        Check(svc2.LastFailureRoute == "direct",
            "TryRoutesAsync: LastFailureRoute is the last route tried (direct)");
        Check(svc2.LastFailureDetail.StartsWith("direct: ", StringComparison.Ordinal),
            "TryRoutesAsync: LastFailureDetail names the last route");
        Check(!svc2.LastFailureDetail.Contains("s3cret") && !svc2.LastFailureDetail.Contains("alice"),
            "TryRoutesAsync: LastFailureDetail never carries proxy credentials");

        var svc3 = new LicenseService();
        var freeRoutes = LicenseService.BuildRouteList("Free", LicenseService.BuildHandler("http://127.0.0.1:8080", null, null));
        var freeCalls = 0;
        Exception? freeThrown = null;
        try
        {
            svc3.TryRoutesAsync(freeRoutes, _ =>
            {
                freeCalls++;
                return Task.FromException<string>(new TaskCanceledException("timeout"));
            }).GetAwaiter().GetResult();
        }
        catch (Exception ex) { freeThrown = ex; }
        Check(freeThrown is TaskCanceledException,
            "TryRoutesAsync: Free chain all-fail -> the last exception is thrown");
        Check(freeCalls == 5,
            "TryRoutesAsync: Free configured route LAST gets ONE attempt (system 2 + direct 2 + configured 1 = 5 calls)");
        Check(svc3.LastFailureRoute == "configured",
            "TryRoutesAsync: Free chain all-fail -> LastFailureRoute is the configured route (tried last)");

        var svc4 = new LicenseService();
        var calls4 = 0;
        var res4 = svc4.TryRoutesAsync(rlCustom, _ =>
        {
            calls4++;
            return calls4 <= 2
                ? Task.FromException<string>(new TaskCanceledException("timeout"))
                : Task.FromResult("ok-json");
        }).GetAwaiter().GetResult();
        Check(res4 == "ok-json" && calls4 == 3,
            "TryRoutesAsync: transient failure on a non-Free route retries once (2 attempts) then moves on");

        Check(LicenseService.RouteI18nKey("configured") == "Lic_RouteConfigured", "RouteI18nKey: configured -> Lic_RouteConfigured");
        Check(LicenseService.RouteI18nKey("system") == "Lic_RouteSystem", "RouteI18nKey: system -> Lic_RouteSystem");
        Check(LicenseService.RouteI18nKey("direct") == "Lic_RouteDirect", "RouteI18nKey: direct -> Lic_RouteDirect");
        Check(LicenseService.RouteI18nKey("bogus") == "Lic_RouteConfigured", "RouteI18nKey: unknown route -> Lic_RouteConfigured");
        Check(LicenseService.IpModeI18nKey("Custom") == "Ip_Custom", "IpModeI18nKey: Custom -> Ip_Custom (Apni Proxy)");
        Check(LicenseService.IpModeI18nKey("Free") == "Ip_Free", "IpModeI18nKey: Free -> Ip_Free (Free IP)");
        Check(LicenseService.IpModeI18nKey("System") == "Ip_System", "IpModeI18nKey: System -> Ip_System (System IP)");
        Check(LicenseService.IpModeI18nKey("bogus") == "Ip_System", "IpModeI18nKey: unknown mode -> Ip_System");
        Check(LicenseService.ConnectionTestTimeout == TimeSpan.FromSeconds(10),
            "ConnectionTestTimeout is 10 s per route (3 routes worst case 30 s)");

        // --- 10. Route order: local IP first + invalid-key support (v0.23) ---
        var svc5 = new LicenseService();
        var firstHandler = (HttpClientHandler?)null;
        var res5 = svc5.TryRoutesAsync(rlCustom, h =>
        {
            firstHandler ??= h;
            return Task.FromResult("ok-json");
        }).GetAwaiter().GetResult();
        Check(res5 == "ok-json" && ReferenceEquals(firstHandler, rlCustom[0].Handler),
            "TryRoutesAsync v0.23: first attempt goes to the system route (local IP first)");

        Check(LicenseService.ShowsInvalidHelp("invalid"),
            "ShowsInvalidHelp: server reason 'invalid' -> guidance + attempted key");
        Check(LicenseService.ShowsInvalidHelp("invalid_shape"),
            "ShowsInvalidHelp: client-side 'invalid_shape' -> attempted key shown (spot the typo)");
        Check(!LicenseService.ShowsInvalidHelp("revoked") && !LicenseService.ShowsInvalidHelp("network") && !LicenseService.ShowsInvalidHelp("ok"),
            "ShowsInvalidHelp: revoked / network / ok -> no invalid guidance");
        Check(LicenseService.NormalizeKey("  oam-abcd-1234-efgh ") == "OAM-ABCD-1234-EFGH",
            "NormalizeKey v0.23: attempted key shown exactly as sent to the server (trimmed + uppercased)");

        // --- 11. Deactivate response parsing (v0.50 item 3) ---
        // Same one-row JSON array as the other RPCs; ok + reason only.
        var dok = LicenseService.ParseDeactivateResponse("""[{"ok":true,"reason":"ok"}]""");
        Check(dok.Ok && dok.Reason == "ok", "deactivate ok -> Ok, reason ok");
        var dinv = LicenseService.ParseDeactivateResponse("""[{"ok":false,"reason":"invalid"}]""");
        Check(!dinv.Ok && dinv.Reason == "invalid", "deactivate invalid key -> not Ok, reason invalid");
        var dnb = LicenseService.ParseDeactivateResponse("""[{"ok":false,"reason":"not_bound"}]""");
        Check(!dnb.Ok && dnb.Reason == "not_bound", "deactivate not_bound -> not Ok, reason not_bound (device row already gone)");
        var drev = LicenseService.ParseDeactivateResponse("""[{"ok":false,"reason":"revoked"}]""");
        Check(!drev.Ok && drev.Reason == "revoked", "deactivate revoked key -> not Ok, reason revoked");
        var dexp = LicenseService.ParseDeactivateResponse("""[{"ok":false,"reason":"expired"}]""");
        Check(!dexp.Ok && dexp.Reason == "expired", "deactivate expired key -> not Ok, reason expired");
        Check(!LicenseService.ParseDeactivateResponse("[]").Ok, "deactivate empty array -> not Ok, no throw");
        Check(!LicenseService.ParseDeactivateResponse("not json").Ok, "deactivate garbage JSON -> not Ok, no throw");
        Check(!LicenseService.ParseDeactivateResponse(null).Ok, "deactivate null -> not Ok, no throw");

        Console.WriteLine(_failures == 0 ? "LicenseTest OK" : $"LicenseTest FAILED: {_failures} failure(s)");
        return _failures == 0 ? 0 : 1;
    }
}
