// Minimal stubs for the types the REAL CdpBrowserService.cs needs —
// only what it touches (BrowserFillData's fill fields, the three
// fill event-arg types, BrowserService.DetectInstalled +
// InstalledBrowser, plus the v0.21 first-run members the launcher
// uses: ChromiumFirstRunFlags + WriteFirefoxFirstRunPrefs, plus the
// v0.25 Item 11 CreationOutcome the driver's Outcome property
// returns). Everything else in the service under test is the shipped
// code, linked from src/ (see the csproj).
using System;
using System.Collections.Generic;

namespace OutlookAccountManager.Models
{
    public sealed class BrowserFillData
    {
        public string? Email { get; set; }
        public string? Username { get; set; }
        public string? Password { get; set; }
        public string? FirstName { get; set; }
        public string? LastName { get; set; }
        public DateTime? Dob { get; set; }
        public string? Country { get; set; }
        public string? RecoveryEmail { get; set; }
        public bool SkipRecoveryEmail { get; set; } = true;
        // v0.37 (Item 2): mirror of the REAL Models.cs field — a bulk
        // row retry seeds the fresh session in retry mode so the
        // known-taken name is never filled FULL again.
        public int TakenAttempts { get; set; }
    }

    // v0.25 (Item 11): mirror of the REAL CreationOutcome in
    // Models/Models.cs (same shape, verbatim) — the linked
    // CdpBrowserService.cs returns it from its Outcome property.
    public enum CreationOutcomeKind { Unknown, Created, TwoFactorDone, Failed }

    public sealed class CreationOutcome
    {
        public CreationOutcomeKind Kind { get; }
        public string Reason { get; }
        public CreationOutcome(CreationOutcomeKind kind, string reason = "")
        {
            Kind = kind;
            Reason = reason ?? "";
        }
        public static CreationOutcome Unknown(string reason = "") => new(CreationOutcomeKind.Unknown, reason);
        public static CreationOutcome Created() => new(CreationOutcomeKind.Created);
        public static CreationOutcome TwoFactorDone() => new(CreationOutcomeKind.TwoFactorDone);
        public static CreationOutcome Failed(string reason) => new(CreationOutcomeKind.Failed, reason);
    }
}

namespace OutlookAccountManager.Views
{
    public sealed class FillChallengeEventArgs : EventArgs
    {
        public string Kind { get; }
        public string Email { get; }
        public FillChallengeEventArgs(string kind, string email) { Kind = kind; Email = email; }
    }

    public sealed class UsernameAcceptedEventArgs : EventArgs
    {
        public string OriginalEmail { get; }
        public string Username { get; }
        public UsernameAcceptedEventArgs(string originalEmail, string username)
        { OriginalEmail = originalEmail; Username = username; }
    }

    public sealed class FillBlockedEventArgs : EventArgs
    {
        public string Email { get; }
        public string Text { get; }
        public FillBlockedEventArgs(string email, string text) { Email = email; Text = text; }
    }

    // v0.18 (Item 2): the DOB would not fill — the engine's
    // dobFailure reason. Mirror of the real type in
    // BrowserWindow.xaml.cs (same shape as FillBlockedEventArgs).
    // v0.36: DobLog rides with the failure (the DOB step's
    // plain-language trail) — keep the mirror in sync.
    public sealed class FillDobFailedEventArgs : EventArgs
    {
        public string Email { get; }
        public string Reason { get; }
        public string DobLog { get; }
        public FillDobFailedEventArgs(string email, string reason, string dobLog = "") { Email = email; Reason = reason; DobLog = dobLog; }
    }

    // v0.43 (Item 10): the Microsoft Loading interstitial (black
    // page, spinner, "Loading...") after the DOB Next. Mirror of
    // the real type in BrowserWindow.xaml.cs (email only).
    public sealed class FillLoadingEventArgs : EventArgs
    {
        public string Email { get; }
        public FillLoadingEventArgs(string email) { Email = email; }
    }

    // v0.50 (Item 10): the user typed the DOB himself on the page.
    // Mirror of the real type in BrowserWindow.xaml.cs (email + the
    // typed DOB in yyyy-MM-dd).
    public sealed class FillDobTypedEventArgs : EventArgs
    {
        public string Email { get; }
        public string Dob { get; }
        public FillDobTypedEventArgs(string email, string dob) { Email = email; Dob = dob; }
    }

