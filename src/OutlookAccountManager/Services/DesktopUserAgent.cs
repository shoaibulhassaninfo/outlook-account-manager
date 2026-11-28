using System;

namespace OutlookAccountManager.Services;

// Desktop Edge user-agent (v0.16, Task 8) — PURE logic, no WPF, no
// WebView2 reference, so tests/BuiltinBlockingTest links this file
// directly and proves the shipped code.
//
// WHY (Shoaib, 14:33 EST): installed Edge mein creation ratio SAHI
// hai, built-in (WebView2) mein 2 try dono block. Dono ka core ek hi
// Chromium hai — farq profile/flags/state ka hai. 0.13 ne UA ko Edge
// 158 par FREEZE kar diya tha; jab runtime aage barh jata hai to
// frozen UA + naya runtime khud ek mismatch tell ban jata hai (UA
// 158 kehta hai, engine naya hai). Is liye UA ab us version se banta
// hai jo is PC par asal mein chal raha hai:
//
//   1. WebView2 runtime version (GetAvailableBrowserVersionString —
//      the engine actually rendering the page; the Evergreen runtime
//      tracks Edge stable, so in practice ye installed Edge ka version
//      hi hai). Source: "runtime".
//   2. Installed msedge.exe ki file version (jab runtime na parha ja
//      sake). Source: "edge".
//   3. Frozen 158.0.0.0 — sirf aakhri sahara, jab dono na milen.
//      Source: "frozen".
//
// Version detection (steps 1-2) lives in BrowserWindow — it owns the
// WebView2 + BrowserService calls. Ye class sirf pick + build karti
// hai, aur har galat version ko frozen par gira deti hai (kabhi koi
// adhoora/ghalat UA nahi banta).
//
// BOUNDARIES (standing): WebView2 PEHLE SE 100% Microsoft Edge engine
// hai (Edge Chromium runtime) — engine swap mumkin hi nahi, Chrome ka
// engine alag se nahi hai, Firefox Gecko desktop mein embed nahi hota.
// Ye sirf UA string hai; koi fingerprint spoofing / randomization
// nahi, aur 90% ka koi waada nahi — block Microsoft-side signals par
// hota hai.
public static class DesktopUserAgent
{
    // Frozen fallback (0.13 value) — sirf tab jab koi version na mile.
    public const string FrozenVersion = "158.0.0.0";

    public static string FrozenUserAgent => BuildUserAgent(FrozenVersion);

    // Four numeric parts, e.g. "140.0.3485.66". Anything else (3 parts,
    // 5 parts, letters, empty) is NOT a version — the caller falls back.
    public static bool IsFourPartVersion(string? version)
    {
        if (string.IsNullOrWhiteSpace(version)) return false;
        var parts = version.Trim().Split('.');
        if (parts.Length != 4) return false;
        foreach (var p in parts)
        {
            if (p.Length == 0 || p.Length > 5) return false;
            foreach (var ch in p)
                if (ch < '0' || ch > '9') return false;
        }
        return true;
    }

    // The exact string desktop Edge on Windows sends for this version.
    // An invalid version never produces a broken UA — it builds the
    // frozen one instead.
    public static string BuildUserAgent(string version)
    {
        var v = IsFourPartVersion(version) ? version.Trim() : FrozenVersion;
        return "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/"
            + v + " Safari/537.36 Edg/" + v;
    }

    // Picks the first usable version (runtime, then installed Edge) and
    // builds the UA from it. Returns which source won, so the log can
    // say it plainly ("UA Edge 140.0.3485.66 (runtime)" vs "(frozen)").
    public static (string UserAgent, string Version, string Source) Resolve(string? runtimeVersion, string? installedEdgeVersion)
    {
        if (IsFourPartVersion(runtimeVersion))
            return (BuildUserAgent(runtimeVersion!.Trim()), runtimeVersion!.Trim(), "runtime");
        if (IsFourPartVersion(installedEdgeVersion))
            return (BuildUserAgent(installedEdgeVersion!.Trim()), installedEdgeVersion!.Trim(), "edge");
        return (FrozenUserAgent, FrozenVersion, "frozen");
    }
}
