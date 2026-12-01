using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using OutlookAccountManager.Models;

namespace OutlookAccountManager.Services;

// Detects installed browsers and launches accounts in their own
// isolated profile folders, so each account keeps its own session.
public sealed class BrowserService
{
    public const string OutlookLoginUrl = "https://outlook.live.com/mail/0/inbox";
    public const string MicrosoftSignupUrl = "https://signup.live.com/signup";
    public const string MicrosoftLoginUrl = "https://login.microsoftonline.com/";
    // v0.16 (Task 5): two-step-verification setup entry point — the
    // 2FA wizard (Security tab -> Advanced security options ->
    // Additional security -> Two-step verification -> Turn on).
    public const string TwoFactorSecurityUrl = "https://account.microsoft.com/security";

    // v0.21 (Item 2): Chromium first-run suppression — Edge and
    // Chrome share the Chromium switch set. A FRESH per-account
    // profile shows the browser's own startup-setup screens
    // (Edge "Set up your profile", Chrome "Welcome to Chrome",
    // default-browser prompt) before the signup page; these flags
    // skip them at launch. --no-first-run = no first-run wizard;
    // --no-default-browser-check = no default-browser prompt.
    // --disable-default-browser-check is the same prompt's other
    // spelling (ignored if unknown — Chromium ignores unknown
    // switches). Firefox has no equivalent CLI flag: it is handled
    // by WriteFirefoxFirstRunPrefs below. Shared with the CDP
    // launcher (CdpBrowserService) — one spelling everywhere.
    // Public (not internal): tests/CdpAttachStage compiles
    // CdpBrowserService.cs as a linked file in its own assembly.
    public const string ChromiumFirstRunFlags =
        " --no-first-run --no-default-browser-check --disable-default-browser-check";

    // v0.21 (Item 3): mobile portrait window size — every browser
    // window opens phone-sized (360x780), never the old wide size.
    // Chromium takes --window-size=W,H at launch; Firefox takes
    // -width W -height H. Shared consts so all launch sites (and
    // the CDP launcher, via BrowserService.*) spell them once.
    // BOUNDARY: size ONLY — the user agent stays desktop (see
    // DesktopUserAgent.cs); a mobile UA / device emulation would
    // change Microsoft's signup behaviour. Firefox -width/-height
    // are honoured on a fresh window; the creation-batch tiler
    // (mobileRects) re-asserts the same rects after launch.
    // v0.25 (Item 5): 390x844 -> 360x780 (Shoaib: slightly smaller).
    public const int MobileWindowWidth = 360;
    public const int MobileWindowHeight = 780;
    public const string ChromiumMobileSizeFlags = " --window-size=360,780";
    public const string FirefoxMobileSizeFlags = " -width 360 -height 780";

    // v0.21 (Item 2): Firefox first-run suppression via profile
    // prefs — there is no --no-first-run CLI flag. Written as
    // user.js (read at EVERY startup, wins over prefs.js) into the
    // app-managed per-account profile dir, before the launch.
    // Only the three first-run nags, nothing else:
    //   browser.startup.homepage_override.mstone = "ignore" — skip
    //     the welcome / what's-new override page;
    //   startup.homepage_welcome_url = "" — no welcome tab;
    //   browser.shell.checkDefaultBrowser = false — no
    //     default-browser prompt.
    // Best effort: a failed write must never block the launch, and
    // an existing user.js keeps its other lines (only prefs that
    // are not already there are appended; an existing value is
    // never overwritten).
    // Public (not internal): tests/CdpAttachStage compiles
    // CdpBrowserService.cs as a linked file in its own assembly.
    public static void WriteFirefoxFirstRunPrefs(string profileDir)
    {
        try
        {
            Directory.CreateDirectory(profileDir);
            var prefs = new[]
            {
                ("browser.startup.homepage_override.mstone", "user_pref(\"browser.startup.homepage_override.mstone\", \"ignore\");"),
                ("startup.homepage_welcome_url", "user_pref(\"startup.homepage_welcome_url\", \"\");"),
                ("browser.shell.checkDefaultBrowser", "user_pref(\"browser.shell.checkDefaultBrowser\", false);")
            };
            var path = Path.Combine(profileDir, "user.js");
            var existing = File.Exists(path) ? File.ReadAllText(path) : "";
            var missing = prefs.Where(p => !existing.Contains(p.Item1)).Select(p => p.Item2).ToList();
            if (missing.Count == 0) return;
            var sep = existing.Length > 0 && !existing.EndsWith("\n") ? "\n" : "";
            File.AppendAllText(path, sep + string.Join("\n", missing) + "\n");
        }
        catch { }
    }

    // v0.25 (Item 12): Firefox takes NO --proxy-server flag, so the
    // proxy was silently ignored on the creation-first browser. The
    // proxy now goes in user.js (read by Firefox at every startup,
    // so a changed proxy applies on the next launch). REPLACE
    // semantics, not append: user.js lines for network.proxy.* are
    // rewritten when the value changes and REMOVED when proxyArg is
    // null (System IP) — an append-only write would leave the first
    // proxy stuck forever. Auth cannot be set here: Firefox prompts
    // once and stores it in its own password manager. The type is
    // read from the arg's scheme (socks5:// vs http://) — callers
    // pass the already-normalized ResolvedProxy.Arg.
    public static void WriteFirefoxProxyPrefs(string profileDir, string? proxyArg)
    {
        try
        {
            Directory.CreateDirectory(profileDir);
            var path = Path.Combine(profileDir, "user.js");
            var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string>();
            lines = lines.Where(l => !l.TrimStart().StartsWith("user_pref(\"network.proxy.", StringComparison.Ordinal)).ToList();
            string? host = null;
            var port = 0;
            var socks = false;
            if (!string.IsNullOrWhiteSpace(proxyArg))
            {
                var normalized = ProxyService.NormalizeProxyArg(proxyArg.Trim());
                if (normalized != null)
                {
                    var schemeEnd = normalized.IndexOf("://", StringComparison.Ordinal);
                    socks = schemeEnd >= 0 && normalized[..schemeEnd].Equals("socks5", StringComparison.OrdinalIgnoreCase);
                    var rest = schemeEnd >= 0 ? normalized[(schemeEnd + 3)..] : normalized;
                    var colon = rest.LastIndexOf(':');
                    host = (colon > 0 ? rest[..colon] : rest).Trim('[', ']');
                    _ = colon > 0 && int.TryParse(rest[(colon + 1)..], out port);
                }
            }
            if (!string.IsNullOrEmpty(host) && port > 0)
            {
                lines.Add("user_pref(\"network.proxy.type\", 1);");
                lines.Add("user_pref(\"network.proxy.no_proxies_on\", \"localhost, 127.0.0.1\");");
                if (socks)
                {
                    lines.Add($"user_pref(\"network.proxy.socks\", \"{host}\");");
                    lines.Add($"user_pref(\"network.proxy.socks_port\", {port});");
                    lines.Add("user_pref(\"network.proxy.socks_version\", 5);");
                    lines.Add("user_pref(\"network.proxy.socks_remote_dns\", true);");
                }
                else
                {
                    lines.Add($"user_pref(\"network.proxy.http\", \"{host}\");");
                    lines.Add($"user_pref(\"network.proxy.http_port\", {port});");
                    lines.Add($"user_pref(\"network.proxy.ssl\", \"{host}\");");
                    lines.Add($"user_pref(\"network.proxy.ssl_port\", {port});");
                }
            }
            else
            {
                // No proxy (or an unusable value): explicit System IP,
                // so a stale proxy from an earlier mode never sticks.
                lines.Add("user_pref(\"network.proxy.type\", 0);");
            }
            File.WriteAllLines(path, lines);
        }
        catch { /* proxy prefs are best-effort — never break a launch */ }
    }

