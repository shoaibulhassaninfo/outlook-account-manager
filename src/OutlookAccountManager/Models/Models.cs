using System;

namespace OutlookAccountManager.Models;

public enum LoginStatus { Active, LoginRequired, PendingVerification, Failed }
public enum VerificationState
{
    None, WaitingCaptcha, WaitingPhone, WaitingOtp,
    WaitingRecoveryEmail, WaitingSecurityConfirmation,
    Completed, LoginSuccessful, LoginFailed
}

public sealed class Account
{
    public int Id { get; set; }
    public string ClientName { get; set; } = "";
    public string AccountName { get; set; } = "";
    public string Email { get; set; } = "";
    public string BrowserProfile { get; set; } = "Default";
    public string Browser { get; set; } = "BuiltIn";
    public string Notes { get; set; } = "";
    public string RecoveryEmail { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? LastAccessed { get; set; }
    public LoginStatus Status { get; set; } = LoginStatus.LoginRequired;
    public string? AssignedEmulator { get; set; }
    public bool HasStoredPassword { get; set; }
}

public sealed class LogEntry
{
    public int Id { get; set; }
    public DateTime Time { get; set; } = DateTime.Now;
    public string Category { get; set; } = "";
    public string Message { get; set; } = "";
    public string Display => $"{Time:yyyy-MM-dd HH:mm:ss} [{Category}] {Message}";
}

public sealed class BrowserWindowInfo
{
    public int Id { get; set; }
    public string AccountEmail { get; set; } = "";
    public string Browser { get; set; } = "";
    public int ProcessId { get; set; }
    public string Status { get; set; } = "Running";
    public DateTime StartedAt { get; set; } = DateTime.Now;
}

// Data the built-in browser (WebView2) may auto-fill on Microsoft
// login/signup pages. Passed to BrowserWindow only — never written to
// the database or logs. Passwords come from the form / Credential
// Manager, never from a stored plain-text field.
public sealed class BrowserFillData
{
    public string? Email { get; set; }
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public DateTime? Dob { get; set; }
    public string? RecoveryEmail { get; set; }
}

public sealed class EmulatorInstance
{
    public string Id { get; set; } = "";
    public string Emulator { get; set; } = "";
    public string? AssignedAccountEmail { get; set; }
    public string Status { get; set; } = "Stopped";
    public string Cpu { get; set; } = "-";
    public string Ram { get; set; } = "-";
}

public sealed class AppSettings
{
    public string DefaultBrowser { get; set; } = "BuiltIn";
    public string DefaultBrowserMode { get; set; } = "Multi";
    public string DefaultEmulator { get; set; } = "LDPlayer";
    public string ExportFolder { get; set; } = "";
    public int DefaultBrowserWindowCount { get; set; } = 2;
    public int DefaultEmulatorCount { get; set; } = 1;
    public string DefaultLayout { get; set; } = "Auto";
    public bool LowResourceMode { get; set; } = true;
    public int AutomationTimeoutSeconds { get; set; } = 60;
    public bool SecureCredentialStorage { get; set; } = true;
    public int LogRetentionDays { get; set; } = 30;
    public string Theme { get; set; } = "Outlook Automation (Light)";
    public bool StartWithWindows { get; set; } = false;
    public int LayoutRows { get; set; } = 2;
    public int LayoutColumns { get; set; } = 2;
    public int HorizontalSpacing { get; set; } = 8;
    public int VerticalSpacing { get; set; } = 8;
    public int WindowMargin { get; set; } = 8;
    public int ScreenIndex { get; set; } = 0;
    public bool CheckForUpdatesOnStartup { get; set; } = true;
    public int UpdateCheckIntervalHours { get; set; } = 6;
    public DateTime LastUpdateCheckUtc { get; set; } = DateTime.MinValue;
    public DateTime LastUpdateReminderUtc { get; set; } = DateTime.MinValue;
}