    // v0.50 (Item 9): the "A quick note" notice is showing but its OK
    // button could not be found. Mirror of the real type in
    // BrowserWindow.xaml.cs (email + what the engine saw on the page).
    public sealed class NoticeNoButtonEventArgs : EventArgs
    {
        public string Email { get; }
        public string Diag { get; }
        public NoticeNoButtonEventArgs(string email, string diag) { Email = email; Diag = diag; }
    }

    // v0.50 (Item 11): the 2FA wizard's key page shows but the secret
    // key cannot be read. Mirror of the real type in
    // BrowserWindow.xaml.cs (the reason only — no key material).
    public sealed class TwoFactorKeyUnreadableEventArgs : EventArgs
    {
        public string Diag { get; }
        public TwoFactorKeyUnreadableEventArgs(string diag) { Diag = diag; }
    }

    // v0.29 (Item 7): a text field would not verify (email /
    // password / name / recovery) — the engine's writeFailure
    // reason. Mirror of the real type in BrowserWindow.xaml.cs
    // (same shape as FillDobFailedEventArgs).
    public sealed class FillWriteFailedEventArgs : EventArgs
    {
        public string Email { get; }
        public string Reason { get; }
        public FillWriteFailedEventArgs(string email, string reason) { Email = email; Reason = reason; }
    }

    // v0.25 (Item 10): the 2FA wizard event-arg types. Mirrors of the
    // real types in BrowserWindow.xaml.cs (same shapes) — the linked
    // CdpBrowserService.cs raises them, and this project cannot link
    // the WPF BrowserWindow file.
    public sealed class TwoFactorKeyEventArgs : EventArgs
    {
        public string Email { get; }
        public string Key { get; }
        public TwoFactorKeyEventArgs(string email, string key) { Email = email; Key = key; }
    }

    public sealed class TwoFactorRecoveryCodeEventArgs : EventArgs
    {
        public string Email { get; }
        public string RecoveryCode { get; }
        public TwoFactorRecoveryCodeEventArgs(string email, string recoveryCode) { Email = email; RecoveryCode = recoveryCode; }
    }

    public sealed class TwoFactorCompletedEventArgs : EventArgs
    {
        public string Email { get; }
        public string? RecoveryCode { get; }
        public TwoFactorCompletedEventArgs(string email, string? recoveryCode) { Email = email; RecoveryCode = recoveryCode; }
    }

    // v0.51 (Items 1/2/3): the four new driver events. Mirrors of
    // the real types in BrowserWindow.xaml.cs (same shapes) — the
    // linked CdpBrowserService.cs raises them, and this project
    // cannot link the WPF BrowserWindow file. A new event-arg type
    // on the CDP driver MUST get a mirror here, or this test project
    // fails to compile (CS0246) and the whole build.ps1 stops.
    public sealed class NoticeClickedEventArgs : EventArgs
    {
        public string Email { get; }
        public string Step { get; }
        // v0.53 (Item 3): mirror of the Diag property in
        // BrowserWindow.xaml.cs — the page's actual words (capture).
        public string Diag { get; }
        public NoticeClickedEventArgs(string email, string step, string diag = "") { Email = email; Step = step; Diag = diag; }
    }

    public sealed class FillStillWaitingEventArgs : EventArgs
    {
        public string Email { get; }
        public string Kind { get; }
        public string Step { get; }
        public FillStillWaitingEventArgs(string email, string kind, string step) { Email = email; Kind = kind; Step = step; }
    }

    public sealed class TwoFactorCodePutEventArgs : EventArgs
    {
        public string Email { get; }
        public bool Ok { get; }
        public int Attempt { get; }
        public TwoFactorCodePutEventArgs(string email, bool ok, int attempt) { Email = email; Ok = ok; Attempt = attempt; }
    }

    public sealed class TwoFactorStalledEventArgs : EventArgs
    {
        public string Email { get; }
        public string Url { get; }
        public TwoFactorStalledEventArgs(string email, string url) { Email = email; Url = url; }
    }

