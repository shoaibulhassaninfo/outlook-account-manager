// Proxy SOCKS5 + retry test (v0.25, Item 12).
// Links the REAL ProxyService.cs — no copies. Runs on Linux.
// NOTE: this sandbox blocks loopback TCP ("Other TCP connections is
// turned off"), so NO fake server can run here — the SOCKS handshake
// is therefore tested through its pure builders/parsers (exact RFC
// 1928 bytes), and the live end-to-end exchange against a real proxy
// stays PC-only. Exit 0 only if every case passes.
using OutlookAccountManager.Services;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    private static void Check(string name, bool ok)
    {
        if (ok) { _passed++; Console.WriteLine("  PASS " + name); }
        else { _failed++; Console.WriteLine("  FAIL " + name); }
    }

    private static bool Bytes(byte[]? a, params byte[] b) => a != null && a.SequenceEqual(b);

    private static int Main()
    {
        Console.WriteLine("ProxySocksTest (v0.25 Item 12):");
        // 1. BuildProxyArg / NormalizeProxyArg scheme handling.
        Check("BuildProxyArg HTTP stays bare host:port", ProxyService.BuildProxyArg("10.0.0.1", 8080) == "10.0.0.1:8080");
        Check("BuildProxyArg SOCKS5 emits socks5://", ProxyService.BuildProxyArg("10.0.0.1", 1080, ProxyTypes.Socks5) == "socks5://10.0.0.1:1080");
        Check("NormalizeProxyArg keeps socks5://", ProxyService.NormalizeProxyArg("socks5://10.0.0.1:1080") == "socks5://10.0.0.1:1080");
        Check("NormalizeProxyArg bare host:port becomes http://", ProxyService.NormalizeProxyArg("10.0.0.1:8080") == "http://10.0.0.1:8080");
        Check("NormalizeProxyArg rejects a second port in a socks5 value", ProxyService.NormalizeProxyArg("socks5://10.0.0.1:1080:9999") == null);
        Check("ProxyTypes constants", ProxyTypes.Http == "Http" && ProxyTypes.Socks5 == "Socks5");

        // 2. SOCKS5 greeting bytes (RFC 1928: VER NMETHODS METHODS).
        Check("greeting no-auth is 05 01 00", Bytes(ProxyService.BuildSocks5Greeting(false), 0x05, 0x01, 0x00));
        Check("greeting user/pass is 05 01 02", Bytes(ProxyService.BuildSocks5Greeting(true), 0x05, 0x01, 0x02));

        // 3. SOCKS5 user/pass auth bytes (VER ULEN USER PLEN PASS).
        Check("auth request u1/p1 exact bytes", Bytes(ProxyService.BuildSocks5AuthRequest("u1", "p1"),
            0x01, 0x02, (byte)'u', (byte)'1', 0x02, (byte)'p', (byte)'1'));
        Check("auth request null password is empty", Bytes(ProxyService.BuildSocks5AuthRequest("u1", null!),
            0x01, 0x02, (byte)'u', (byte)'1', 0x00));

        // 4. SOCKS5 CONNECT bytes (VER CMD RSV ATYP=domain LEN host port).
        var conn = ProxyService.BuildSocks5ConnectRequest("signup.live.com", 443);
        Check("connect request exact bytes", Bytes(conn,
            0x05, 0x01, 0x00, 0x03, 0x0F,
            (byte)'s', (byte)'i', (byte)'g', (byte)'n', (byte)'u', (byte)'p', (byte)'.',
            (byte)'l', (byte)'i', (byte)'v', (byte)'e', (byte)'.',
            (byte)'c', (byte)'o', (byte)'m',
            0x01, 0xBB));

        // 5. Method-reply parsing.
        Check("method 00 no-auth accepted", ProxyService.TryParseSocks5MethodReply(new byte[] { 0x05, 0x00 }, false, out var n1) && !n1);
        Check("method 02 with user accepted + needs auth", ProxyService.TryParseSocks5MethodReply(new byte[] { 0x05, 0x02 }, true, out var n2) && n2);
        Check("method 02 without user rejected", !ProxyService.TryParseSocks5MethodReply(new byte[] { 0x05, 0x02 }, false, out _));
        Check("method FF rejected", !ProxyService.TryParseSocks5MethodReply(new byte[] { 0x05, 0xFF }, true, out _));
        Check("bad version rejected", !ProxyService.TryParseSocks5MethodReply(new byte[] { 0x04, 0x00 }, false, out _));
        Check("null/short reply rejected", !ProxyService.TryParseSocks5MethodReply(null, false, out _) && !ProxyService.TryParseSocks5MethodReply(new byte[] { 0x05 }, false, out _));

        // 6. CONNECT-reply parsing (REP + ATYP -> remaining bytes).
        Check("connect IPv4 success leaves 6 bytes", ProxyService.TryParseSocks5ConnectReply(new byte[] { 0x05, 0x00, 0x00, 0x01 }, out var r1) && r1 == 6);
        Check("connect IPv6 success leaves 18 bytes", ProxyService.TryParseSocks5ConnectReply(new byte[] { 0x05, 0x00, 0x00, 0x04 }, out var r2) && r2 == 18);
        Check("connect domain success leaves -1 (length byte next)", ProxyService.TryParseSocks5ConnectReply(new byte[] { 0x05, 0x00, 0x00, 0x03 }, out var r3) && r3 == -1);
        Check("connect REP failure rejected", !ProxyService.TryParseSocks5ConnectReply(new byte[] { 0x05, 0x01, 0x00, 0x01 }, out _));
        Check("connect unknown ATYP rejected", !ProxyService.TryParseSocks5ConnectReply(new byte[] { 0x05, 0x00, 0x00, 0x02 }, out _));
        Check("connect null/short rejected", !ProxyService.TryParseSocks5ConnectReply(null, out _) && !ProxyService.TryParseSocks5ConnectReply(new byte[] { 0x05, 0x00 }, out _));

        // 7. Timeout classification (retry only on timeouts).
        Check("TimeoutException is a timeout", ProxyService.IsTimeoutLike(new TimeoutException()));
        Check("TaskCanceledException is a timeout", ProxyService.IsTimeoutLike(new TaskCanceledException()));
        Check("HttpRequestException is not a timeout", !ProxyService.IsTimeoutLike(new HttpRequestException("x")));
        Check("plain OperationCanceledException is not a timeout", !ProxyService.IsTimeoutLike(new OperationCanceledException()));

        // 8. GetVisibleIpAsync never mangles a socks5:// arg (the
        // guard returns before any I/O, so no socket is needed).
        var seen = ProxyService.GetVisibleIpAsync("socks5://127.0.0.1:1080").GetAwaiter().GetResult();
        Check("GetVisibleIpAsync returns null for socks5:// (no http://socks5:// mangling)", seen == null);

        Console.WriteLine($"ProxySocksTest: {_passed} passed, {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }
}
