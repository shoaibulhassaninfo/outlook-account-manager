using System;

namespace OutlookAccountManager.Models;

public enum LoginStatus { Active, LoginRequired, PendingVerification, Failed }
public enum VerificationState
{
    None, WaitingCaptcha, WaitingPhone, WaitingOtp,
    WaitingRecoveryEmail, WaitingSecurityConfirmation,
    // v0.16 (Task 3, F3): press-and-hold and username-taken pauses are
    // their own states now — the old mapping called both "CAPTCHA" and
    // told the user to do the wrong thing.
    WaitingPressHold, WaitingUsernameTaken,
    // v0.43 (Item 10): the DOB Next was clicked 3 times without the
    // page advancing — the user checks the DOB + country on the page.
    // Own state so the pill/banner guide him to it instead of
    // calling it "CAPTCHA".
    WaitingDobNext,
    // v0.50 (Item 9): the "A quick note" notice is showing but its OK
    // button could not be found — the user clicks OK himself. Own
    // state so the pill/banner guide him to it instead of calling it
    // "CAPTCHA". Mirrors WaitingDobNext: NOT in IsPaused (the driver
    // resumes by itself when the notice leaves).
    WaitingNotice,
    // v0.16 (Task 5): the two-step-verification wizard asked Microsoft
    // to prove the user's identity first (code to the recovery email /
    // phone) — that step is THE USER'S, never the app's. Own state so
    // the pill/banner guide him to it instead of calling it "CAPTCHA".
    WaitingTwoFactorIdentity,
    // v0.16 (Task 5): the wizard needs the user for something else —
    // sign in first, or it offers no "Other" / different-authenticator
    // option, so the app stops instead of guessing the Authenticator
    // path. Same "user's step, never automated" rule, own state so
    // the guidance names the wizard, not a CAPTCHA.
    WaitingTwoFactorHelp,
    Completed, LoginSuccessful, LoginFailed
}

// Stored log level (v0.16 Task 2): the level is decided ONCE, at write
// time, from the exact category — never derived from the category text
// by substring matching (that made "Started" a green Success).
public enum LogLevel { Info, Success, Warning, Error }

// v0.25 (Item 11): what a creation browser ended as — shared by
// both drivers (BrowserWindow.Outcome / CdpBrowserService.Outcome)
// and MainWindow.OnBulkWindowClosed, so a closed window is judged
// by what it DID, not by the fact that it closed. Kinds:
//   Unknown — no creation evidence at all (closed mid-signup)
//   Created — the account was created (fill reached the mailbox /
//     the post-creation notice, passkey or stay-signed-in step)
//   TwoFactorDone — creation + the 2FA wizard finished
//   Failed — Microsoft blocked it (Reason carries the page error)
// Reason is the human-readable why for Failed/Unknown; "" otherwise.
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