    // v0.52 (Items 3-4): mirrors of the REAL arg classes in
    // BrowserWindow.xaml.cs — the test project links
    // CdpBrowserService.cs (which raises both events) but cannot link
    // BrowserWindow.xaml.cs, so the mirrors keep the test compile
    // green (same reason as TwoFactorStalledEventArgs above).
    public sealed class TwoFactorNoAdvanceButtonEventArgs : EventArgs
    {
        public string Email { get; }
        public string Step { get; }
        public TwoFactorNoAdvanceButtonEventArgs(string email, string step) { Email = email; Step = step; }
    }

    public sealed class TwoFactorDiagEventArgs : EventArgs
    {
        public string Email { get; }
        public string Diag { get; }
        public TwoFactorDiagEventArgs(string email, string diag) { Email = email; Diag = diag; }
    }

    // v0.54 (Item 1): mirror of BrowserWindow.xaml.cs's
    // TwoFactorReauthEventArgs — CdpBrowserService.cs raises the
    // re-auth event, and this test project links that file without
    // BrowserWindow.xaml.cs.
    public sealed class TwoFactorReauthEventArgs : EventArgs
    {
        public string Email { get; }
        public string Action { get; }
        public TwoFactorReauthEventArgs(string email, string action) { Email = email; Action = action; }
    }
}

namespace OutlookAccountManager.Services
{
    public sealed class BrowserService
    {
        public record InstalledBrowser(string Name, string ExePath, string Kind);
        public List<InstalledBrowser> DetectInstalled() => new();

        // v0.38: mirror of the REAL BrowserService.IsAliasLaunchedBrowser —
        // DuckDuckGo is launched through a Store execution alias, so the
        // linked CdpBrowserService.cs treats its launcher exit as a
        // handoff, not a failure. Same value, same case-insensitivity.
        public static bool IsAliasLaunchedBrowser(string? browserKind) =>
            string.Equals(browserKind, "DuckDuckGo", StringComparison.OrdinalIgnoreCase);

        // v0.21 (Item 2): mirror of the REAL BrowserService members
        // the linked CdpBrowserService.cs uses — same flag spelling
        // and same three user.js prefs, so the test compiles the real
        // launch args. The prefs writer is the real code, copied:
        // pure file IO, no WPF.
        // v0.21 (Item 3): same mirror for the mobile-size flags —
        // the CDP launcher references BrowserService.*MobileSizeFlags.
        public const string ChromiumFirstRunFlags =
            " --no-first-run --no-default-browser-check --disable-default-browser-check";
        public const int MobileWindowWidth = 360;
        public const int MobileWindowHeight = 780;
        public const string ChromiumMobileSizeFlags = " --window-size=360,780";
        public const string FirefoxMobileSizeFlags = " -width 360 -height 780";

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

        // v0.25 (Item 12): mirror of the REAL BrowserService.
        // WriteFirefoxProxyPrefs — same replace semantics and same
        // user.js pref lines (type 1 + no_proxies_on, SOCKS5 branch
        // with socks_version 5 + remote DNS, HTTP branch with
        // http/ssl host+port, type 0 when no proxy). Simplified only
        // in the parse: the real method normalizes through
        // ProxyService.NormalizeProxyArg (the whole 540-line proxy
        // service, too heavy to link here); this mirror parses a
        // well-formed arg inline (socks5:// or http:// or bare
        // host:port). The test never exercises proxy prefs — the
        // mirror exists so the linked service compiles.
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
                    var arg = proxyArg.Trim();
                    var schemeEnd = arg.IndexOf("://", StringComparison.Ordinal);
                    if (schemeEnd >= 0)
                    {
                        socks = arg[..schemeEnd].Equals("socks5", StringComparison.OrdinalIgnoreCase);
                        arg = arg[(schemeEnd + 3)..];
                    }
                    var colon = arg.LastIndexOf(':');
                    host = (colon > 0 ? arg[..colon] : arg).Trim('[', ']');
                    _ = colon > 0 && int.TryParse(arg[(colon + 1)..], out port);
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
                    lines.Add("user_pref(\"network.proxy.type\", 0);");
                }
                File.WriteAllLines(path, lines);
            }
            catch { }
        }
    }
}
