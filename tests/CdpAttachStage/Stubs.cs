// Minimal stubs for the types the REAL CdpBrowserService.cs needs —
// only what it touches (BrowserFillData's fill fields, the three
// fill event-arg types, BrowserService.DetectInstalled +
// InstalledBrowser, plus the v0.21 first-run members the launcher
// uses: ChromiumFirstRunFlags + WriteFirefoxFirstRunPrefs).
// Everything else in the service under test is the shipped code,
// linked from src/ (see the csproj).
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
    public sealed class FillDobFailedEventArgs : EventArgs
    {
        public string Email { get; }
        public string Reason { get; }
        public FillDobFailedEventArgs(string email, string reason) { Email = email; Reason = reason; }
    }
}

namespace OutlookAccountManager.Services
{
    public sealed class BrowserService
    {
        public record InstalledBrowser(string Name, string ExePath, string Kind);
        public List<InstalledBrowser> DetectInstalled() => new();

        // v0.21 (Item 2): mirror of the REAL BrowserService members
        // the linked CdpBrowserService.cs uses — same flag spelling
        // and same three user.js prefs, so the test compiles the real
        // launch args. The prefs writer is the real code, copied:
        // pure file IO, no WPF.
        // v0.21 (Item 3): same mirror for the mobile-size flags —
        // the CDP launcher references BrowserService.*MobileSizeFlags.
        public const string ChromiumFirstRunFlags =
            " --no-first-run --no-default-browser-check --disable-default-browser-check";
        public const int MobileWindowWidth = 390;
        public const int MobileWindowHeight = 844;
        public const string ChromiumMobileSizeFlags = " --window-size=390,844";
        public const string FirefoxMobileSizeFlags = " -width 390 -height 844";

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
    }
}