public sealed class Account
{
    public int Id { get; set; }
    public string ClientName { get; set; } = "";
    public string AccountName { get; set; } = "";
    public string Email { get; set; } = "";
    public string BrowserProfile { get; set; } = "Default";
    // v0.41 (Item G): the profile dir the account's sign-in ACTUALLY
    // lives in (a fresh-retry dir or a suffixed session dir, not the
    // default per-account dir). Empty = the default dir. Dashboard
    // reopen uses this dir, so the login persists. NEVER the user's
    // profile NAME (BrowserProfile) — that stays theirs.
    public string EffectiveProfileDir { get; set; } = "";
    public string Browser { get; set; } = "BuiltIn";
    public string Notes { get; set; } = "";
    public string RecoveryEmail { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? LastAccessed { get; set; }
    public LoginStatus Status { get; set; } = LoginStatus.LoginRequired;
    public string? AssignedEmulator { get; set; }
    public bool HasStoredPassword { get; set; }
    // v0.16 (Task 5): two-step verification is ON for this account
    // (the wizard finished). FLAG ONLY — the TOTP secret key and the
    // recovery code live in Windows Credential Manager, never here
    // and never in the database (see CredentialService).
    public bool HasTwoFactor { get; set; }
    // Manager grid mark — "2FA" when two-step is on, "—" otherwise.
    public string TwoFactorDisplay => HasTwoFactor ? "2FA" : "—";
    // Per-account IP mode override (0.04): "" = use the global IP Mode setting;
    // "System" / "Custom" / "Free" override it for this account's browser opens.
    public string IpMode { get; set; } = "";
    // UI-only selection (Account Manager checkbox column). NOT stored in
    // the database — DatabaseService reads/writes explicit columns only.
    public bool IsSelected { get; set; }
    // UI display strings for the Account Manager table (approved HTML design).
    public string BrowserDisplay => (Browser switch
    {
        "BuiltIn" => "Built-in", "Edge" => "Edge", "Chrome" => "Chrome", "Firefox" => "Firefox", _ => Browser
    }) + " • " + BrowserProfile;
    public string EmulatorDisplay => string.IsNullOrEmpty(AssignedEmulator) ? "—" : AssignedEmulator;
}

// One row of the Export page "Recent Exports" list.
public sealed class RecentExportRow
{
    public string Icon { get; set; } = "";
    public string Name { get; set; } = "";
    public string Hint { get; set; } = "";
    public string FullPath { get; set; } = "";
}

// One row of the Browser Options "Detected Browsers" list.
public sealed class BrowserRow
{
    public string Icon { get; set; } = "";
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string Status { get; set; } = "Installed";
    public bool AlwaysReady { get; set; }
    // v0.42: real official brand logo. Logo is the loaded ImageSource
    // (null when the kind has no logo asset — the template falls back
    // to the globe Path); IsDetected drives the faded not-detected
    // look; HasLogo is the template switch.
    // Typed object? (NOT ImageSource?) on purpose: Models.cs is shared
    // source, compiled into tests/LicenseTest on plain net8.0 Linux
    // (no WPF) — System.Windows.Media does not exist there. The
    // runtime value is always an ImageSource (or null); the XAML
    // binding casts it onto Image.Source.
    public object? Logo { get; set; }
    public string LogoPath { get; set; } = "";
    public bool IsDetected { get; set; } = true;
    public bool HasLogo => Logo != null;
}

public sealed class LogEntry
{
    public int Id { get; set; }
    public DateTime Time { get; set; } = DateTime.Now;
    public string Category { get; set; } = "";
    public string Message { get; set; } = "";
    public string Display => $"{Time:yyyy-MM-dd HH:mm:ss} [{Category}] {Message}";
    // Stored level (v0.16 Task 2): set by LogService.Log from the exact
    // category and persisted in the Logs.Level column. Rows written
    // before the column existed read back as Info (the column default).
    public LogLevel LevelValue { get; set; } = LogLevel.Info;
    // XAML triggers bind to this string ("Info"/"Success"/"Warning"/"Error").
    public string Level => LevelValue.ToString();
    // v0.16 Task 1 — icon KEY, not an emoji: the list template turns
    // it into a drawn Path via IconBrushConverter (geometry + colour).
    public string Icon => Level switch { "Success" => "Success", "Warning" => "Warning", "Error" => "Error", _ => "Info" };
}

// One row of the Multi-Window queue list (v0.16 Task 2): email +
// status pill (Running / Queued / Waiting) instead of a plain string —
// the old list was "email - queued" text with no pill at all, so a
// running window and a waiting one looked identical.
public sealed class MultiQueueRow
{
    public string Email { get; set; } = "";
    public string Status { get; set; } = "Queued"; // "Running" | "Queued" | "Waiting"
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
    // Country/region for the Microsoft signup step (e.g. "United States",
    // "United Kingdom"). It must already be the page's FULL display name —
    // the engine does NOT map abbreviations ("UK" is not "United Kingdom").
    // Empty => the engine defaults to "United States".
    public string? Country { get; set; }
    public string? RecoveryEmail { get; set; }
    // Recovery-email step skip (0.14, Task 4): true = on the Microsoft
    // "Help protect your account" step, try the page's Skip / "I'll do
    // this later" control instead of filling a recovery address. When
    // Microsoft offers no skip control the flow pauses for the user.
    // Default true (same as AppSettings.SkipRecoveryEmail); every signup
    // call site sets this explicitly from its form checkbox.
    public bool SkipRecoveryEmail { get; set; } = true;
    // v0.16 (Task 5): after this signup finishes, open the two-step-
    // verification setup in the built-in browser (account.microsoft.com
    // /security). Default true (same as
    // AppSettings.SetupTwoFactorAfterCreation); every signup call site
    // sets this explicitly from its form checkbox. The wizard's
    // identity-verify step pauses for the user; only the authenticator
    // code itself is auto-entered (from the saved key).
    public bool SetupTwoFactor { get; set; } = true;
    // v0.37 (Item 2): how many taken-username retries the PREVIOUS
    // attempt of this signup already used (> 0 = the username is
    // known-taken). A retried session starts in retry mode with a
    // fresh BARE variant instead of the taken username FULL again.
    public int TakenAttempts { get; set; }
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
    public string Theme { get; set; } = "Amber";
    // v0.18 (Item 8): Appearance — font family + base size. Theme is a
    // key ("LightBlue"/"Dark"/"Green"/"Amber"); old installs saved the
    // display name "Outlook Automation (Light)" (see NormalizeKey).
    public string FontFamily { get; set; } = "Nunito";
    public string FontSize { get; set; } = "Normal";
    public bool StartWithWindows { get; set; } = false;
    public int LayoutRows { get; set; } = 2;
    public int LayoutColumns { get; set; } = 2;
    public int HorizontalSpacing { get; set; } = 8;
    public int VerticalSpacing { get; set; } = 8;
    public int WindowMargin { get; set; } = 8;
    public int ScreenIndex { get; set; } = 0;
    public bool CheckForUpdatesOnStartup { get; set; } = true;
    // v0.29 (Item 9): RESTORED — Item 2 had retired this setting
    // (fixed 1h timer, interval box removed), but Shoaib's 0.28
    // screenshot proves the field belongs on the About tab, so it
    // is back and drives the timer again: default 1h, user can set
    // 1-24h. The startup check stays unconditional and the 1h
    // throttle window stays (AutoUpdateCheckIntervalHours) — the
    // setting only governs the background timer cadence.
    public int UpdateCheckIntervalHours { get; set; } = 1;
    // v0.13 (Task 6): LastUpdateCheckUtc is stamped ONLY when a check
    // finds NO update (genuinely up-to-date) — it is the "already
    // checked" throttle, and it must never silence a pending update.
    // LastUpdateReminderUtc records the last "Baad Mein" / X dismiss
    // (audit trail only) — a dismiss NEVER throttles a re-prompt.
    public DateTime LastUpdateCheckUtc { get; set; } = DateTime.MinValue;
    public DateTime LastUpdateReminderUtc { get; set; } = DateTime.MinValue;
    // v0.27 (Item 5): the LOCAL date the VPN tip last showed
    // (DateTime.Today at show time). The tip shows at most once a
    // day: activation shows it once and stamps today; a later launch
    // the same day sees the stamp and stays quiet; tomorrow it shows
    // again. MinValue = never shown (first launch shows it).
    public DateTime LastVpnTipShownDate { get; set; } = DateTime.MinValue;
    // Settings-page fields from the approved HTML design (0.04).
    public string Language { get; set; } = "English";
    public string StartupBehaviour { get; set; } = "Dashboard se khule";
    public bool MinimizeToTray { get; set; } = true;
    public int MaxConcurrentSessions { get; set; } = 4;
    public string DefaultExportFormat { get; set; } = "Excel (.xlsx)";
    public bool AutoExportAfterCreation { get; set; } = true;
    // Recovery-email step skip (0.14, Task 4): default ON. Signup tries
    // Microsoft's Skip / "I'll do this later" control on the recovery
    // step instead of filling an address; the user adds the recovery
    // email later in Account Manager. Old settings.json files without
    // this key deserialize to the property-initializer default (true) —
    // SettingsService uses the parameterless constructor, so the
    // default survives an upgrade.
    public bool SkipRecoveryEmail { get; set; } = true;
    // Default recovery email (0.19, Item 3 — Shoaib: baar-baar recovery
    // mail dalni parti hai). ONE setting, two views: the Settings >
    // General field AND the Create-form boxes (single + bulk +
    // Dashboard quick-create) pre-fill from it. Empty by default —
    // NO address is ever invented (old settings.json files without
    // this key deserialize to "" — same pattern as SkipRecoveryEmail).
    // A per-account override stays possible: editing a Create box
    // only affects that signup. First-time capture: when no default
    // is saved yet, the first address typed on a Create form (or the
    // Settings field) becomes the default immediately — after that,
    // Create-form edits are overrides only. The engine still tries
    // Skip first when SkipRecoveryEmail is ON (unchanged); the saved
    // address is used when skip is OFF or the page offers no skip.
    public string DefaultRecoveryEmail { get; set; } = "";
    // v0.16 (Task 5): "Set up 2FA after creation" — default ON. After
    // a signup finishes, the two-step-verification setup opens in the
    // built-in browser. Create form + Settings share this one setting
    // (same mirror pattern as SkipRecoveryEmail); old settings.json
    // files without this key deserialize to the default (true).
    public bool SetupTwoFactorAfterCreation { get; set; } = true;
    // v0.55 (Item 1 — Shoaib, 2026-12-15): 2FA MODE. "Auto" (default)
    // = the wizard runs by itself after creation, exactly as before.
    // "Manual" = the wizard NEVER auto-runs after creation (single +
    // bulk parity); the account still saves and becomes Active, the
    // 2FA badge stays off, and the Logs say plainly that he completes
    // 2FA himself in the browser. The explicit "Set up 2FA" button
    // (Accounts page) always works in both modes — Manual only stops
    // the AUTOMATIC run. Old settings.json files without this key
    // deserialize to "Auto" (the initializer default).
    public string TwoFactorMode { get; set; } = "Auto";
    // v0.55 (Item 1, one-time pop-up): after the update, the FIRST
    // launch shows a one-time pop-up about the new 2FA mode setting
    // (Auto ya Manual?) with a button into Settings and a "Baad mein"
    // dismiss. This flag persists in settings.json the moment it has
    // been shown (either button) — it never shows again. Old files
    // without the key deserialize to false, so every existing user
    // sees it exactly once after updating.
    public bool TwoFactorModePopupShown { get; set; } = false;
    // Browser Options page fields (0.04).
    public bool BrowserSeparateProfile { get; set; } = true;
    public bool BrowserAutoFill { get; set; } = true;
    public bool BrowserClearCookiesOnClose { get; set; } = false;
    // External browser fill method (v0.14, Task 2): "Extension"
    // (default — the installed extension fills the page) or "CDP"
    // (the app drives the browser directly over its debugging port,
    // no extension needed). The built-in browser ignores this setting.
    public string ExternalFillMethod { get; set; } = "Extension";
    // IP Mode (0.04): "System" (default, no proxy), "Custom" (own proxy),
    // "Free" (public free proxy list, tested before use). The custom proxy
    // PASSWORD is never stored here — it lives in Windows Credential Manager.
    public string IpMode { get; set; } = "System";
    public string ProxyHost { get; set; } = "";
    public int ProxyPort { get; set; } = 0;
    public string ProxyCountry { get; set; } = "Random";
    // v0.43 (Item 15): IP-country auto-detect — the account's country
    // comes from the IP the signup runs on (default ON). OFF means
    // the manual country combo, as before. Old settings.json files
    // without this key deserialize to true (the initializer default).
    public bool AutoDetectCountry { get; set; } = true;
    public string ProxyUsername { get; set; } = "";
    // Proxy TYPE (v0.25, Item 12): "Http" (default — every old
    // settings file) or "Socks5". The app assumed HTTP everywhere
    // before this; a SOCKS5 proxy could never be used.
    public string ProxyType { get; set; } = "Http";
    // v0.27 (Item 3a): seconds to wait between bulk batches (and
    // between a single-create retry and the previous attempt) — a
    // slower cadence lowers the block rate on Chrome. Default 30.
    // After a Microsoft block the next batch waits twice as long.
    // Old settings.json files without this key deserialize to 30.
    public int CreationGapSeconds { get; set; } = 30;
    // Last working free proxy found via the Free IP panel ("host:port").
    public string LastFreeProxy { get; set; } = "";
    public string LastFreeProxyCountry { get; set; } = "";
    // Settings > Emulator tab fields (0.04).
    public bool EmulatorAutoTile { get; set; } = true;
    public bool EmulatorCloseWithTool { get; set; } = false;
    // Settings > Export & Security: always write the encrypted (.enc)
    // credentials file alongside an export (default off).
    public bool AlwaysEncryptedExport { get; set; } = false;
    // v0.20 (license system): install id for the Supabase heartbeat —
    // a random guid generated once per machine, never PII. The
    // heartbeat uses it to count installs + daily usage, keyed or not.
    public string InstallId { get; set; } = "";
    // StartupBehaviour "Last open tab se khule" support (0.04).
    public string LastOpenTab { get; set; } = "Dashboard";
}