    public record InstalledBrowser(string Name, string ExePath, string Kind);

    // v0.29 (Item 1): the NAMED list is identification only — NEVER
    // the limit. Any browser installed in the standard layout (or
    // registered in StartMenuInternet) is detected even if its name
    // is not here (generic scan below). A Microsoft Store install
    // (e.g. Dodo, distributed via the Store and reusing the system's
    // Edge engine) has no launchable classic exe, so it is found
    // only if it registers one — the paths below are classic-install
    // guesses for it.
    // v0.30: DuckDuckGo is a Store (MSIX) package — its only
    // launchable path is the execution alias
    // %LocalAppData%\Microsoft\WindowsApps\DuckDuckGo.exe (the raw
    // WindowsApps exe is not directly launchable). Dia has NO named
    // entry: its Windows exe name could not be verified (Store
    // package; DiaInstaller.exe is only the installer). Opera Mini
    // has NO entry on purpose: it is mobile-only, there is no
    // Windows desktop exe for it. Maxthon has no fixed named path
    // either: its exe sits in a versioned folder
    // (LocalAppData\Maxthon\<version>\Maxthon.exe) — the
    // %USERPROFILE% scan below finds it.
    private static readonly (string Name, string Kind, string[] Paths)[] Known =
    {
        ("Microsoft Edge", "Edge", new[] {
            @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
            @"C:\Program Files\Microsoft\Edge\Application\msedge.exe" }),
        ("Google Chrome", "Chrome", new[] {
            @"C:\Program Files\Google\Chrome\Application\chrome.exe",
            @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Google\Chrome\Application\chrome.exe") }),
        ("Mozilla Firefox", "Firefox", new[] {
            @"C:\Program Files\Mozilla Firefox\firefox.exe",
            @"C:\Program Files (x86)\Mozilla Firefox\firefox.exe" }),
        ("Brave", "Brave", new[] {
            @"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe",
            @"C:\Program Files (x86)\BraveSoftware\Brave-Browser\Application\brave.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"BraveSoftware\Brave-Browser\Application\brave.exe") }),
        ("Opera", "Opera", new[] {
            @"C:\Program Files\Opera\opera.exe",
            @"C:\Program Files (x86)\Opera\opera.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Opera\opera.exe") }),
        ("Opera GX", "OperaGX", new[] {
            @"C:\Program Files\Opera GX\opera.exe",
            @"C:\Program Files (x86)\Opera GX\opera.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Opera GX\opera.exe") }),
        ("Vivaldi", "Vivaldi", new[] {
            @"C:\Program Files\Vivaldi\Application\vivaldi.exe",
            @"C:\Program Files (x86)\Vivaldi\Application\vivaldi.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Vivaldi\Application\vivaldi.exe") }),
        ("Arc", "Arc", new[] {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Arc\Arc.exe"),
            @"C:\Program Files\Arc\Arc.exe" }),
        ("Dodo", "Dodo", new[] {
            @"C:\Program Files\Dodo\Application\dodo.exe",
            @"C:\Program Files (x86)\Dodo\Application\dodo.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Dodo\Application\dodo.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Dodo\dodo.exe") }),
        ("Chromium", "Chromium", new[] {
            @"C:\Program Files\Chromium\Application\chromium.exe",
            @"C:\Program Files (x86)\Chromium\Application\chromium.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Chromium\Application\chromium.exe") }),
        ("Yandex Browser", "Yandex", new[] {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Yandex\YandexBrowser\Application\browser.exe") }),
        ("DuckDuckGo", "DuckDuckGo", new[] {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\DuckDuckGo.exe") }),
        ("Avast Secure Browser", "Avast", new[] {
            @"C:\Program Files\AVAST Software\Browser\Application\AvastBrowser.exe",
            @"C:\Program Files (x86)\AVAST Software\Browser\Application\AvastBrowser.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"AVAST Software\Browser\Application\AvastBrowser.exe") }),
        ("CCleaner Browser", "CCleaner", new[] {
            @"C:\Program Files (x86)\CCleaner Browser\Application\CCleanerBrowser.exe" }),
        ("Comodo Dragon", "Dragon", new[] {
            @"C:\Program Files\Comodo\Dragon\dragon.exe",
            @"C:\Program Files (x86)\Comodo\Dragon\dragon.exe" }),
        ("Torch", "Torch", new[] {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Torch\Application\torch.exe") }),
        ("Slimjet", "Slimjet", new[] {
            @"C:\Program Files\Slimjet\slimjet.exe",
            @"C:\Program Files (x86)\Slimjet\slimjet.exe" }),
        ("Naver Whale", "Whale", new[] {
            @"C:\Program Files\Naver\Naver Whale\Application\whale.exe",
            @"C:\Program Files (x86)\Naver\Naver Whale\Application\whale.exe" }),
        ("SeaMonkey", "SeaMonkey", new[] {
            @"C:\Program Files\SeaMonkey\seamonkey.exe",
            @"C:\Program Files (x86)\SeaMonkey\seamonkey.exe" }),
        ("Thorium", "Thorium", new[] {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Thorium\Application\thorium.exe"),
            @"C:\Program Files\Thorium\Application\thorium.exe",
            @"C:\Program Files (x86)\Thorium\Application\thorium.exe" }),
        ("Floorp", "Floorp", new[] {
            @"C:\Program Files\Floorp\floorp.exe" }),
        ("Zen Browser", "Zen", new[] {
            @"C:\Program Files\Zen Browser\zen.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Zen Browser\zen.exe") }),
        ("Waterfox", "Waterfox", new[] {
            @"C:\Program Files\Waterfox\waterfox.exe" }),
        ("LibreWolf", "LibreWolf", new[] {
            @"C:\Program Files\LibreWolf\librewolf.exe" }),
        ("Mullvad Browser", "Mullvad", new[] {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Mullvad\MullvadBrowser\Release\mullvad-browser.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Mullvad\MullvadBrowser\Release\mullvadbrowser.exe") }),
        ("Pale Moon", "PaleMoon", new[] {
            @"C:\Program Files\Pale Moon\palemoon.exe" }),
    };

    // Canonical order for the dropdowns: Firefox first (Shoaib's own
    // test — lowest block ratio), then Edge, Chrome, then the other
    // named Chromium browsers; anything unknown sorts after, by name.
    private static readonly string[] CanonicalKindOrder =
        { "Firefox", "Edge", "Chrome", "Brave", "Opera", "OperaGX", "Vivaldi", "Arc", "Dodo",
          "Chromium", "Yandex", "DuckDuckGo", "Waterfox", "LibreWolf", "Maxthon", "Avast",
          "CCleaner", "Dragon", "Torch", "Slimjet", "Whale", "Floorp", "Zen", "PaleMoon",
          "SeaMonkey", "Thorium", "Mullvad" };

    // v0.42: display name for a known kind (used for the faded
    // not-detected rows — the detection record only exists when the
    // browser IS installed). Falls back to the kind itself.
    public static string DisplayNameForKind(string kind)
    {
        foreach (var k in Known)
            if (string.Equals(k.Kind, kind, StringComparison.OrdinalIgnoreCase)) return k.Name;
        return kind;
    }

    // Engine test: only firefox.exe is the Firefox engine (BiDi
    // route, v0.28); everything else detected here launches as
    // Chromium (CDP debugging port).
    public static bool IsFirefoxBrowser(string? browser) =>
        string.Equals(browser, "Firefox", StringComparison.OrdinalIgnoreCase);

    // Any real browser choice (not the built-in WebView2 window).
    // Routes CDP / extension fill for ANY detected browser — not
    // just the old Edge/Chrome/Firefox trio.
    public static bool IsExternalBrowser(string? browser) =>
        !string.IsNullOrWhiteSpace(browser) &&
        !string.Equals(browser, "BuiltIn", StringComparison.OrdinalIgnoreCase);

    // v0.38: TRUE when the browser is launched through a Microsoft
    // Store execution alias instead of a classic exe — today only
    // DuckDuckGo (%LocalAppData%\Microsoft\WindowsApps\
    // DuckDuckGo.exe, a 0-byte alias). Launching the alias activates
    // the Store app and forwards the command-line args to it
    // (Microsoft: "Any command-line arguments are forwarded to the
    // application"), but the alias process itself exits at once by
    // design — so callers must NEVER treat its exit as the browser
    // closing, and must NEVER pass Chrome-only switches the app's
    // engine does not know (--user-data-dir, --new-window,
    // --load-extension). DuckDuckGo for Windows is CEF-based (DDG's
    // own help page: "We migrated our Windows browser from using
    // WebView2 to CEF"), and CEF honours the debugging-port switch
    // from the command line by default — so the CDP route goes
    // through the alias, it is not given up to a manual open.
    public static bool IsAliasLaunchedBrowser(string? browserKind) =>
        string.Equals(browserKind, "DuckDuckGo", StringComparison.OrdinalIgnoreCase);

    // Exe filename -> (display name, Kind). Anything else is an
    // UNKNOWN Chromium browser: Kind = sanitized exe name, engine
    // Chromium. Only firefox.exe is the Firefox engine — a Firefox
    // fork under another exe name is treated as Chromium (honest
    // limit: its exe does not announce its engine).
    private static (string Name, string Kind) ClassifyExe(string exePath)
    {
        var file = Path.GetFileName(exePath);
        var lower = file.ToLowerInvariant();
        return lower switch
        {
            "msedge.exe" => ("Microsoft Edge", "Edge"),
            "chrome.exe" => ("Google Chrome", "Chrome"),
            "firefox.exe" => ("Mozilla Firefox", "Firefox"),
            "brave.exe" => ("Brave", "Brave"),
            "opera.exe" when exePath.Contains("Opera GX", StringComparison.OrdinalIgnoreCase) => ("Opera GX", "OperaGX"),
            "opera.exe" => ("Opera", "Opera"),
            "vivaldi.exe" => ("Vivaldi", "Vivaldi"),
            "arc.exe" => ("Arc", "Arc"),
            "dodo.exe" => ("Dodo", "Dodo"),
            "chromium.exe" => ("Chromium", "Chromium"),
            // browser.exe is Yandex ONLY when the path says so — any
            // other app's browser.exe falls through to the unknown
            // arm below instead of being mislabelled Yandex.
            "browser.exe" when exePath.Contains("Yandex", StringComparison.OrdinalIgnoreCase) => ("Yandex Browser", "Yandex"),
            "duckduckgo.exe" => ("DuckDuckGo", "DuckDuckGo"),
            "avastbrowser.exe" => ("Avast Secure Browser", "Avast"),
            "ccleanerbrowser.exe" => ("CCleaner Browser", "CCleaner"),
            "dragon.exe" => ("Comodo Dragon", "Dragon"),
            "torch.exe" => ("Torch", "Torch"),
            "slimjet.exe" => ("Slimjet", "Slimjet"),
            "whale.exe" => ("Naver Whale", "Whale"),
            "waterfox.exe" => ("Waterfox", "Waterfox"),
            "librewolf.exe" => ("LibreWolf", "LibreWolf"),
            "maxthon.exe" => ("Maxthon", "Maxthon"),
            "thorium.exe" => ("Thorium", "Thorium"),
            "floorp.exe" => ("Floorp", "Floorp"),
            "zen.exe" => ("Zen Browser", "Zen"),
            "palemoon.exe" => ("Pale Moon", "PaleMoon"),
            "seamonkey.exe" => ("SeaMonkey", "SeaMonkey"),
            "mullvad-browser.exe" => ("Mullvad Browser", "Mullvad"),
            "mullvadbrowser.exe" => ("Mullvad Browser", "Mullvad"),
            _ => (DisplayNameForUnknownExe(file), KindForUnknownExe(file))
        };
    }

    private static string DisplayNameForUnknownExe(string file)
    {
        var baseName = Path.GetFileNameWithoutExtension(file);
        if (string.IsNullOrWhiteSpace(baseName)) return "Browser";
        return char.ToUpperInvariant(baseName[0]) + baseName[1..];
    }

    // Kind is the stable combo / save / profile key: letters +
    // digits only (it becomes a profile folder segment), first
    // letter upper.
    private static string KindForUnknownExe(string file)
    {
        var baseName = Path.GetFileNameWithoutExtension(file);
        var clean = string.Concat((baseName ?? "").Where(char.IsLetterOrDigit));
        if (clean.Length == 0) return "Browser";
        return char.ToUpperInvariant(clean[0]) + clean[1..];
    }

    // v0.29 (Item 1 fix): REAL browsers only. The generic scan used
    // to accept ANY exe in the Chromium layout (or any
    // StartMenuInternet registration), so Shoaib's laptop listed
    // every installed app as a "browser": VLC (media player),
    // WinRAR, OneDrive, dotnet, Wispr Flow (dictation app), SA
    // Facebook Automation, the app itself — and Internet Explorer
    // (dead) came in through the registry. A candidate is a browser
    // ONLY when (a) its exe name is a known browser binary, or (b)
    // its version resource's FileDescription / ProductName contains
    // "browser" — the generic gate that keeps unknown Chromium forks
    // in. Being installed is never enough.
    // v0.30: every name below was verified against the vendor's real
    // install (uninstaller / process listing, 2026-11-30) — no
    // invented names. "yandex.exe" was REMOVED (it does not exist:
    // Yandex Browser's exe is browser.exe). Dia is NOT here: its
    // Windows exe name could not be verified (Store package;
    // DiaInstaller.exe is only the installer) — the description gate
    // still catches it if its FileDescription says "browser".
    // Opera Mini is NOT here either: it is mobile-only, there is no
    // Windows exe for it.
    private static readonly string[] KnownBrowserExeNames =
    {
        "firefox.exe", "msedge.exe", "chrome.exe", "brave.exe",
        "opera.exe", "vivaldi.exe", "arc.exe", "dodo.exe",
        "chromium.exe", "whale.exe", "browser.exe", "maxthon.exe",
        "seamonkey.exe", "palemoon.exe", "waterfox.exe",
        "librewolf.exe", "thorium.exe", "floorp.exe", "zen.exe",
        "duckduckgo.exe", "avastbrowser.exe", "ccleanerbrowser.exe",
        "dragon.exe", "torch.exe", "slimjet.exe",
        "mullvad-browser.exe", "mullvadbrowser.exe",
    };

    // Never a browser, even if a version resource claims otherwise:
    // Internet Explorer is discontinued, and the app itself is not
    // a browser to launch accounts in.
    private static readonly string[] NeverBrowserExeNames =
    {
        "iexplore.exe", "outlookaccountmanager.exe",
    };

    // v0.32 — installer / updater binaries are NEVER browsers.
    // Shoaib's laptop listed SrBrowserUpdatev2039.exe and
    // SrBrowser2setupv2037.exe: SrBrowser installer/updater exes
    // whose FileDescription/ProductName contains "browser", so the
    // description gate passed them. Trace: the Chromium-layout
    // scan (a) already skips them via HelperExeMarkers, so they
    // came through the self-named branch (b) and/or the
    // %USERPROFILE% scan (c), neither of which had the helper
    // filter. IsRealBrowser is the single choke point every source
    // passes through, so the rule lives here — generic, not the two
    // names hardcoded. The real SrBrowser browser binary
    // (srbrowser.exe, if present) has none of these markers and is
    // unaffected; the rule also keeps future "ChromeSetup.exe"-style
    // junk out. "update" also covers "updater", "install" covers
    // "installer" and "uninstall"; "uninst" is the short
    // uninstaller form.
    private static readonly string[] InstallerExeMarkers =
        { "setup", "install", "update", "uninstall", "uninst", "patch" };

    // Shared by EVERY detection source (registry + install-layout
    // scan): a candidate reaches the dropdowns only through here.
    public static bool IsRealBrowser(string? exePath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath)) return false;
            var file = Path.GetFileName(exePath).ToLowerInvariant();
            if (InstallerExeMarkers.Any(m => file.Contains(m, StringComparison.Ordinal))) return false; // v0.32: installer/updater exes are never browsers (SrBrowserUpdatev2039 / SrBrowser2setupv2037).
            if (NeverBrowserExeNames.Contains(file)) return false;
            if (KnownBrowserExeNames.Contains(file)) return true;
            // Generic gate for unknown Chromium forks: the version
            // resource must call it a browser. A media player, a
            // dictation app, an archiver or a cloud-sync client
            // never says that about itself.
            var info = FileVersionInfo.GetVersionInfo(exePath);
            var text = ((info.FileDescription ?? "") + " " + (info.ProductName ?? "")).ToLowerInvariant();
            return text.Contains("browser", StringComparison.Ordinal);
        }
        catch { return false; }
    }

    // Generic source 1 — every browser Windows knows about registers
    // here (HKLM + HKCU \SOFTWARE\Clients\StartMenuInternet), named
    // or unknown. The default value is the display name,
    // shell\open\command is the launch command. A Store app whose
    // command is not a file path (shell:AppsFolder...) is skipped —
    // there is no exe to launch. Every candidate also passes
    // IsRealBrowser — a registration alone never makes an app a
    // browser (Internet Explorer registers here too, and it is dead).
    private static List<InstalledBrowser> DetectFromStartMenuInternet()
    {
        var found = new List<InstalledBrowser>();
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
                using var clients = baseKey.OpenSubKey(@"SOFTWARE\Clients\StartMenuInternet");
                if (clients == null) continue;
                foreach (var subName in clients.GetSubKeyNames())
                {
                    try
                    {
                        using var sub = clients.OpenSubKey(subName);
                        if (sub == null) continue;
                        var display = (sub.GetValue(null) as string)?.Trim();
                        using var cmd = sub.OpenSubKey(@"shell\open\command");
                        var command = (cmd?.GetValue(null) as string)?.Trim();
                        var exe = ParseExeFromCommand(command);
                        if (exe == null || !File.Exists(exe)) continue;
                        if (!IsRealBrowser(exe)) continue; // v0.29 fix: registration alone never makes an app a browser (IE, dead, registers here too).
                        var (name, kind) = ClassifyExe(exe);
                        found.Add(new InstalledBrowser(
                            string.IsNullOrEmpty(display) ? name : display, exe, kind));
                    }
                    catch { /* one broken registration never kills detection */ }
                }
            }
            catch { /* registry unavailable (e.g. non-Windows) — skip */ }
        }
        return found;
    }

    private static string? ParseExeFromCommand(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        var expanded = Environment.ExpandEnvironmentVariables(command.Trim());
        string candidate;
        if (expanded.StartsWith("\"", StringComparison.Ordinal))
        {
            var end = expanded.IndexOf('"', 1);
            if (end <= 1) return null;
            candidate = expanded[1..end];
        }
        else
        {
            var exeIdx = expanded.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIdx < 0) return null;
            candidate = expanded[..(exeIdx + 4)];
        }
        candidate = candidate.Trim();
        return candidate.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? candidate : null;
    }

    // Generic source 2 — the Chromium install layout, any vendor:
    //   <root>\<Product>\Application\<exe>           (Chrome/Brave/Vivaldi style, depth 1)
    //   <root>\<Vendor>\<Product>\Application\<exe>  (depth 2, e.g. LocalAppData\Google\Chrome\...)
    //   <root>\<Product>\<Product>.exe               (self-named exe: Arc\Arc.exe, Opera\opera.exe)
    // An unknown Chromium browser in one of these layouts is still
    // detected — but EVERY candidate passes IsRealBrowser first
    // (known browser exe name, or "browser" in the version
    // resource's FileDescription/ProductName). Without that gate the
    // scan listed every installed app as a browser (VLC, WinRAR,
    // OneDrive, dotnet, Wispr Flow, the app itself). The helper-exe
    // skip (chrome_proxy, updaters, crash handlers) and the
    // self-named rule stay as cheap pre-filters.
    private static readonly string[] HelperExeMarkers =
        { "proxy", "setup", "uninstall", "unins", "update", "crash", "helper", "service", "installer" };

    private static List<InstalledBrowser> ScanInstallRootsForChromium()
    {
        var found = new List<InstalledBrowser>();
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            localAppData,
            Path.Combine(localAppData, "Programs"),
        };
        foreach (var root in roots)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
            string[] dirs;
            try { dirs = Directory.GetDirectories(root); }
            catch { continue; }
            foreach (var dir in dirs) found.AddRange(ScanProductDir(dir));
            foreach (var dir in dirs)
            {
                string[] sub;
                try { sub = Directory.GetDirectories(dir); }
                catch { continue; }
                foreach (var s in sub) found.AddRange(ScanProductDir(s));
            }
        }
        return found;
    }

