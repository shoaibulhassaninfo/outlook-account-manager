// v0.43 (Item 15): IP-country auto-detect test. Links the REAL
// IpCountryService.cs (see the csproj) — the lookup is stubbed, so
// no test ever hits the network. Run: dotnet run --project
// tests/IpCountryTest/IpCountryTest.csproj -c Release
using System;
using System.Threading;
using System.Threading.Tasks;
using OutlookAccountManager.Services;

var failures = 0;
void Check(string name, bool cond, object? extra = null)
{
    if (cond) Console.WriteLine("PASS: " + name);
    else { Console.WriteLine("FAIL: " + name + (extra == null ? "" : " (" + extra + ")")); failures++; }
}

var original = IpCountryService.LookupCountryCodeAsync;
try
{
    // 1. Code -> display-name table (the Create/Bulk country combos).
    Check("1a US maps to United States", IpCountryService.DisplayNameForCode("US") == "United States");
    Check("1b GB maps to United Kingdom", IpCountryService.DisplayNameForCode("GB") == "United Kingdom");
    Check("1c BD maps to Bangladesh", IpCountryService.DisplayNameForCode("BD") == "Bangladesh");
    Check("1d IN maps to India", IpCountryService.DisplayNameForCode("IN") == "India");
    Check("1e CA maps to Canada", IpCountryService.DisplayNameForCode("CA") == "Canada");
    Check("1f DE is not offered (null)", IpCountryService.DisplayNameForCode("DE") == null);
    Check("1g empty code is null", IpCountryService.DisplayNameForCode("") == null);
    Check("1h lookup timeout is 5 s", IpCountryService.LookupTimeout == TimeSpan.FromSeconds(5), IpCountryService.LookupTimeout);
    Check("1i lookup URL is the HTTP free endpoint, no account fields",
        IpCountryService.LookupUrl == "http://ip-api.com/json/?fields=status,countryCode", IpCountryService.LookupUrl);

    // 2. Lookup success -> the detected country is used.
    var calls = 0;
    IpCountryService.LookupCountryCodeAsync = (proxy, user, pass, ct) => { calls++; return Task.FromResult<string?>("GB"); };
    IpCountryService.ClearCache();
    var r2 = await IpCountryService.DetectAsync("System", null, null, null, null);
    Check("2a lookup success returns the detected country", r2 != null && r2.DisplayName == "United Kingdom", r2?.DisplayName);
    Check("2b source is lookup", r2?.Source == "lookup", r2?.Source);
    Check("2c lookup was called once", calls == 1, calls);

    // 3. Lookup failure -> null (the caller keeps the manual country).
    IpCountryService.LookupCountryCodeAsync = (proxy, user, pass, ct) => Task.FromResult<string?>(null);
    IpCountryService.ClearCache();
    var r3 = await IpCountryService.DetectAsync("System", null, null, null, null);
    Check("3a lookup failure returns null (manual country kept)", r3 == null, r3?.DisplayName);

    // 4. Lookup throwing -> null, never an exception out of the service.
    IpCountryService.LookupCountryCodeAsync = (proxy, user, pass, ct) => throw new InvalidOperationException("boom");
    IpCountryService.ClearCache();
    var r4 = await IpCountryService.DetectAsync("System", null, null, null, null);
    Check("4a throwing lookup returns null (never throws)", r4 == null);

    // 5. Free IP: the proxy list's country is used, NO lookup.
    calls = 0;
    IpCountryService.LookupCountryCodeAsync = (proxy, user, pass, ct) => { calls++; return Task.FromResult<string?>("US"); };
    IpCountryService.ClearCache();
    var r5 = await IpCountryService.DetectAsync("Free", null, null, null, "BD");
    Check("5a Free + BD preference returns Bangladesh", r5 != null && r5.DisplayName == "Bangladesh", r5?.DisplayName);
    Check("5b source is free-proxy", r5?.Source == "free-proxy", r5?.Source);
    Check("5c Free path never calls the lookup", calls == 0, calls);
    var r5b = await IpCountryService.DetectAsync("Free", null, null, null, "Random");
    Check("5d Free + Random returns null (detect at Start)", r5b == null);

    // 6. Free at Start: the RESOLVED proxy's country wins.
    var r6 = await IpCountryService.DetectForStartAsync("Free", "http://1.2.3.4:8080", null, null, "IN", "Random");
    Check("6a Free Start with resolved IN returns India", r6 != null && r6.DisplayName == "India", r6?.DisplayName);
    Check("6b Free Start source is free-proxy", r6?.Source == "free-proxy", r6?.Source);
    var r6b = await IpCountryService.DetectForStartAsync("Free", null, null, null, null, "Random");
    Check("6c Free Start with nothing resolved returns null", r6b == null);

    // 7. SOCKS5: the default lookup short-circuits (HttpClient cannot
    // speak SOCKS) — no network call is attempted.
    var r7 = await IpCountryService.DefaultLookupCountryCodeAsync("socks5://127.0.0.1:1080", null, null, CancellationToken.None);
    Check("7a SOCKS5 proxy returns null without a lookup", r7 == null);

    // 8. Unsupported code (DE): fallback United States + a note naming the code.
    IpCountryService.LookupCountryCodeAsync = (proxy, user, pass, ct) => Task.FromResult<string?>("DE");
    IpCountryService.ClearCache();
    var r8 = await IpCountryService.DetectAsync("System", null, null, null, null);
    Check("8a unsupported code falls back to United States", r8 != null && r8.DisplayName == "United States", r8?.DisplayName);
    Check("8b note names the unsupported code", r8?.Note == "unsupported:DE", r8?.Note);

    // 9. Per-session cache: the same mode+proxy looks up once.
    calls = 0;
    IpCountryService.LookupCountryCodeAsync = (proxy, user, pass, ct) => { calls++; return Task.FromResult<string?>("US"); };
    IpCountryService.ClearCache();
    var r9a = await IpCountryService.DetectAsync("System", null, null, null, null);
    var r9b = await IpCountryService.DetectAsync("System", null, null, null, null);
    Check("9a cached second call returns the same country", r9a?.DisplayName == "United States" && r9b?.DisplayName == "United States");
    Check("9b lookup ran once for two identical detects", calls == 1, calls);
    IpCountryService.ClearCache();
    _ = await IpCountryService.DetectAsync("System", null, null, null, null);
    Check("9c cache clear re-runs the lookup", calls == 2, calls);

    // 10. Start-time: a dead proxy (null arg) falls back to System,
    // so the lookup goes direct — the Custom lookup is only used
    // when a proxy arg actually exists.
    calls = 0;
    string? seenProxy = "unset";
    IpCountryService.LookupCountryCodeAsync = (proxy, user, pass, ct) => { calls++; seenProxy = proxy; return Task.FromResult<string?>("CA"); };
    IpCountryService.ClearCache();
    var r10 = await IpCountryService.DetectForStartAsync("Custom", null, null, null, null, null);
    Check("10a dead Custom proxy detects as Canada via direct lookup", r10 != null && r10.DisplayName == "Canada", r10?.DisplayName);
    Check("10b direct lookup got a null proxy arg", seenProxy == null, seenProxy ?? "null");
    IpCountryService.ClearCache();
    var r10b = await IpCountryService.DetectForStartAsync("Custom", "http://5.6.7.8:3128", "u1", "p1", null, null);
    Check("10c live Custom proxy looks up through it", r10b != null && seenProxy == "http://5.6.7.8:3128", seenProxy);
}
finally
{
    IpCountryService.LookupCountryCodeAsync = original;
    IpCountryService.ClearCache();
}

if (failures > 0) { Console.WriteLine("IpCountryTest FAILED: " + failures + " failure(s)"); return 1; }
Console.WriteLine("IpCountryTest OK (10 groups: code table + 5 s timeout + HTTP lookup URL, lookup success, lookup failure, throwing lookup, Free proxy country without lookup, Free Start resolved country, SOCKS5 short-circuit, unsupported-code fallback, per-session cache, dead-proxy falls back to direct lookup).");
return 0;
