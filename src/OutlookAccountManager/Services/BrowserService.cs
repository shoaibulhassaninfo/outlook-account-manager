using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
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

    public record InstalledBrowser(string Name, string ExePath, string Kind);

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
    };

    public List<InstalledBrowser> DetectInstalled()
    {
        var found = new List<InstalledBrowser>();
        foreach (var (name, kind, paths) in Known)
            foreach (var p in paths)
                if (File.Exists(p)) { found.Add(new InstalledBrowser(name, p, kind)); break; }
        return found;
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
        var safe = string.Concat(a.Email.Select(ch => char.IsLetterOrDigit(ch) || ch is '.' or '-' or '_' ? ch : '_'));
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OutlookAccountManager", "Profiles", a.Browser, safe);
        Directory.CreateDirectory(dir);
        return dir;
    }

    // Opens one account in its own profile. Returns the started process
    // (null for the built-in browser, which is an in-app WebView2 window).
    // proxyArg is "--proxy-server" value ("host:port" or
    // "http://user:pass@host:port"); Chromium browsers (Edge/Chrome) take it
    // as a launch arg. Firefox has no --proxy-server CLI flag, so a proxy
    // cannot be applied to Firefox from here — it opens without one.
    public Process? OpenAccount(Account a, string url, List<BrowserWindowInfo> running, string? proxyArg = null)
    {
        if (a.Browser == "BuiltIn") return null; // handled by BrowserWindow (WebView2)
        var installed = DetectInstalled();
        var browser = installed.FirstOrDefault(b => b.Kind.Equals(a.Browser, StringComparison.OrdinalIgnoreCase))
                      ?? installed.FirstOrDefault();
        if (browser == null)
            throw new InvalidOperationException("No supported browser is installed (Edge, Chrome or Firefox). Install one, or use the built-in browser.");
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
        var args = browser.Kind switch
        {
            "Firefox" => $"-profile \"{profile}\" -new-window \"{url}\"",
            _ => $"--user-data-dir=\"{profile}\" --new-window \"{url}\"{proxy}"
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
        var browser = installed.FirstOrDefault(b => b.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase))
                      ?? installed.FirstOrDefault();
        if (browser == null)
            throw new InvalidOperationException("No supported browser is installed (Edge, Chrome or Firefox). Install one, or use the built-in browser.");
        var profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OutlookAccountManager", "Profiles", browser.Kind, "Default");
        Directory.CreateDirectory(profile);
        var args = browser.Kind switch
        {
            "Firefox" => $"-profile \"{profile}\" -new-window \"{url}\"",
            _ => $"--user-data-dir=\"{profile}\" --new-window \"{url}\""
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
        var installed = DetectInstalled();
        var browser = installed.FirstOrDefault(b => b.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase) && !b.Kind.Equals("Firefox", StringComparison.OrdinalIgnoreCase))
                      ?? installed.FirstOrDefault(b => !b.Kind.Equals("Firefox", StringComparison.OrdinalIgnoreCase));
        if (browser == null)
            throw new InvalidOperationException("No Edge or Chrome install found.");
        var extDir = NativeHostBridge.InstalledExtensionDir;
        if (!Directory.Exists(extDir) || !File.Exists(Path.Combine(extDir, "manifest.json")))
            throw new InvalidOperationException("Extension folder not found next to the app — reinstall the app.");
        var args = $"--load-extension=\"{extDir}\" --new-window \"{MicrosoftSignupUrl}\"";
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