    private static List<InstalledBrowser> ScanProductDir(string dir)
    {
        var found = new List<InstalledBrowser>();
        // (a) Chromium Application layout.
        var appDir = Path.Combine(dir, "Application");
        if (Directory.Exists(appDir))
        {
            string[] exes;
            try { exes = Directory.GetFiles(appDir, "*.exe"); }
            catch { exes = Array.Empty<string>(); }
            foreach (var exe in exes)
            {
                var baseName = Path.GetFileNameWithoutExtension(exe).ToLowerInvariant();
                if (HelperExeMarkers.Any(m => baseName.Contains(m, StringComparison.Ordinal))) continue;
                if (!IsRealBrowser(exe)) continue; // v0.29 fix: only real browsers (VLC/WinRAR/OneDrive/dotnet never list here).
                var (name, kind) = ClassifyExe(exe);
                found.Add(new InstalledBrowser(name, exe, kind));
            }
        }
        // (b) Self-named exe directly in the product dir.
        string[] direct;
        try { direct = Directory.GetFiles(dir, "*.exe"); }
        catch { return found; }
        var dirName = new string(Path.GetFileName(dir).Where(char.IsLetterOrDigit).ToArray());
        foreach (var exe in direct)
        {
            var baseName = Path.GetFileNameWithoutExtension(exe);
            var clean = new string(baseName.Where(char.IsLetterOrDigit).ToArray());
            if (clean.Length == 0 || !clean.Equals(dirName, StringComparison.OrdinalIgnoreCase)) continue;
            if (!IsRealBrowser(exe)) continue; // v0.29 fix: self-named is not enough — desktop-launcher.exe, vlc.exe, winrar.exe are self-named too, and none is a browser.
            var (name, kind) = ClassifyExe(exe);
            found.Add(new InstalledBrowser(name, exe, kind));
        }
        return found;
    }

