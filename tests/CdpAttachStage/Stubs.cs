// Minimal stubs for the types the REAL CdpBrowserService.cs needs —
// only what it touches (BrowserFillData's fill fields, the three
// fill event-arg types, BrowserService.DetectInstalled +
// InstalledBrowser). Everything else in the service under test is
// the shipped code, linked from src/ (see the csproj).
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
    }
}