    // Generic source 3 — %USERPROFILE% depth-4 scan (v0.30):
    // portable browsers and per-user installs the layout scan
    // misses. PortableApps-style layouts live here (e.g.
    // Desktop\FirefoxPortable\App\Firefox\firefox.exe), as do
    // versioned per-user installs (Maxthon:
    // AppData\Local\Maxthon\<version>\Maxthon.exe — the versioned
    // folder defeats the self-named check) and Store execution
    // aliases (DuckDuckGo:
    // AppData\Local\Microsoft\WindowsApps\DuckDuckGo.exe — a 0-byte
    // alias, so only its known exe name lets it pass; a version
    // resource read on it would be empty). Depth is capped at 4
    // folder levels and the whole walk at 8 seconds, and OneDrive /
    // tool caches / hidden dot-dirs are skipped — a full-drive scan
    // would be slow and is NOT done (honest limit: a browser buried
    // deeper than 4 levels, or on another drive, is not found).
    // EVERY exe still passes IsRealBrowser first.
    private static List<InstalledBrowser> ScanUserProfileForBrowsers()
    {
        var found = new List<InstalledBrowser>();
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(profile) || !Directory.Exists(profile)) return found;
        var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "OneDrive", "node_modules", ".cache", ".nuget", ".dotnet",
            ".vscode", ".git", "Application Data", "Cookies",
            "Local Settings", "Recent", "SendTo", "Templates",
            "Start Menu", "My Documents", "3D Objects", "Saved Games",
            "Searches", "Links", "Contacts", "Favorites",
        };
        var sw = Stopwatch.StartNew();
        void Scan(string dir, int depth)
        {
            if (sw.Elapsed.TotalSeconds > 8 || depth > 4) return;
            string[] files;
            try { files = Directory.GetFiles(dir, "*.exe"); }
            catch { return; }
            foreach (var exe in files)
            {
                try
                {
                    if (!IsRealBrowser(exe)) continue;
                    var (name, kind) = ClassifyExe(exe);
                    found.Add(new InstalledBrowser(name, exe, kind));
                }
                catch { /* one unreadable exe never kills the scan */ }
            }
            if (depth >= 4) return;
            string[] sub;
            try { sub = Directory.GetDirectories(dir); }
            catch { return; }
            foreach (var s in sub)
            {
                var leaf = Path.GetFileName(s);
                if (string.IsNullOrEmpty(leaf)) continue;
                if (skip.Contains(leaf)) continue;
                if (leaf.StartsWith(".", StringComparison.Ordinal)) continue; // hidden tool dirs (.cache, .nuget, ...)
                Scan(s, depth + 1);
                if (sw.Elapsed.TotalSeconds > 8) return;
            }
        }
        Scan(profile, 0);
        return found;
    }

    public List<InstalledBrowser> DetectInstalled()
    {
        var found = new List<InstalledBrowser>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(InstalledBrowser b)
        {
            if (string.IsNullOrWhiteSpace(b.ExePath)) return;
            if (b.Kind.Equals("BuiltIn", StringComparison.OrdinalIgnoreCase)) return; // never a Kind
            if (!seen.Add(b.ExePath)) return;
            found.Add(b);
        }
        // 1. Named list (canonical order, standard paths).
        foreach (var (name, kind, paths) in Known)
            foreach (var p in paths)
            {
                try { if (File.Exists(p)) { Add(new InstalledBrowser(name, p, kind)); break; } }
                catch { }
            }
        // 2. Registry — every registered browser, named or unknown.
        try { foreach (var b in DetectFromStartMenuInternet()) Add(b); } catch { }
        // 3. Generic install-layout scan — any Chromium browser.
        try { foreach (var b in ScanInstallRootsForChromium()) Add(b); } catch { }
        // 4. %USERPROFILE% depth-4 scan — portable + versioned per-user installs.
        try { foreach (var b in ScanUserProfileForBrowsers()) Add(b); } catch { }
        // Canonical kinds first (Firefox → Edge → Chrome → Brave → …),
        // anything unknown after, by name — deterministic, no surprises.
        return found
            .OrderBy(b => { var i = Array.IndexOf(CanonicalKindOrder, b.Kind); return i < 0 ? CanonicalKindOrder.Length : i; })
            .ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    // Per-account persistent profile (v0.16, Task 8 — verified, not
    // new): LocalAppData\OutlookAccountManager\Profiles\<Browser>\
    // <safe-email>. Same account + same proxy config => SAME folder
    // every time (cookies/state survive — a real Edge profile behaves
    // this way, a throwaway empty profile does not). NEVER shared
    // across accounts: the email segment is the isolation, and the
    // proxy-suffixed folders (BrowserWindow.EnvProfileDir) only append
    // "-px<hash>" to THIS account's own folder — never another
    // account's. A BLANK email (the "open a blank built-in window"
    // path, no account selected) used to resolve to the bare
    // ...\Profiles\BuiltIn\ folder itself — the PARENT of every
    // per-account profile — so two blank windows shared one profile.
    // A blank window has no account to persist for, so it gets its
    // own unique session folder that can never collide with an
    // account's folder or another blank window's.
    public string ProfileDirFor(Account a)
    {
        if (string.IsNullOrWhiteSpace(a.Email))
        {
            var blankDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "OutlookAccountManager", "Profiles", a.Browser, "_blank-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(blankDir);
            return blankDir;
        }
        // v0.41 (Item G): the sign-in lives in the EFFECTIVE dir
        // (recorded at session start — a fresh-retry dir or a
        // suffixed session dir), not the default dir. Honor it when
        // it is still there; anything outside the Profiles root or
        // missing falls back to the default dir below. The stored
        // value is a full path (machine-local); a leaf alone is
        // never trusted.
        if (!string.IsNullOrWhiteSpace(a.EffectiveProfileDir))
        {
            var root = Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "OutlookAccountManager", "Profiles"));
            var full = Path.GetFullPath(a.EffectiveProfileDir.Trim());
            if (full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && Directory.Exists(full)) return full;
        }
        var safe = string.Concat(a.Email.Select(ch => char.IsLetterOrDigit(ch) || ch is '.' or '-' or '_' ? ch : '_'));
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OutlookAccountManager", "Profiles", a.Browser, safe);
        Directory.CreateDirectory(dir);
        return dir;
    }

    // v0.27 (Item 3e): a FRESH profile for a blocked retry — a new
    // unique dir under the same account folder (never the persistent
    // one above), so a retry after a Microsoft block never reuses
    // the profile the block was seen on. BuiltIn + CDP only: the
    // EXTENSION path must keep the persistent dir (the extension
    // lives in it — a fresh dir would lose the installed extension),
    // so callers pass freshProfile only on those two paths. The old
    // dir is never deleted (the account's cookies stay for the
    // Manager's own browser opens).
    public string ProfileDirForFresh(Account a)
    {
        var baseDir = ProfileDirFor(a);
        var fresh = baseDir + "-fresh-" + Guid.NewGuid().ToString("N")[..8];
        Directory.CreateDirectory(fresh);
        return fresh;
    }

    // Opens one account in its own profile. Returns the started process
    // (null for the built-in browser, which is an in-app WebView2 window).
    // proxyArg is "--proxy-server" value ("host:port" or
    // "http://user:pass@host:port"); Chromium browsers (Edge/Chrome) take it
    // as a launch arg. Firefox has no --proxy-server CLI flag, so a proxy
    // cannot be applied to Firefox from here — it opens without one.
    // v0.42 (login persist): the extension path launched Firefox with
    // "-profile <dir>" and NO -no-remote — the same swallow the CDP
    // path fixed in 0.14/0.15. If the user's Firefox was already
    // running (their default profile), the new process handed its
    // command line to the running instance and exited at once: the
    // window opened in the DEFAULT Firefox profile (the sign-in was
    // saved there), the tool's per-account dir stayed empty, and a
    // later Dashboard Open (Firefox no longer running) opened the
    // empty per-account profile and asked to sign in again. Launch
    // WITH -no-remote when the profile is free (a foreign Firefox
    // cannot swallow it); when the TOOL's own Firefox already holds
    // this dir, launch WITHOUT -no-remote so the URL opens in the
    // existing window on the same profile.
    private static string FirefoxProfileArgs(string profile)
    {
        if (CdpBrowserService.IsProfileLockLive(profile, out _))
            return $"-profile \"{profile}\"";
        CdpBrowserService.TryClearStaleProfileLock(profile);
        return $"-no-remote -profile \"{profile}\"";
    }

    // v0.42 (login persist): true when the profile dir holds any
    // browser state at all (cookies, history, prefs, …) — i.e. a
    // sign-in COULD be saved there. An empty / fresh dir has none.
    // Markers are checked at depth ≤ 2, capped, so a huge profile
    // never stalls the open. The built-in + proxy env dir is
    // <base>-px<hash> (BrowserWindow.EnvProfileDir) — the base itself
    // stays empty, so its -px* siblings count too.
    private static readonly string[] SavedLoginMarkers =
        { "Cookies", "cookies.sqlite", "Login Data", "History", "Preferences", "places.sqlite", "prefs.js", "Web Data", "Network", "Local Storage", "Session Storage", "EBWebView", "Default" };
    public static bool ProfileHasSavedLogin(string profileDir)
    {
        if (string.IsNullOrEmpty(profileDir)) return false;
        if (HasSavedLoginMarkers(profileDir)) return true;
        try
        {
            var parent = Path.GetDirectoryName(profileDir);
            var leaf = Path.GetFileName(profileDir);
            if (!string.IsNullOrEmpty(parent) && !string.IsNullOrEmpty(leaf) && Directory.Exists(parent))
            {
                foreach (var sib in Directory.EnumerateDirectories(parent, leaf + "-px*"))
                {
                    if (HasSavedLoginMarkers(sib)) return true;
                }
            }
        }
        catch { /* a warning that fails changes nothing */ }
        return false;
    }
    private static bool HasSavedLoginMarkers(string dir)
    {
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
        try
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(dir))
            {
                var name = Path.GetFileName(entry);
                if (SavedLoginMarkers.Contains(name, StringComparer.OrdinalIgnoreCase)) return true;
                if (Directory.Exists(entry))
                {
                    foreach (var sub in Directory.EnumerateFileSystemEntries(entry))
                    {
                        var subName = Path.GetFileName(sub);
                        if (SavedLoginMarkers.Contains(subName, StringComparer.OrdinalIgnoreCase)) return true;
                    }
                }
            }
        }
        catch { return false; }
        return false;
    }

    public Process? OpenAccount(Account a, string url, List<BrowserWindowInfo> running, string? proxyArg = null)
    {
        if (a.Browser == "BuiltIn") return null; // handled by BrowserWindow (WebView2)
        var installed = DetectInstalled();
        var browser = installed.FirstOrDefault(b => b.Kind.Equals(a.Browser, StringComparison.OrdinalIgnoreCase)
                      || b.Name.Equals(a.Browser, StringComparison.OrdinalIgnoreCase))
                      ?? installed.FirstOrDefault();
        if (browser == null)
            throw new InvalidOperationException("No browser is installed. Install one, or use the built-in browser.");
        var profile = ProfileDirFor(a);
        // v0.17 (Task 2) — VERIFIED, not new: every bulk entry
        // already launches in its OWN persistent per-account
        // profile dir (ProfileDirFor: one folder per email) with
        // --new-window. Single-instance is per profile dir, so a
        // Chrome already running on the user's default profile
        // cannot absorb this launch into its existing maximized
        // window, and --new-window forces a separate window even
        // when this profile is already open. A FRESH dir per window
        // is deliberately NOT used here: the extension lives in
        // this persistent profile (forcelist / installed state)
        // and the account's cookies with it — a throwaway dir
        // would open with NO extension, i.e. no auto-fill. The
        // CDP path does the same per-window reservation
        // (ReserveProfileDirLocked: "<dir>", "<dir>-2", ...).
        var proxy = !string.IsNullOrEmpty(proxyArg) && !browser.Kind.Equals("Firefox", StringComparison.OrdinalIgnoreCase)
            ? $" --proxy-server=\"{proxyArg}\""
            : "";
        // v0.21 (Item 2): Firefox first-run prefs (user.js) before
        // the launch; Chromium gets the first-run suppress flags.
        // v0.25 (Item 12): Firefox proxy prefs too — Firefox has no
        // --proxy-server flag, so without user.js the proxy was
        // silently ignored on this path.
        if (browser.Kind.Equals("Firefox", StringComparison.OrdinalIgnoreCase)) { WriteFirefoxFirstRunPrefs(profile); WriteFirefoxProxyPrefs(profile, proxyArg); }
        // v0.38: DuckDuckGo (alias launch) gets NO --user-data-dir /
        // --new-window — its CEF engine does not know those Chrome
        // switches, and there is no per-account profile dir for it
        // (DDG runs on its own single profile). The bare URL arg is
        // what the Store app opens; the proxy switch still applies.
        var args = browser.Kind switch
        {
            "Firefox" => $"{FirefoxProfileArgs(profile)}{FirefoxMobileSizeFlags} -new-window \"{url}\"",
            _ when IsAliasLaunchedBrowser(browser.Kind) => $"{ChromiumMobileSizeFlags}{ChromiumFirstRunFlags} \"{url}\"{proxy}",
            _ => $"--user-data-dir=\"{profile}\"{ChromiumMobileSizeFlags}{ChromiumFirstRunFlags} --new-window \"{url}\"{proxy}"
        };
        var psi = new ProcessStartInfo(browser.ExePath, args) { UseShellExecute = false };
        Process proc;
        try { proc = Process.Start(psi) ?? throw new InvalidOperationException("The browser process did not start."); }
        catch (Exception ex) { throw new InvalidOperationException("Browser launch failed: " + ex.Message, ex); }
        running.Add(new BrowserWindowInfo { AccountEmail = a.Email, Browser = browser.Name, ProcessId = proc.Id });
        return proc;
    }

    // Opens one installed browser to a URL in its own default profile
    // dir (no account attached) — used when there is no account to open,
    // e.g. "Open browser with extension" for Firefox, which has no
    // --load-extension flag. Chromium gets --user-data-dir; Firefox gets
    // -profile. A proxy cannot be applied to Firefox from here (no
    // --proxy-server CLI flag) — it opens on System IP.
    public Process? OpenBrowserToUrl(string kind, string url)
    {
        var installed = DetectInstalled();
        var browser = installed.FirstOrDefault(b => b.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase)
                      || b.Name.Equals(kind, StringComparison.OrdinalIgnoreCase))
                      ?? installed.FirstOrDefault();
        if (browser == null)
            throw new InvalidOperationException("No browser is installed. Install one, or use the built-in browser.");
        var profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OutlookAccountManager", "Profiles", browser.Kind, "Default");
        // v0.38: no profile dir for an alias-launched browser
        // (DuckDuckGo) — it never uses one, so no empty folder.
        if (!IsAliasLaunchedBrowser(browser.Kind)) Directory.CreateDirectory(profile);
        // v0.21 (Item 2): same first-run suppression as OpenAccount.
        // v0.25 (Item 12): clear any stale proxy prefs on this shared
        // Default profile — this helper opens on System IP by design.
        if (browser.Kind.Equals("Firefox", StringComparison.OrdinalIgnoreCase)) { WriteFirefoxFirstRunPrefs(profile); WriteFirefoxProxyPrefs(profile, null); }
        // v0.38: DuckDuckGo — same plain-args shape as OpenAccount
        // (no --user-data-dir / --new-window; CEF ignores them).
        var args = browser.Kind switch
        {
            "Firefox" => $"{FirefoxProfileArgs(profile)}{FirefoxMobileSizeFlags} -new-window \"{url}\"",
            _ when IsAliasLaunchedBrowser(browser.Kind) => $"{ChromiumMobileSizeFlags}{ChromiumFirstRunFlags} \"{url}\"",
            _ => $"--user-data-dir=\"{profile}\"{ChromiumMobileSizeFlags}{ChromiumFirstRunFlags} --new-window \"{url}\""
        };
        var psi = new ProcessStartInfo(browser.ExePath, args) { UseShellExecute = false };
        try { return Process.Start(psi) ?? throw new InvalidOperationException("The browser process did not start."); }
        catch (Exception ex) { throw new InvalidOperationException("Browser launch failed: " + ex.Message, ex); }
    }

    // Opens Edge/Chrome once with the extension loaded from the app's
    // extension folder (--load-extension, session-only). The browser
    // must NOT already be running with the default profile, or the new
    // flags are ignored (Chrome reuses the running process). Shows a
    // developer-mode notice; the extension unloads on browser restart.
    // This is the one-click fallback while the forcelist/store routes
    // are not in place — NOT a permanent install.
    public Process? OpenBrowserWithExtension(string kind)
    {
        // v0.38: DuckDuckGo can NEVER load this extension — it only
        // supports Bitwarden and LastPass, from its own Settings >
        // Password Manager Extensions (DDG help page: "most
        // extensions aren't compatible with our browser as-is").
        // Say so plainly instead of launching it with a dead
        // --load-extension flag; the CDP method is the automated
        // route for DuckDuckGo. No silent fallback to another
        // browser when DuckDuckGo was explicitly asked for, either.
        if (IsAliasLaunchedBrowser(kind))
            throw new InvalidOperationException("DuckDuckGo cannot load this extension — it only supports Bitwarden and LastPass from its own Settings > Password Manager Extensions. Use the CDP method for DuckDuckGo, or pick Edge or Chrome for the extension.");
        var installed = DetectInstalled();
        var browser = installed.FirstOrDefault(b => (b.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase) || b.Name.Equals(kind, StringComparison.OrdinalIgnoreCase)) && !b.Kind.Equals("Firefox", StringComparison.OrdinalIgnoreCase) && !IsAliasLaunchedBrowser(b.Kind))
                      ?? installed.FirstOrDefault(b => !b.Kind.Equals("Firefox", StringComparison.OrdinalIgnoreCase) && !IsAliasLaunchedBrowser(b.Kind));
        if (browser == null)
            throw new InvalidOperationException("No Chromium browser install found.");
        var extDir = NativeHostBridge.InstalledExtensionDir;
        if (!Directory.Exists(extDir) || !File.Exists(Path.Combine(extDir, "manifest.json")))
            throw new InvalidOperationException("Extension folder not found next to the app — reinstall the app.");
        // v0.21 (Item 2): first-run suppress flags — a fresh default
        // profile would otherwise show the welcome / default-browser
        // screens before the signup page.
        var args = $"--load-extension=\"{extDir}\"{ChromiumMobileSizeFlags}{ChromiumFirstRunFlags} --new-window \"{MicrosoftSignupUrl}\"";
        var psi = new ProcessStartInfo(browser.ExePath, args) { UseShellExecute = false };
        try { return Process.Start(psi) ?? throw new InvalidOperationException("The browser process did not start."); }
        catch (Exception ex) { throw new InvalidOperationException("Browser launch failed: " + ex.Message, ex); }
    }

    public static bool IsValidEmail(string email)
    {
        try { var addr = new System.Net.Mail.MailAddress(email); return addr.Address == email.Trim(); }
        catch { return false; }
    }

    public static string GenerateSecurePassword()
    {
        const string chars = "abcdefghjkmnpqrstuvwxyzABCDEFGHJKMNPQRSTUVWXYZ23456789!@#$%&*";
        var bytes = new byte[16];
        System.Security.Cryptography.RandomNumberGenerator.Fill(bytes);
        return new string(bytes.Select(b => chars[b % chars.Length]).ToArray());
    }
}
