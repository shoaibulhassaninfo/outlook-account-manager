using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Wpf;
using OutlookAccountManager.Models;
using OutlookAccountManager.Services;

namespace OutlookAccountManager.Views;

/// <summary>Fill flow paused at a challenge (CAPTCHA / phone / OTP).</summary>
public sealed class FillChallengeEventArgs : EventArgs
{
    public string Kind { get; }
    public string Email { get; }
    public FillChallengeEventArgs(string kind, string email) { Kind = kind; Email = email; }
}

/// <summary>A taken username was retried and a free variant was accepted.</summary>
public sealed class UsernameAcceptedEventArgs : EventArgs
{
    public string OriginalEmail { get; }
    public string Username { get; }
    public UsernameAcceptedEventArgs(string originalEmail, string username)
    { OriginalEmail = originalEmail; Username = username; }
}

/// <summary>Microsoft refused this signup outright (v0.08) — reported,
/// never bypassed. Text is the page's own error wording.</summary>
public sealed class FillBlockedEventArgs : EventArgs
{
    public string Email { get; }
    public string Text { get; }
    public FillBlockedEventArgs(string email, string text) { Email = email; Text = text; }
}

/// <summary>v0.18 (Item 2): the DOB would not fill — the engine's
/// dobFailure reason (field + why). Same shape as FillBlockedEventArgs;
/// the main window logs it (banner + Logs) like the extension's
/// dobFailed marker. NOT terminal: the user types the DOB on the page
/// and the flow resumes by itself.</summary>
public sealed class FillDobFailedEventArgs : EventArgs
{
    public string Email { get; }
    public string Reason { get; }
    // v0.36: the DOB step's plain-language trail (month/day/year
    // picked, verify, re-drive) — the main window logs it with the
    // failure so the Logs show where the step stopped.
    public string DobLog { get; }
    public FillDobFailedEventArgs(string email, string reason, string dobLog = "") { Email = email; Reason = reason; DobLog = dobLog; }
}

/// <summary>v0.50 (Item 10 — MANUAL DOB): the user typed the DOB on
/// the page (the engine never fills it). Dob is "yyyy-MM-dd"; the
/// main window sets the account record to it, so the record matches
/// the page, never a silent random DOB.</summary>
public sealed class FillDobTypedEventArgs : EventArgs
{
    public string Email { get; }
    public string Dob { get; }
    public FillDobTypedEventArgs(string email, string dob) { Email = email; Dob = dob; }
}

/// <summary>v0.50 (Item 9): the "A quick note about your Microsoft
/// account" notice is showing but its OK button could not be found.
/// Diag is what the engine saw (headings + buttons) — the main window
/// logs it (loud) so the next live report names the exact page shape.</summary>
public sealed class NoticeNoButtonEventArgs : EventArgs
{
    public string Email { get; }
    public string Diag { get; }
    public NoticeNoButtonEventArgs(string email, string diag) { Email = email; Diag = diag; }
}

/// <summary>v0.51 (Item 1): the notice / passkey / stay-signed-in
/// step was seen and its button clicked by the engine. Step names
/// which one ('notice', 'passkey', 'staysignedin') — the main window
/// logs it, so a working notice click is visible in the Logs at last
/// (v0.50 live: the click was silent, so nobody could tell whether
/// the driver had even seen the notice).</summary>
public sealed class NoticeClickedEventArgs : EventArgs
{
    public string Email { get; }
    public string Step { get; }
    // v0.53 (Item 3): the page's actual words (capture) with the
    // click — "" for the fill loop's notice (no capture there).
    public string Diag { get; }
    public NoticeClickedEventArgs(string email, string step, string diag = "") { Email = email; Step = step; Diag = diag; }
}

/// <summary>v0.51 (Item 3): the driver is still paused on the same
/// challenge kind after 90 s — waiting, not stuck. Kind is the pause
/// kind ('otp', 'dobnext', ...), Step the current page step. Fired at
/// most once per 90 s per pause; the main window logs the reminder so
/// a minutes-long silent wait is visible.</summary>
public sealed class FillStillWaitingEventArgs : EventArgs
{
    public string Email { get; }
    public string Kind { get; }
    public string Step { get; }
    public FillStillWaitingEventArgs(string email, string kind, string step) { Email = email; Kind = kind; Step = step; }
}

/// <summary>v0.51 (Item 2): a TOTP code was put into the wizard's
/// code box. Ok=true means the put succeeded, Ok=false that the code
/// input could not be filled; Attempt is the attempt number (max 2).
/// Fired per attempt; the main window logs the outcome, so a silent
/// code-put failure is visible (v0.50 live: the key was saved but no
/// code was ever generated/put, with no log at all).</summary>
public sealed class TwoFactorCodePutEventArgs : EventArgs
{
    public string Email { get; }
    public bool Ok { get; }
    public int Attempt { get; }
    public TwoFactorCodePutEventArgs(string email, bool ok, int attempt) { Email = email; Ok = ok; Attempt = attempt; }
}

/// <summary>v0.51 (Item 2): the 2FA wizard sat on an 'unknown' page
/// with progress already seen but no completion for 90 s. Url is the
/// page it is stuck on. Fired once per stall; the main window logs it
/// loud (v0.50 live: 3+ min with nothing logged).</summary>
public sealed class TwoFactorStalledEventArgs : EventArgs
{
    public string Email { get; }
    public string Url { get; }
    public TwoFactorStalledEventArgs(string email, string url) { Email = email; Url = url; }
}

/// <summary>v0.52 (Item 3): the 2FA wizard's recovery / finishing page
/// shows but its Next/Finish button cannot be found. Step names the
/// page ('recovery' / 'finishing'). Fired once per episode; the main
/// window logs it loud (live 2026-12-03: code visible, Next unclicked,
/// no log at all).</summary>
public sealed class TwoFactorNoAdvanceButtonEventArgs : EventArgs
{
    public string Email { get; }
    public string Step { get; }
    public TwoFactorNoAdvanceButtonEventArgs(string email, string step) { Email = email; Step = step; }
}

/// <summary>v0.52 (Item 4): one-line diagnosis from a stuck 2FA tick —
/// step + URL + key reason + frame census. Fired once per distinct
/// diag; the main window logs it so the next live report names the
/// exact page instead of guessing.</summary>
public sealed class TwoFactorDiagEventArgs : EventArgs
{
    public string Email { get; }
    public string Diag { get; }
    public TwoFactorDiagEventArgs(string email, string diag) { Email = email; Diag = diag; }
}

/// <summary>v0.54 (Item 1): the 2FA wizard landed on Microsoft's
/// sign-in page (re-auth) and the driver signed back in with the
/// account's own password. Action is 'signedInEmail' (email filled,
/// Next clicked) or 'signedInPassword' (password filled, Sign in
/// clicked). The main window logs it — the sign-in is the account's
/// own valid credentials, never a bypass, and the password itself is
/// never in the event.</summary>
public sealed class TwoFactorReauthEventArgs : EventArgs
{
    public string Email { get; }
    public string Action { get; }
    public TwoFactorReauthEventArgs(string email, string action) { Email = email; Action = action; }
}

/// <summary>v0.50 (Item 11): the 2FA wizard's key page shows but the
/// secret key cannot be read. Diag names the reason (no key phrasing /
/// gate no match / no readable key) — the main window logs it (loud)
/// instead of stalling silently.</summary>
public sealed class TwoFactorKeyUnreadableEventArgs : EventArgs
{
    public string Diag { get; }
    public TwoFactorKeyUnreadableEventArgs(string diag) { Diag = diag; }
}

/// <summary>v0.43 (Item 10): Microsoft is showing its Loading
/// interstitial (black page, spinner, "Loading...") after the DOB
/// Next — the request is held on Microsoft's side. The drivers wait
/// patiently (no clicks, no reload); this event fires once per
/// loading episode so the main window logs the wait.</summary>
public sealed class FillLoadingEventArgs : EventArgs
{
    public string Email { get; }
    public FillLoadingEventArgs(string email) { Email = email; }
}

/// <summary>v0.29 (Item 7, auto-fill workflow): a main text field
/// (email, password, first/last name, recovery email) could not be
/// completed in 3 verify+retry attempts — the engine's writeFailure
/// reason. Same shape as FillDobFailedEventArgs; the main window
/// logs it (banner + Logs) like dobFailed. NOT terminal: the user
/// types the field on the page and the flow resumes by itself.
/// Passwords NEVER appear in Reason (writeFailureText withholds
/// them).</summary>
public sealed class FillWriteFailedEventArgs : EventArgs
{
    public string Email { get; }
    public string Reason { get; }
    public FillWriteFailedEventArgs(string email, string reason) { Email = email; Reason = reason; }
}

/// <summary>v0.18 (Item 7): the built-in browser's proxy failed at
/// runtime (first navigation + retry both failed) and the window
/// fell back to System IP. ProxyArg is the proxy that failed,
/// Reason is the WebView2 WebErrorStatus, Url is the page that
/// failed. The main window logs it — BrowserWindow has no logger
/// of its own, and the in-window label alone was transient (the
/// fill tick overwrote the status), so the fallback used to be
/// silent in the Logs.</summary>
public sealed class FillProxyFailedEventArgs : EventArgs
{
    public string Email { get; }
    public string ProxyArg { get; }
    public string Reason { get; }
    public string Url { get; }
    public FillProxyFailedEventArgs(string email, string proxyArg, string reason, string url) { Email = email; ProxyArg = proxyArg; Reason = reason; Url = url; }
}

/// <summary>v0.16 (Task 5): the 2FA wizard showed the manual TOTP
/// secret KEY. The key is the secret the codes are made from — it is
/// shown once only, so the main window saves it the moment it arrives.
/// The 6-digit code is never carried here (it expires in 30 s).</summary>
public sealed class TwoFactorKeyEventArgs : EventArgs
{
    public string Email { get; }
    public string Key { get; }
    public TwoFactorKeyEventArgs(string email, string key) { Email = email; Key = key; }
}

/// <summary>v0.16 (Task 5): two-step verification is ON. RecoveryCode
/// is the wizard's recovery code, or null when Microsoft showed none
/// (it is a DIFFERENT secret from the TOTP key — saved separately).</summary>
public sealed class TwoFactorCompletedEventArgs : EventArgs
{
    public string Email { get; }
    public string? RecoveryCode { get; }
    public TwoFactorCompletedEventArgs(string email, string? recoveryCode) { Email = email; RecoveryCode = recoveryCode; }
}

/// <summary>v0.25 (Item 10, Update 6 step 3): the wizard showed its
/// recovery code. Fired once per code (the code stays visible across
/// ticks); the main window saves it to Windows Credential Manager
/// immediately. NOT terminal — the wizard still has Next, Next, Finish
/// to go, and the tick keeps running until 'done'.</summary>
public sealed class TwoFactorRecoveryCodeEventArgs : EventArgs
{
    public string Email { get; }
    public string RecoveryCode { get; }
    public TwoFactorRecoveryCodeEventArgs(string email, string recoveryCode) { Email = email; RecoveryCode = recoveryCode; }
}

// Real built-in browser (WebView2). Each window gets its own user-data
// folder per account, so sessions stay isolated per account.
//
// ENGINE (v0.06, verified): WebView2 IS Microsoft Edge (Chromium) —
// the same Chromium engine Chrome uses. There is no separate "Chrome
// engine" to embed (Google ships no embeddable WebView; CEF would be a
// second, huge dependency for zero gain).
//
// USER-AGENT (v0.13, Task 4; v0.16 Task 8: DYNAMIC, no longer
// frozen): 0.13 pinned a frozen desktop Edge 158 UA — but a frozen UA
// + a newer runtime is itself a mismatch tell (the UA claims 158
// while the engine is newer). The UA is now built from the version
// actually running on this PC: the WebView2 runtime version first
// (GetAvailableBrowserVersionString — the Evergreen runtime tracks
// Edge stable, so this IS the installed Edge's version in practice),
// installed msedge.exe's file version second, frozen 158 only when
// neither can be read (Services/DesktopUserAgent.Resolve — pure,
// tested in tests/BuiltinBlockingTest). ONE source for all three init
// paths (ApplyDesktopUserAgent below) — standalone + Create mini
// windows share it, so both get the same UA. Engine unchanged (0.06
// decision). NOTE: setting UserAgent may clear the Sec-CH-UA-*
// client-hints headers (WebView2 docs) — accepted: the UA string is
// the signal sites check most. NO fingerprint spoofing, NO engine
// swap (WebView2 IS Edge Chromium — there is no other engine to swap
// to), NO block-rate promise.
//
// AUTO-FILL ENGINE (v0.04): Microsoft's signup is a multi-step SPA — the
// steps change by DOM swap, NOT navigation, so NavigationCompleted alone
// can never fill past the first step (that is why 0.03 stopped after the
// email). A ~2-second poll (jittered 1.7–2.6 s per tick, v0.13 Task 4 — a
// the CURRENT step's fields, verifies each value stuck (read-back), then
// auto-clicks that step's Next — email -> password -> first/last name ->
// date of birth -> done. It PAUSES only at CAPTCHA / phone / OTP (amber
// banner + Resume continues from the same step). A step advancing is
// NEVER a failure: page errors are shown as text only. A "username
// already taken" error triggers an automatic retry with a free variant
// (max 8 attempts: retries 1-3 plain, 4-8 dotted firstname.lastname), and the accepted variant is reported so the account
// record / queue entry is updated. Fill runs ONLY on Microsoft
// login/signup hosts, and NEVER throws: a failed fill just leaves the
// fields for the user to type. External browsers can never be filled
// (separate processes) — the extension covers Edge / Chrome.
public partial class BrowserWindow : Window
{
    private readonly Account _account;
    private readonly string _profileDir;
    private readonly BrowserFillData? _fill;
    // Proxy for this window (NOT readonly: the v0.09 auto-fallback clears
    // them when the proxy fails and the environment is recreated clean).
    private string? _proxyArg;
    // Proxy login for the browser's proxy-auth prompt (v0.09): credentials
    // are NEVER embedded in the --proxy-server flag (Chrome rejects the
    // whole proxy with ERR_NO_SUPPORTED_PROXIES); they are answered here
    // via BasicAuthenticationRequested, scoped to the proxy host only.
    private string? _proxyUser;
    private string? _proxyPass;
    private string? _proxyCountry;
    // Proxy auto-fallback (v0.09): once per window, and only before any
    // navigation has succeeded — if the window opened WITH a proxy and
    // the first page fails outright, the environment is recreated WITHOUT
    // the proxy and the page reloads, so the browser is never left broken.
    private bool _proxyFallbackDone;
    // Proxy retry-before-fallback (v0.13, Task 3): the v0.09 fallback
    // dropped the proxy on the FIRST failed navigation — ANY blip (a
    // slow proxy, N bulk windows hitting one proxy at the same instant,
    // the heavy signup page) turned the window into "System IP" for
    // good. The retry flag below gives the proxy ONE reload first.
    private bool _proxyRetryDone;
    // The proxy failed twice and the window fell back to System IP —
    // the proxy label shows this permanently (never a plain "System
    // IP" that hides why the proxy is gone).
    private bool _proxyFailed;
    private bool _anyNavSucceeded;
    // WebView2 env creation (Task 8): the last init failure reason, shown
    // instead of a crash when a WebView2 call finds nothing initialized.
    private string? _envError;
    private Task<bool>? _envCreateTask;

    private DispatcherTimer? _fillTimer;
    private bool _filling;
    private bool _fillDone;
    private bool _fillPaused;
    private bool _challengePaused;
    private bool _manualTakenPause;
    private bool _adoptManualUsername;
    // Watch mode (v0.09): _challengePaused no longer stops the timer.
    // The timer keeps ticking and RunFillTickAsync watches for the
    // challenge to disappear, then resumes by itself. _pausedKind is
    // the CURRENT pause kind (the banner always shows what is
    // happening NOW, never a stale CAPTCHA message); _waitingRecoveryEmail
    // means the pause is waiting for the user to type the recovery
    // email on the page.
    private string _pausedKind = "";
    private bool _waitingRecoveryEmail;
    // v0.14 (Task 4): paused because skip is ON but the page offers no
    // skip control (watch mode resumes when the step is left or the
    // field holds a value); _recoverySkippedReported fires the
    // FillRecoverySkipped event once per window.
    private bool _waitingRecoverySkip;
    private bool _recoverySkippedReported;

    // Username taken-retry state (checklist item 4).
    private string _baseUsername;
    private string _originalEmail; // v0.44 (Item 10): NOT readonly any more — a taken retry renames the account mid-session, and UpdateEmail (below) must be able to re-key it, or the 2FA key / recovery code are saved under the launch email while the account + export use the effective one (empty export columns).
    private string _currentUsername;
    private int _takenAttempts;
    private bool _takenReported;
    private bool _blockedReported;
    // v0.25 (Item 11): outcome signal — the last fill step the
    // engine reported + the block reason, so Outcome (below) can
    // say what this window DID when it closes.
    private string _lastFillStep = "";
    private string _blockedReason = "";
    // v0.18 (Item 2): DOB failure streak — mirror the extension
    // (content.js dobFailStreak): 3 straight failure ticks => report
    // once (banner + FillDobFailed event). _dobBannerShown tracks a
    // banner this streak raised, so it can be hidden when the DOB
    // fills or the step moves on.
    private int _dobFailStreak;
    private bool _dobFailedReported;
    private bool _dobBannerShown;
    // v0.50 (Item 10 — MANUAL DOB): the driver pauses once per
    // DOB episode (_dobNextStuckReported — name kept, now the
    // manual-DOB pause latch) with the "dobnext" kind, and
    // _waitingDobNext latches the pause until the page advances.
    // The old retry-cap trigger (dobNextStuck) is DELETED with the
    // auto-fill. _loadingReported fires the FillLoading event once
    // per Loading episode.
    private bool _waitingDobNext;
    private bool _dobNextStuckReported;
    // v0.50 (Item 10 — MANUAL DOB): the DOB the user typed on the
    // page, so the driver reports it once per DOB page (the record
    // matches the page); _noticeNoButtonReported fires the
    // NoticeNoButton event once per notice episode (item 9).
    private string _dobTypedReported = "";
    private bool _noticeNoButtonReported;
    // v0.51 (Item 1): notice-click reporting — once per notice
    // episode (reset when the step leaves notice/passkey/staysignedin).
    private bool _noticeClickedReported;
    // v0.51 (Item 1): done-confirmation — the first 'done' tick only
    // arms the finish; the loop finishes on the SECOND consecutive
    // 'done' tick, so a notice that renders a tick late is still seen.
    private int _doneConfirmTicks;
    // v0.51 (Item 3): still-waiting reminder — the clock for the 90 s
    // reminder while paused on one challenge kind (set in
    // PauseForChallenge, refreshed on each reminder).
    private DateTime _lastStillWaitingUtc = DateTime.MinValue;
    private bool _loadingReported;
    // v0.29 (Item 7): write-failure streak — mirror the dobFailure
    // one above (content.js writeFailStreak): 3 straight failure
    // ticks => report once (banner + FillWriteFailed event), then
    // keep ticking (watch mode resumes by itself when the user
    // types the field).
    private int _writeFailStreak;
    private bool _writeFailedReported;
    private bool _writeBannerShown;
    // v0.21 (Item 2): browser startup-setup screen reporting — once
    // per window, like _recoverySkippedReported above.
    private bool _setupReported;
    private bool _setupStuckReported;
    private string? _forceEmail;
    private (DateTime At, string Value)? _pendingTakenCheck;

    // v0.16 (Task 5): two-step-verification setup mode. The window
    // opens account.microsoft.com/security and drives the wizard with
    // the engine's twoFactorStep() instead of the signup driver. The
    // manual secret KEY is kept here only until the wizard finishes
    // (the durable copy lives in Credential Manager, saved by the main
    // window the moment TwoFactorKeyFound fires); the 6-digit code is
    // generated fresh from it on every verify-code tick and never kept.
    // v0.25 (Item 10): _twoFactorMode is no longer readonly —
    // BeginTwoFactorSetup switches a CREATION window (same session,
    // same cookies) into 2FA mode after FillFinished, instead of
    // opening a new unsigned-in window. _twoFactorRecoveryReportedCode
    // remembers which recovery code was already reported, so a code
    // that stays visible across ticks is saved once, not every tick.
    private bool _twoFactorMode;
    private string? _twoFactorKey;
    private bool _twoFactorKeyReported;
    private bool _twoFactorRecoveryUnreadableLogged;
    // v0.50 (Item 11): fires the TwoFactorKeyUnreadable event once
    // per wizard (the key page shows but the key cannot be read).
    private bool _twoFactorKeyUnreadableLogged;
    private bool _twoFactorCompleted;
    private string? _twoFactorRecoveryReportedCode;
    private int _twoFactorCodeAttempts;
    private DateTime _twoFactorCodeAt = DateTime.MinValue;
    // v0.25 (Item 10, Update 2): EnableTfa fallback — the Additional
    // security page, tried once after 30 s with no wizard step.
    private string? _twoFactorFallbackUrl;
    private bool _twoFactorFallbackTried;
    private bool _twoFactorProgressSeen;
    private DateTime _twoFactorStartedAt = DateTime.MinValue;
    // v0.41 (Item H): post-Finish completion — the Finish click was
    // seen, and the page after it shows no wizard step at all.
    private bool _twoFactorFinishClicked;
    private int _twoFactorUnknownTicks;
    // v0.51 (Item 1): the 2FA driver already logged a notice click
    // for this episode (reset when a wizard step is seen again).
    private bool _twoFactorNoticeLogged;
    // v0.51 (Item 2): unknown-stall watchdog — the last tick on which
    // the wizard showed a real (non-'unknown') step; a stall is
    // logged once after 90 s of 'unknown' with progress seen.
    private DateTime _twoFactorLastProgressUtc = DateTime.MinValue;
    private bool _twoFactorStalledLogged;
    // v0.52 (Items 3-4): the recovery/finishing no-button episode and
    // the last stuck-tick diag reported (a new diag logs once).
    private bool _twoFactorNoAdvanceButtonLogged;
    private string _twoFactorLastDiag = "";
    // v0.53 (Item 2): the engine's 60 s settling clock was started
    // on the first 2FA tick (the engine is guaranteed injected then).
    private bool _twoFactorSessionStartNotified;
    // v0.54 (Item 1): 2FA re-auth — the wizard's entry URL (EnableTfa,
    // for the post-sign-in return), whether a re-auth sign-in click
    // happened, whether the return was tried, and how many sign-in
    // attempts failed (2 failures = pause, never loop on a wrong
    // password).
    private string? _twoFactorEntryUrl;
    private bool _twoFactorReauthDone;
    private bool _twoFactorReauthReturnTried;
    // v0.55 (Item 2): when the re-auth sign-in click happened — the
    // return-to-EnableTfa timer runs from HERE, not from wizard start.
    private DateTime _twoFactorReauthAt = DateTime.MinValue;
    private int _twoFactorSignInAttempts;

    private sealed class TabView
    {
        public WebView2 View = null!;
        public Border Chip = null!;
        public TextBlock TitleText = null!;
    }
    private readonly List<TabView> _tabs = new();
    private TabView? _selectedTab;
    // One WebView2 environment per window (v0.05): the proxy is fixed when
    // the environment is created, so a fresh environment per tab could
    // silently ignore the proxy for later tabs (WebView2 caches envs per
    // profile folder per process). Creating it once fixes that.
    private Microsoft.Web.WebView2.Core.CoreWebView2Environment? _sharedEnv;
    private WebView2? CurrentWebView => _selectedTab?.View;

    public event EventHandler<FillChallengeEventArgs>? FillChallenge;
    public event EventHandler? FillFinished;
    public event EventHandler<FillBlockedEventArgs>? FillBlocked;
    /// <summary>v0.18 (Item 2): the DOB would not fill (3 straight
    /// failure ticks) — the engine's dobFailure reason. Fired once per
    /// failure episode; the main window logs it like the extension's
    /// dobFailed marker. NOT terminal.</summary>
    public event EventHandler<FillDobFailedEventArgs>? FillDobFailed;
    /// <summary>v0.50 (Item 10 — MANUAL DOB): the user typed the DOB
    /// on the page. Fired once per DOB page; the main window sets the
    /// account record to the typed DOB.</summary>
    public event EventHandler<FillDobTypedEventArgs>? FillDobTyped;
    /// <summary>v0.50 (Item 9): the notice is showing but its OK
    /// button could not be found. Fired once per notice episode; the
    /// main window logs what the engine saw (loud).</summary>
    public event EventHandler<NoticeNoButtonEventArgs>? NoticeNoButton;
    /// <summary>v0.51 (Item 1): the notice / passkey / stay-signed-in
    /// step was seen and its button clicked. Fired once per episode
    /// (creation driver AND 2FA driver); the main window logs it, so a
    /// working notice click is visible in the Logs at last.</summary>
    public event EventHandler<NoticeClickedEventArgs>? FillNoticeClicked;
    /// <summary>v0.51 (Item 3): still paused on the same challenge
    /// kind after 90 s — waiting, not stuck. Fired at most once per
    /// 90 s per pause; the main window logs the reminder.</summary>
    public event EventHandler<FillStillWaitingEventArgs>? FillStillWaiting;
    /// <summary>v0.51 (Item 2): a TOTP code was put into the wizard's
    /// code box (Ok) or the put failed (Ok=false). Fired per attempt;
    /// the main window logs the outcome, so a silent code-put failure
    /// is visible.</summary>
    public event EventHandler<TwoFactorCodePutEventArgs>? TwoFactorCodePut;
    /// <summary>v0.51 (Item 2): the 2FA wizard sat on an 'unknown'
    /// page with no progress for 90 s. Fired once per stall; the main
    /// window logs it loud with the URL.</summary>
    public event EventHandler<TwoFactorStalledEventArgs>? TwoFactorStalled;
    /// <summary>v0.52 (Item 3): the 2FA wizard's recovery / finishing
    /// page shows but its Next/Finish button cannot be found. Fired
    /// once per episode; the main window logs it loud.</summary>
    public event EventHandler<TwoFactorNoAdvanceButtonEventArgs>? TwoFactorNoAdvanceButton;
    /// <summary>v0.52 (Item 4): one-line diagnosis from a stuck 2FA
    /// tick (step + URL + key reason + frames). Fired once per
    /// distinct diag; the main window logs it.</summary>
    public event EventHandler<TwoFactorDiagEventArgs>? TwoFactorDiag;
    /// <summary>v0.54 (Item 1): the 2FA wizard hit Microsoft's
    /// sign-in page (re-auth) and the driver signed back in with the
    /// account's own password. Fired per sign-in click; the main
    /// window logs it.</summary>
    public event EventHandler<TwoFactorReauthEventArgs>? TwoFactorReauth;
    /// <summary>v0.43 (Item 10): Microsoft's Loading interstitial is
    /// showing — the drivers wait patiently. Fired once per loading
    /// episode; the main window logs the wait.</summary>
    public event EventHandler<FillLoadingEventArgs>? FillLoading;
    /// <summary>v0.29 (Item 7): a main text field would not fill in
    /// 3 verify+retry attempts — the engine's writeFailure reason.
    /// Fired once per failure episode; the main window logs it like
    /// the extension's writeFailed marker. NOT terminal.</summary>
    public event EventHandler<FillWriteFailedEventArgs>? FillWriteFailed;
    /// <summary>v0.18 (Item 7): the built-in browser's proxy failed
    /// at runtime and the window fell back to System IP. Fired once
    /// per window; the main window logs the proxy arg + the WebView2
    /// error status + the failed URL.</summary>
    public event EventHandler<FillProxyFailedEventArgs>? FillProxyFailed;
    /// <summary>v0.14 (Task 4): the recovery-email step was skipped via
    /// the page's own Skip control. The flow keeps going; FillFinished /
    /// auto-save still follow. Fired once per window.</summary>
    public event EventHandler? FillRecoverySkipped;
    /// <summary>v0.21 (Item 2): the browser's own startup-setup screen
    /// was handled by the engine — Handled = a Continue/Skip was
    /// clicked (once per window); Stuck = 3 clicks (or 3 button-less
    /// ticks) and the setup page is still there, so the user clicks
    /// by hand. Plain events like FillRecoverySkipped — no args.</summary>
    public event EventHandler? FillSetupHandled;
    public event EventHandler? FillSetupStuck;
    public event EventHandler<UsernameAcceptedEventArgs>? FillUsernameAccepted;
    /// <summary>v0.16 (Task 5): the 2FA wizard showed the manual secret
    /// KEY (once only — Microsoft never shows it again). Fired once per
    /// window, the moment the key is read; the main window saves it to
    /// Windows Credential Manager immediately, before the wizard can
    /// move on or fail.</summary>
    public event EventHandler<TwoFactorKeyEventArgs>? TwoFactorKeyFound;
    /// <summary>v0.16 (Task 5): two-step verification is ON (the wizard
    /// reached its done screen). Fired once per window; the main window
    /// marks the account 2FA-enabled. The recovery code arrives
    /// separately via TwoFactorRecoveryCodeFound (v0.25) — this event's
    /// RecoveryCode is always null from a BrowserWindow now (the
    /// parameter stays so existing subscribers keep compiling).
    /// FillFinished is NOT raised for a 2FA window — the account
    /// already exists, there is nothing to auto-save.</summary>
    public event EventHandler<TwoFactorCompletedEventArgs>? TwoFactorCompleted;
    // v0.41 (Item E): raised once when the wizard's recovery-code page
    // shows but the code cannot be read. MainWindow logs it (loud).
    public event EventHandler? TwoFactorRecoveryUnreadable;
    // v0.50 (Item 11): raised once when the wizard's key page shows
    // but the secret key cannot be read. MainWindow logs it (loud)
    // with the reason, instead of stalling silently.
    public event EventHandler<TwoFactorKeyUnreadableEventArgs>? TwoFactorKeyUnreadable;
    /// <summary>v0.25 (Item 10, Update 6 step 3): the wizard's recovery
    /// code, reported the moment it is readable (once per code). The
    /// main window saves it to Credential Manager immediately; the
    /// wizard continues to Next, Next, Finish — this event does NOT
    /// complete anything.</summary>
    public event EventHandler<TwoFactorRecoveryCodeEventArgs>? TwoFactorRecoveryCodeFound;
    public string AccountEmail => _account.Email;

    // v0.37 (Item 2): taken-username retries used by this session —
    // read by the bulk row on close so a row retry can seed the next
    // session in retry mode instead of FULL-filling a known-taken name.
    public int TakenAttempts => _takenAttempts;

    public BrowserWindow(Account account, string profileDir, string startUrl, BrowserFillData? fill = null, ResolvedProxy? proxy = null, bool twoFactorSetup = false)
    {
        InitializeComponent();
        _account = account; _profileDir = profileDir; _fill = fill;
        _twoFactorMode = twoFactorSetup;
        _proxyArg = proxy?.Arg; _proxyUser = proxy?.User; _proxyPass = proxy?.Pass; _proxyCountry = proxy?.Country;
        _currentUsername = fill?.Username ?? "";
        if (string.IsNullOrEmpty(_currentUsername) && !string.IsNullOrEmpty(fill?.Email))
            _currentUsername = fill.Email.Split('@')[0];
        _baseUsername = _currentUsername;
        // v0.37 (Item 2): a bulk row retried after taken-exhaustion
        // restarts in retry mode — a FRESH bare variant (attempt 1 of
        // a new budget), never the known-taken username FULL again.
        if ((fill?.TakenAttempts ?? 0) > 0)
        {
            _takenAttempts = 1;
            var seedVariant = MakeVariant(_baseUsername, 1, fill?.FirstName, fill?.LastName);
            _currentUsername = seedVariant;
            _forceEmail = seedVariant;
            if (fill != null) { fill.Username = seedVariant; fill.Email = seedVariant + "@outlook.com"; }
        }
        _originalEmail = fill?.Email ?? (_currentUsername + "@outlook.com");
        AccountLabel.Text = string.IsNullOrEmpty(_account.Email) ? L.T("Bw_Title") : _account.Email;
        Title = string.IsNullOrEmpty(_account.Email) ? L.T("Bw_Title") : "Outlook - " + _account.Email;
        SetFillState();
        UpdateProxyLabel();
        AddTab(startUrl);
        if (_fill != null)
        {
            // v0.13 (Task 4): the interval is re-jittered after every
            // tick (see RunFillTickAsync) — a fixed 2.0 s cadence is a
            // machine tell. Starts at 2 s; the first tick re-rolls it.
            _fillTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _fillTimer.Tick += async (_, _) => await RunFillTickAsync();
            _fillTimer.Start();
        }
        Closed += (_, _) => { try { _fillTimer?.Stop(); } catch { } };
        StateChanged += (_, _) => UpdateMaximizeGlyph();
    }

    // v0.25 (Item 10): switch THIS window — the creation window, same
    // profile, same signed-in cookies — into 2FA setup mode and
    // navigate it to the wizard's entry URL. The old design opened a
    // NEW unsigned-in window (StartTwoFactorSetupAsync built a temp
    // account), so an external/CDP creation's wizard waited on a
    // sign-in page forever. Precondition: this is a creation window
    // (_fill != null) — FinishFill already fired, so _fillDone is
    // reset and the fill timer restarted; RunFillTickAsync dispatches
    // to RunTwoFactorTickAsync while _twoFactorMode is on.
    // fallbackUrl: the Additional security manage page — navigated to
    // ONCE, after 30 s with no wizard step at all (EnableTfa
    // redirected elsewhere or never opened the setup). Sign-in is NOT
    // a fallback trigger — the user signs in and the wizard continues.
    // Null = no further fallback (the recovery-code fallback restart).
    // v0.44 (Item 10 — export 2FA Key / Recovery Code empty after a
    // taken retry): same re-key as CdpBrowserService.UpdateEmail —
    // _originalEmail is the launch email; a taken retry changes the
    // real account, so every event after the rename (2FA key /
    // recovery code / done) must carry the effective email, or the
    // secrets are saved under a Credential Manager target the export
    // never reads. Called from MainWindow on FillUsernameAccepted and
    // when the 2FA wizard is wired (target email authoritative).
    public void UpdateEmail(string email)
    {
        if (!string.IsNullOrWhiteSpace(email)) _originalEmail = email.Trim();
    }

    public void BeginTwoFactorSetup(string url, string? fallbackUrl = null)
    {
        _twoFactorMode = true;
        _twoFactorCompleted = false;
        _twoFactorKey = null;
        _twoFactorKeyReported = false;
        _twoFactorRecoveryUnreadableLogged = false;
        _twoFactorKeyUnreadableLogged = false;
        _twoFactorNoAdvanceButtonLogged = false;
        _twoFactorLastDiag = "";
        _twoFactorSessionStartNotified = false;
        _twoFactorEntryUrl = url;
        _twoFactorReauthDone = false;
        _twoFactorReauthReturnTried = false;
        _twoFactorReauthAt = DateTime.MinValue;
        _twoFactorSignInAttempts = 0;
        _twoFactorRecoveryReportedCode = null;
        _twoFactorCodeAttempts = 0;
        _twoFactorFallbackUrl = fallbackUrl;
        _twoFactorFallbackTried = false;
        _twoFactorProgressSeen = false;
        _twoFactorStartedAt = DateTime.UtcNow;
        _twoFactorFinishClicked = false;
        _twoFactorUnknownTicks = 0;
        _fillDone = false;
        if (_fillTimer == null && _fill != null)
        {
            _fillTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _fillTimer.Tick += async (_, _) => await RunFillTickAsync();
        }
        if (_challengePaused || _fillPaused) ResumeAutoFill();
        else _fillTimer?.Start();
        Navigate(url);
        try { Activate(); } catch { }
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            UpdateMaximizeGlyph();
        }
        else if (e.ButtonState == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch { }
        }
    }

    private void MinButton_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void MaxButton_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        UpdateMaximizeGlyph();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void UpdateMaximizeGlyph()
    {
        // v0.06: the Max button holds an explicit TextBlock glyph (see
        // v0.16 Task 1 — MaxButton content is a drawn Path (see
        // BrowserWindow.xaml); swap its geometry, never a font glyph.
        try
        {
            if (MaxButton.Content is not System.Windows.Shapes.Path path) return;
            path.Data = (System.Windows.Media.Geometry)FindResource(
                WindowState == WindowState.Maximized ? "GeoRestore" : "GeoMaximize");
        }
        catch { }
    }

    // First open must land fully on screen: on a short screen (e.g.
    // 1366x768) a fixed 360x780 window centered by the OS can start
    // with its title bar above the visible area. v0.21 (Item 3):
    // the built-in browser opens mobile portrait (360x780) by
    // default — same size as the external browsers get from the
    // launch flags. The user can still resize / maximise freely.
    private void BrowserWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var wa = SystemParameters.WorkArea;
        var w = Math.Min(360, wa.Width * 0.95);
        var h = Math.Min(780, wa.Height * 0.95);
        Width = Math.Min(Math.Max(MinWidth, w), wa.Width);
        Height = Math.Min(Math.Max(MinHeight, h), wa.Height);
        Left = wa.Left + Math.Max(0, (wa.Width - Width) / 2);
        Top = wa.Top + Math.Max(0, (wa.Height - Height) / 2);
    }

    // ---------- Tabs ----------
    private async void AddTab(string url)
    {
        var wv = new WebView2();
        // Tab chip per the design (.btab): 13px title, inactive #EDF3FC,
        // active white + semibold; close is the MDL2 close glyph.
        var tab = new TabView { View = wv, TitleText = new TextBlock { Text = "Outlook", FontSize = 13, VerticalAlignment = VerticalAlignment.Center } };
        // v0.16 Task 1 — tab close is a drawn Path (red, like the
        // HTML .btab .x hover colour), never an MDL2 glyph.
        var closeBtn = new Button
        {
            Content = new System.Windows.Shapes.Path
            {
                Data = (System.Windows.Media.Geometry)FindResource("GeoClose"),
                Fill = (System.Windows.Media.Brush)FindResource("RedBrush"),
                Width = 10, Height = 10, Stretch = System.Windows.Media.Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center
            },
            Padding = new Thickness(6, 0, 2, 0),
            Background = System.Windows.Media.Brushes.Transparent, BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center
        };
        closeBtn.Click += (_, _) => CloseTab(tab);
        var inner = new StackPanel { Orientation = Orientation.Horizontal };
        inner.Children.Add(tab.TitleText);
        inner.Children.Add(closeBtn);
        var chip = new Border
        {
            CornerRadius = new CornerRadius(9, 9, 0, 0), Padding = new Thickness(12, 0, 8, 0),
            Margin = new Thickness(0, 0, 6, 0), Height = 34,
            BorderThickness = new Thickness(1, 1, 1, 0),
            Child = inner
        };
        // v0.18 (Item 8): live theme brushes, not hardcoded literals —
        // the tab chips follow the theme like the XAML does. v0.25:
        // live resource REFERENCES, not one-time brush instances — a
        // direct assignment would keep the old theme's colours after
        // a theme change.
        chip.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        chip.SetResourceReference(Border.BackgroundProperty, "TabChipBrush");
        chip.MouseLeftButtonUp += (_, _) => SelectTab(tab);
        tab.Chip = chip;
        _tabs.Add(tab);
        // The + button is the last child of the tab strip: insert the chip
        // right before it, so + always sits after the last tab.
        TabStrip.Children.Insert(Math.Max(0, TabStrip.Children.Count - 1), chip);
        WebViewHost.Children.Add(wv);
        SelectTab(tab);
        // Shared environment (v0.05, hardened v0.09): created once per
        // window, so the proxy option is honoured for every tab, not just
        // the first. Each window still has its own profile folder. Init
        // failures are recorded in _envError (Task 8) instead of being
        // swallowed silently.
        await CreateSharedEnvAsync();
        if (_sharedEnv != null)
        {
            try { await wv.EnsureCoreWebView2Async(_sharedEnv); }
            catch (Exception ex) { _envError = ex.Message; }
        }
        ApplyDesktopUserAgent(wv);
        if (wv.CoreWebView2 == null)
        {
            if (!string.IsNullOrEmpty(_envError)) SetStatus(L.T("Bw_EnvFailedFmt", _envError));
            return;
        }
        AttachWebViewHandlers(tab, wv);
        try { wv.Source = new Uri(url); } catch { }
    }

    // WebView2 environment, created ONCE per window: the proxy is fixed
    // when the environment is created. The Task is shared so two
    // concurrent callers (a tab opening + a Refresh during init) never run
    // CreateAsync twice for the same folder — WebView2 rejects a second
    // creation while the folder is already initializing.
    private Task<bool> CreateSharedEnvAsync()
    {
        if (_sharedEnv != null) return Task.FromResult(true);
        _envCreateTask ??= CreateSharedEnvCoreAsync();
        return _envCreateTask;
    }

    // WebView2 environment folder (v0.10, Task 7): ONE user-data folder
    // cannot host two environments with DIFFERENT options in the same
    // process — CreateAsync fails with 0x8007139F ("The group or
    // resource is not in the correct state to perform the requested
    // operation") when a second env is created on a folder that already
    // runs with other options. That is exactly what happened on Shoaib's
    // PC: a window for the same account was already open with System IP
    // (or the v0.09 proxy auto-fallback recreated the env without the
    // proxy on the SAME folder), then a window with a custom proxy tried
    // the same folder with --proxy-server — "Browser could not start".
    // So the folder depends on the proxy config: System IP keeps the
    // plain profile folder (back-compat — existing cookies survive), a
    // proxy gets the folder suffixed with a short hash of the normalized
    // proxy arg (credentials are never in the arg, so the hash leaks
    // nothing). Same config => same folder (the shared env still
    // works); different config => different folder (no collision, ever).
    // v0.41 (Item G): the profile dir this window was launched with
    // (the BASE dir — EnvProfileDir() derives the actual WebView2
    // env dir from it + the proxy at window start, so the base is
    // what a reopen must pass in; recording the derived env dir
    // would double-suffix it on reopen and lose the sign-in).
    public string EffectiveProfileDir => _profileDir;

    private string EnvProfileDir()
    {
        if (string.IsNullOrWhiteSpace(_proxyArg)) return _profileDir;
        using var sha = System.Security.Cryptography.SHA256.Create();
        var bytes = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(_proxyArg.Trim()));
        var hex = Convert.ToHexString(bytes).ToLowerInvariant()[..12];
        return _profileDir + "-px" + hex;
    }

    private async Task<bool> CreateSharedEnvCoreAsync()
    {
        try
        {
            // System IP = EXPLICITLY no proxy. Passing null options (the
            // old code) does NOT mean "no proxy" — WebView2 then inherits
            // the PC's Windows proxy settings, and a stale/broken system
            // proxy fails every page with ERR_NO_SUPPORTED_PROXIES even
            // though the app itself configured no proxy at all (this is
            // what happened on Shoaib's PC: no proxy in the app, System
            // IP mode, error anyway). --no-proxy-server is not a proxy
            // setting; it is the explicit "no proxy" instruction.
            // A proxy value is already validated + normalized by the
            // resolver (never empty, never carrying credentials, only
            // http/https/socks4/socks5) — but a whitespace-only value is
            // still treated as no proxy here (defense in depth:
            // "--proxy-server= " with an empty value is itself an
            // ERR_NO_SUPPORTED_PROXIES cause).
            var args = string.IsNullOrWhiteSpace(_proxyArg)
                ? "--no-proxy-server"
                : "--proxy-server=" + _proxyArg;
            _sharedEnv = await Microsoft.Web.WebView2.Core.CoreWebView2Environment.CreateAsync(null, EnvProfileDir(),
                new Microsoft.Web.WebView2.Core.CoreWebView2EnvironmentOptions(args));
            _envError = null;
            return true;
        }
        catch (Exception ex)
        {
            // Init failure is recorded, never swallowed: the Task 8 guard
            // shows this reason instead of crashing.
            _envError = ex.Message;
            _sharedEnv = null;
            _envCreateTask = null; // a later retry may run again
            return false;
        }
    }

    // Standard desktop Edge UA (v0.13, Task 4; v0.16 Task 8: dynamic).
    // Resolved ONCE per process from the version actually on this PC
    // (runtime first, installed Edge second, frozen 158 last — see
    // Services/DesktopUserAgent). Cached: the runtime cannot change
    // under a running process, and every tab must send the SAME UA.
    private static string? _resolvedDesktopEdgeUserAgent;
    private static string _resolvedEdgeVersion = "";
    private static string _resolvedEdgeUaSource = "";

    // The Edge version the built-in browser claims (e.g. "140.0.3485.66",
    // or "158.0.0.0" when nothing could be read). The main window logs
    // it on open + on a block, so the user can see which UA was in
    // effect — never a guess.
    public static string EffectiveEdgeVersion
    {
        get
        {
            ResolveDesktopEdgeUserAgent();
            return _resolvedEdgeVersion + " (" + _resolvedEdgeUaSource + ")";
        }
    }

    private static string ResolveDesktopEdgeUserAgent()
    {
        if (_resolvedDesktopEdgeUserAgent != null) return _resolvedDesktopEdgeUserAgent;
        string? runtime = null, edge = null;
        try { runtime = Microsoft.Web.WebView2.Core.CoreWebView2Environment.GetAvailableBrowserVersionString(); } catch { }
        try
        {
            var installed = new BrowserService().DetectInstalled()
                .FirstOrDefault(b => b.Kind.Equals("Edge", StringComparison.OrdinalIgnoreCase));
            if (installed != null)
                edge = System.Diagnostics.FileVersionInfo.GetVersionInfo(installed.ExePath).FileVersion;
        }
        catch { }
        var (ua, version, source) = DesktopUserAgent.Resolve(runtime, edge);
        _resolvedDesktopEdgeUserAgent = ua;
        _resolvedEdgeVersion = version;
        _resolvedEdgeUaSource = source;
        return ua;
    }

    // Pins the desktop Edge UA on an initialized WebView2. No-op when
    // init failed (CoreWebView2 null) and never throws — a UA failure
    // must never break the window. Called after EVERY successful
    // EnsureCoreWebView2Async (new tab, proxy-fallback recreate, lazy
    // init), so standalone + Create mini windows all get it.
    private static void ApplyDesktopUserAgent(WebView2 wv)
    {
        try
        {
            if (wv.CoreWebView2 != null)
                wv.CoreWebView2.Settings.UserAgent = ResolveDesktopEdgeUserAgent();
        }
        catch { }
    }

    private void AttachWebViewHandlers(TabView tab, WebView2 wv)
    {
        wv.CoreWebView2.NavigationStarting += (_, _) =>
        {
            if (_selectedTab != tab) return;
            LoadingBar.Visibility = Visibility.Visible;
            StatusLabel.Text = L.T("Bw_StepWaiting");
        };
        wv.CoreWebView2.NavigationCompleted += async (_, e) =>
        {
            if (_selectedTab == tab)
            {
                LoadingBar.Visibility = Visibility.Collapsed;
                AddressBox.Text = wv.Source.ToString();
                tab.TitleText.Text = string.IsNullOrWhiteSpace(wv.CoreWebView2.DocumentTitle) ? "Outlook" : wv.CoreWebView2.DocumentTitle;
            }
            if (e.IsSuccess) { _anyNavSucceeded = true; }
            else if (!_anyNavSucceeded && !string.IsNullOrEmpty(_proxyArg)
                && e.WebErrorStatus != Microsoft.Web.WebView2.Core.CoreWebView2WebErrorStatus.OperationCanceled
                && !IsCertificateError(e.WebErrorStatus))
            {
                // Proxy first-navigation failure (v0.09 fallback, fixed
                // v0.13 Task 3): the OLD code dropped the proxy on the
                // FIRST failed navigation — any blip (a slow proxy, N
                // bulk windows hitting one proxy at the same instant,
                // the heavy signup page) turned the window into
                // "System IP" for good, and the fallback message was
                // transient (the fill tick overwrote the status), so the
                // user only ever saw "System IP". Now: RETRY ONCE with
                // the SAME proxy first (after a short pause, so a slow
                // proxy can answer); only if the retry ALSO fails is the
                // proxy dropped (recreate clean + reload), and the proxy
                // label then permanently shows the failed state instead
                // of a plain "System IP". Certificate errors and user
                // cancels are NOT proxy evidence, so they never trigger
                // this. (WebView2's error enum has no proxy-specific
                // member — CannotConnect/Timeout/etc. can all be the
                // proxy — so the retry, not an error classifier, is
                // what separates a transient blip from a dead proxy.)
                if (!_proxyRetryDone)
                {
                    _proxyRetryDone = true;
                    SetStatus(L.T("Bw_ProxyRetryMsg"));
                    try
                    {
                        await Task.Delay(1500);
                        // The window may have closed during the pause —
                        // never reload an uninitialized/disposed view
                        // (also satisfies the check-webview2 init guard).
                        if (wv.CoreWebView2 == null) return;
                        if (!_anyNavSucceeded && !_proxyFallbackDone) wv.Reload();
                    }
                    catch { }
                    return;
                }
                if (!_proxyFallbackDone)
                {
                    _proxyFallbackDone = true;
                    var failedUrl = wv.Source.ToString();
                    SetStatus(L.T("Bw_ProxyFallbackMsg"));
                    // v0.18 (Item 7): the fallback is no longer silent
                    // in the Logs — the main window logs the proxy arg
                    // + the WebView2 error status + the failed URL
                    // (the label alone was transient: the fill tick
                    // overwrote the status, so the user only ever saw
                    // "System IP" with no reason anywhere).
                    try { FillProxyFailed?.Invoke(this, new FillProxyFailedEventArgs(_originalEmail, _proxyArg ?? "", e.WebErrorStatus.ToString(), failedUrl)); } catch { }
                    await RecreateTabWithoutProxyAsync(tab, failedUrl);
                    return;
                }
            }
            await RunFillTickAsync();
        };
        wv.CoreWebView2.SourceChanged += (_, _) =>
        {
            if (_selectedTab == tab) AddressBox.Text = wv.Source.ToString();
        };
        // Proxy auth (v0.09): the login is answered here, scoped to the
        // proxy host only — never sent to a website's login prompt, and
        // never embedded in the --proxy-server flag (Chrome rejects that
        // with ERR_NO_SUPPORTED_PROXIES). Without stored credentials
        // WebView2 shows its default prompt.
        wv.CoreWebView2.BasicAuthenticationRequested += (_, e) =>
        {
            try
            {
                // NOTE: e.Uri is a string in this WebView2 SDK version
                // (1.0.2739.15), not a System.Uri — parse it for the host.
                if (string.IsNullOrEmpty(e.Uri) || string.IsNullOrEmpty(_proxyArg)) return;
                var uriHost = new Uri(e.Uri).Host;
                if (!string.Equals(uriHost, ProxyHostOf(_proxyArg), StringComparison.OrdinalIgnoreCase)) return;
                // v0.27 (Item 4): the proxy asks for a login but no
                // credentials were stored — WebView2 shows its own
                // dialog now, and the window says why in plain words
                // (no username, password, host or port in the text —
                // nothing sensitive). Fix: save the proxy password in
                // Settings -> Browser Options (it lands in Windows
                // Credential Manager, never in a file).
                if (string.IsNullOrEmpty(_proxyUser))
                {
                    SetStatus(L.T("Bw_ProxyAuthMissing"));
                    return;
                }
                e.Response.UserName = _proxyUser;
                e.Response.Password = _proxyPass ?? "";
            }
            catch { }
        };
    }

    private static bool IsCertificateError(Microsoft.Web.WebView2.Core.CoreWebView2WebErrorStatus status) => status is
        Microsoft.Web.WebView2.Core.CoreWebView2WebErrorStatus.CertificateCommonNameIsIncorrect
        or Microsoft.Web.WebView2.Core.CoreWebView2WebErrorStatus.CertificateExpired
        or Microsoft.Web.WebView2.Core.CoreWebView2WebErrorStatus.ClientCertificateContainsErrors
        or Microsoft.Web.WebView2.Core.CoreWebView2WebErrorStatus.CertificateRevoked
        or Microsoft.Web.WebView2.Core.CoreWebView2WebErrorStatus.CertificateIsInvalid;

    // Host part of a normalized "scheme://host:port" proxy arg, brackets
    // stripped (Uri.Host never carries them) — for the auth-host match.
    private static string ProxyHostOf(string proxyArg)
    {
        var rest = proxyArg;
        var schemeEnd = rest.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd >= 0) rest = rest[(schemeEnd + 3)..];
        if (rest.StartsWith("[", StringComparison.Ordinal))
        {
            var close = rest.IndexOf(']');
            return close > 0 ? rest[1..close] : rest.Trim('[', ']');
        }
        var colon = rest.IndexOf(':');
        return colon >= 0 ? rest[..colon] : rest;
    }

    // Proxy auto-fallback: drop the proxied environment, recreate it clean
    // (System IP, --no-proxy-server), re-attach the handlers and reload
    // the failed URL once.
    private async Task RecreateTabWithoutProxyAsync(TabView tab, string url)
    {
        _proxyFailed = true;
        _proxyArg = null; _proxyUser = null; _proxyPass = null; _proxyCountry = null;
        UpdateProxyLabel();
        try { tab.View.Dispose(); } catch { }
        WebViewHost.Children.Remove(tab.View);
        _sharedEnv = null;
        _envCreateTask = null;
        var wv = new WebView2();
        tab.View = wv;
        WebViewHost.Children.Add(wv);
        SelectTab(tab);
        await CreateSharedEnvAsync();
        if (_sharedEnv != null)
        {
            try { await wv.EnsureCoreWebView2Async(_sharedEnv); }
            catch (Exception ex) { _envError = ex.Message; }
        }
        ApplyDesktopUserAgent(wv);
        if (wv.CoreWebView2 == null)
        {
            if (!string.IsNullOrEmpty(_envError)) SetStatus(L.T("Bw_EnvFailedFmt", _envError));
            return;
        }
        AttachWebViewHandlers(tab, wv);
        try { wv.Source = new Uri(url); } catch { }
    }

    private void SelectTab(TabView tab)
    {
        _selectedTab = tab;
        foreach (var t in _tabs)
        {
            t.View.Visibility = t == tab ? Visibility.Visible : Visibility.Collapsed;
            // v0.25: live resource references (see chip creation) —
            // direct brush assignments would freeze the tab colours
            // at the theme that was active when the tab was selected.
            t.Chip.SetResourceReference(Border.BackgroundProperty, t == tab ? "CardBrush" : "TabChipBrush");
            t.TitleText.FontWeight = t == tab ? FontWeights.SemiBold : FontWeights.Normal;
            t.TitleText.SetResourceReference(TextBlock.ForegroundProperty, t == tab ? "TextBrush" : "MutedBrush");
        }
        if (tab.View.Source != null) AddressBox.Text = tab.View.Source.ToString();
    }

    private void CloseTab(TabView tab)
    {
        _tabs.Remove(tab);
        TabStrip.Children.Remove(tab.Chip);
        WebViewHost.Children.Remove(tab.View);
        try { tab.View.Dispose(); } catch { }
        if (_tabs.Count == 0) { Close(); return; }
        if (_selectedTab == tab) SelectTab(_tabs[^1]);
    }

    // Task 8 guard: NO WebView2 call runs before CoreWebView2 exists.
    // Returns true when this tab's WebView2 is initialized (or was
    // initialized by this call). On failure shows the REAL reason instead
    // of crashing ("browser tayyar nahi ho saka — wajah: ..."). The
    // WebView2 is captured by the caller BEFORE the await, so a tab switch
    // mid-init cannot send a call to a different, uninitialized tab.
    private async Task<bool> EnsureBrowserReadyAsync(WebView2 wv)
    {
        if (wv.CoreWebView2 != null) return true;
        if (!await CreateSharedEnvAsync()) { ShowInitFailed(); return false; }
        if (_sharedEnv == null) { ShowInitFailed(); return false; }
        try { await wv.EnsureCoreWebView2Async(_sharedEnv); }
        catch (Exception ex) { _envError = ex.Message; ShowInitFailed(); return false; }
        if (wv.CoreWebView2 == null) { ShowInitFailed(); return false; }
        ApplyDesktopUserAgent(wv);
        return true;
    }

    private void ShowInitFailed()
    {
        var reason = string.IsNullOrEmpty(_envError) ? L.T("Bw_EnvFailedUnknown") : _envError;
        // v0.10 (Task 7): the WebView2 "not in the correct state" error
        // (0x8007139F) means an environment for this profile is already
        // running with different options — tell the user what to do,
        // not just the error text. (The status bar still truncates long
        // text with an ellipsis by design — the full reason + this hint
        // are in this dialog, whose message wraps and scrolls.)
        if (reason.IndexOf("correct state", StringComparison.OrdinalIgnoreCase) >= 0
            || reason.IndexOf("8007139F", StringComparison.OrdinalIgnoreCase) >= 0)
            reason += " " + L.T("Bw_EnvProxyHint");
        var msg = L.T("Bw_EnvFailedFmt", reason);
        SetStatus(msg);
        DialogService.Show(msg, L.T("Bw_Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private async void Navigate(string url)
    {
        var wv = CurrentWebView;
        if (wv == null) return;
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) url = "https://" + url;
        if (!await EnsureBrowserReadyAsync(wv)) return;
        try { wv.Source = new Uri(url); }
        catch { DialogService.Show(L.T("Bw_BadAddress"), L.T("Bw_Title"), MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    // v0.41 (Item F/H): public navigation for the finish chain —
    // after the 2FA wizard the SAME session opens Outlook so the
    // user can verify everything before the close-confirm dialog.
    public void NavigateTo(string url) => Navigate(url);

    // v0.25 (Item 10, Update 6 step 4): is this tab on the Additional
    // security manage page? The recovery-code fallback completes there
    // (no wizard to finish) once the generated code was reported.
    private bool IsTwoFactorAdditionalPage()
    {
        try { return (CurrentWebView?.Source?.ToString() ?? "").IndexOf("/proofs/manage/additional", StringComparison.OrdinalIgnoreCase) >= 0; }
        catch { return false; }
    }

    // Microsoft hosts only — never inject into any other page.
    // account.microsoft.com is the two-step-verification wizard host
    // (v0.16, Task 5) — the 2FA driver only runs there (and on the
    // sign-in hosts the wizard redirects to).
    private static readonly string[] FillHosts =
    {
        "signup.live.com", "login.live.com", "login.microsoftonline.com", "outlook.live.com",
        "account.microsoft.com", "account.live.com"
    };

    // ---------- Fill engine ----------
    private void SetFillState()
    {
        if (_fill == null)
        {
            // No fill session for THIS window (e.g. opened from the
            // sidebar). The pill must show the real setting, not a stale
            // OFF: ON when "Auto-fill on open" is enabled (ready), OFF
            // only when the setting itself is disabled. Pause is disabled
            // — there is nothing to pause without a session.
            bool autoFillOn = true;
            try { autoFillOn = new SettingsService().Current.BrowserAutoFill; } catch { }
            FillPauseBtn.IsEnabled = false;
            if (autoFillOn)
            {
                FillStatusLabel.Text = L.T("Bw_FillOn");
                FillStatusLabel.Foreground = PillBrushes.GreenFg;
                FillPill.Background = PillBrushes.GreenBg;
                FillPillIcon.Fill = PillBrushes.GreenFg;
            }
            else
            {
                FillStatusLabel.Text = L.T("Bw_FillOff");
                FillStatusLabel.Foreground = PillBrushes.GreyFg;
                FillPill.Background = PillBrushes.GreyBg;
                FillPillIcon.Fill = PillBrushes.GreyFg;
            }
            FillPauseBtn.Content = L.T("Bw_Pause");
            return;
        }
        FillPauseBtn.IsEnabled = true;
        bool paused = _fillPaused || _challengePaused;
        FillStatusLabel.Text = paused ? L.T("Bw_FillPaused") : L.T("Bw_FillOn");
        // v0.16 (Task 2): pill colours come from PillBrushes (HTML
        // palette) — the old code hardcoded Tailwind #DCFCE7/#15803D
        // here. The lightning icon follows the label colour.
        FillStatusLabel.Foreground = paused ? PillBrushes.OrangeFg : PillBrushes.GreenFg;
        FillPill.Background = paused ? PillBrushes.OrangeBg : PillBrushes.GreenBg;
        FillPillIcon.Fill = paused ? PillBrushes.OrangeFg : PillBrushes.GreenFg;
        FillPauseBtn.Content = paused ? L.T("Bw_Resume") : L.T("Bw_Pause");
    }

    // The ACTIVE proxy, exactly as passed to the browser: scheme +
    // host:port (+ country when known), or "System IP" when no proxy
    // applies — so the user can always see what is actually in effect
    // (Task 7d). Updated after the auto-fallback clears the proxy too.
    private void UpdateProxyLabel()
    {
        if (ProxyLabel == null) return;
        // v0.13 (Task 3): a proxy that failed twice is shown as FAILED,
        // never as a plain "System IP" — the user must see WHY the proxy
        // is gone (the old label hid the fallback completely).
        if (_proxyFailed)
        {
            ProxyLabel.Text = L.T("Bw_ProxyFailedSystem");
            return;
        }
        ProxyLabel.Text = string.IsNullOrEmpty(_proxyArg)
            ? L.T("Bw_ProxySystem")
            : L.T("Bw_ProxyActiveFmt", _proxyArg) + (string.IsNullOrEmpty(_proxyCountry) ? "" : " (" + _proxyCountry + ")");
    }

    private void SetStatus(string text)
    {
        try { StatusLabel.Text = text; } catch { }
    }

    public void PauseAutoFill()
    {
        _fillPaused = true;
        _fillTimer?.Stop();
        SetFillState();
        SetStatus(L.T("Bw_PausedByUser"));
    }

    // v0.50 (Items 9/10): the shared tick block calls these — the
    // CDP driver has the same two helpers (Raise-based there).
    private void RaiseDobTyped(string dob)
    {
        try { FillDobTyped?.Invoke(this, new FillDobTypedEventArgs(_originalEmail, dob)); } catch { }
    }

    private void RaiseNoticeNoButton(string diag)
    {
        try { NoticeNoButton?.Invoke(this, new NoticeNoButtonEventArgs(_originalEmail, diag)); } catch { }
    }

    // v0.53 (Item 3): the notice click carries the page's actual
    // words (capture) — the v0.52 log had no notice line at all.
    // diag is "" for the fill loop's notice (the driver script does
    // not report one there) and the capture for the 2FA path.
    private void RaiseNoticeClicked(string step, string diag = "")
    {
        try { FillNoticeClicked?.Invoke(this, new NoticeClickedEventArgs(_originalEmail, step, diag)); } catch { }
    }

    private void RaiseStillWaiting(string kind, string step)
    {
        try { FillStillWaiting?.Invoke(this, new FillStillWaitingEventArgs(_originalEmail, kind, step)); } catch { }
    }

    private void RaiseCodePut(bool ok, int attempt)
    {
        try { TwoFactorCodePut?.Invoke(this, new TwoFactorCodePutEventArgs(_originalEmail, ok, attempt)); } catch { }
    }

    private void RaiseTwoFactorStalled(string url)
    {
        try { TwoFactorStalled?.Invoke(this, new TwoFactorStalledEventArgs(_originalEmail, url)); } catch { }
    }

    private void RaiseTwoFactorNoAdvanceButton(string step)
    {
        try { TwoFactorNoAdvanceButton?.Invoke(this, new TwoFactorNoAdvanceButtonEventArgs(_originalEmail, step)); } catch { }
    }

    private void RaiseTwoFactorDiag(string diag)
    {
        try { TwoFactorDiag?.Invoke(this, new TwoFactorDiagEventArgs(_originalEmail, diag)); } catch { }
    }

    private void RaiseTwoFactorReauth(string action)
    {
        try { TwoFactorReauth?.Invoke(this, new TwoFactorReauthEventArgs(_originalEmail, action)); } catch { }
    }

    public void ResumeAutoFill()
    {
        if (_manualTakenPause) _adoptManualUsername = true;
        _manualTakenPause = false;
        _fillPaused = false;
        _challengePaused = false;
        _pausedKind = "";
        _waitingRecoveryEmail = false;
        _waitingRecoverySkip = false;
        // v0.50 (Item 10 — MANUAL DOB): clear the DOB latch. (The
        // old engine resetDobNext call is DELETED with the auto-fill
        // — the engine holds no DOB Next counter anymore.)
        _waitingDobNext = false;
        _dobNextStuckReported = false;
        CaptchaBanner.Visibility = Visibility.Collapsed;
        SetFillState();
        SetStatus(L.T("Bw_Resumed"));
        if (_fill != null && !_fillDone)
        {
            _fillTimer?.Start();
            _ = RunFillTickAsync();
        }
    }

    private void UpdateChallengeBanner(string kind)
    {
        // The banner always shows the CURRENT pause kind — a press-and-
        // hold challenge gets its own guidance, never a stale CAPTCHA
        // message (v0.09). Only called while paused.
        CaptchaBannerText.Text = kind switch
        {
            "phone" => L.T("Bw_PhoneBanner"),
            "otp" => L.T("Bw_OtpBanner"),
            "presshold" => L.T("Bw_PressHoldBanner"),
            // v0.50 (Item 10 — MANUAL DOB): the DOB page is showing
            // — the user types the form's DOB and clicks Next himself.
            "dobnext" => L.T("Bw_DobNextBanner"),
            // v0.50 (Item 9): the notice is showing but its OK button
            // could not be found — the user clicks OK himself.
            "notice" => L.T("Bw_NoticeBanner"),
            // v0.16 (Task 5): the 2FA wizard wants an identity code
            // first (recovery email/phone) — the user's step.
            "twofactor-identity" => L.T("Bw_TwoFactorIdentityBanner"),
            // v0.16 (Task 5): sign-in needed, or the wizard offers no
            // "Other" / different-authenticator option — the user
            // decides in the window, the app never guesses a path.
            "twofactor-help" => L.T("Bw_TwoFactorHelpBanner"),
            _ => L.T("Bw_CaptchaBanner")
        };
        CaptchaBanner.Visibility = Visibility.Visible;
        SetStatus(CaptchaBannerText.Text);
    }

    private void PauseForChallenge(string kind)
    {
        // v0.09 WATCH MODE: the timer KEEPS RUNNING while paused — the
        // tick watches for the challenge to disappear and resumes by
        // itself. Resume is only a manual fallback. (The old code stopped
        // the timer here, so nothing ever resumed and the banner stayed
        // "CAPTCHA" on later pages like the DOB page.)
        // v0.52 (Item 4): a pause logs ONCE per episode — an
        // already-paused same-kind call is a no-op (see the CDP
        // driver: the 2FA tick re-paused every tick, so "Paused:
        // twofactor-help" re-logged every ~4-5 s, live 2026-12-03).
        if (_challengePaused && _pausedKind == kind) return;
        _challengePaused = true;
        _pausedKind = kind;
        // v0.51 (Item 3): the still-waiting clock starts at the pause.
        _lastStillWaitingUtc = DateTime.UtcNow;
        UpdateChallengeBanner(kind);
        SetFillState();
        try { FillChallenge?.Invoke(this, new FillChallengeEventArgs(kind, _originalEmail)); } catch { }
    }

    // No stored recovery email: pause so the user types it on the page
    // (the address is NEVER invented). Watch mode resumes by itself
    // once the field holds a value.
    private void PauseForManualRecovery()
    {
        _challengePaused = true;
        _waitingRecoveryEmail = true;
        CaptchaBannerText.Text = L.T("Bw_RecoveryEmailBanner");
        CaptchaBanner.Visibility = Visibility.Visible;
        SetFillState();
        SetStatus(L.T("Bw_RecoveryEmailBanner"));
        // v0.16 (Task 3, F4): the main window must hear about this
        // pause too — CDP raises FillChallenge for the same step, the
        // built-in window never did, so its pill stayed Ready while
        // the user was stuck typing a recovery email.
        RaiseManualChallenge("recovery");
    }

    // v0.14 (Task 4): skip is ON but Microsoft offers no skip control
    // on this page — pause so the user types the recovery email or
    // clicks the page's own skip link. Watch mode resumes by itself
    // once the step is left or the field holds a value.
    private void PauseForManualRecoverySkip()
    {
        _challengePaused = true;
        _waitingRecoverySkip = true;
        CaptchaBannerText.Text = L.T("Bw_RecoverySkipManualBanner");
        CaptchaBanner.Visibility = Visibility.Visible;
        SetFillState();
        SetStatus(L.T("Bw_RecoverySkipManualBanner"));
        // v0.16 (Task 3, F4): same as above — kind "recovery".
        RaiseManualChallenge("recovery");
    }

    private void PauseForManualUsername()
    {
        _challengePaused = true;
        _manualTakenPause = true;
        _fillTimer?.Stop();
        CaptchaBannerText.Text = L.T("Bw_TakenManual");
        CaptchaBanner.Visibility = Visibility.Visible;
        SetFillState();
        SetStatus(L.T("Bw_TakenManual"));
        // v0.16 (Task 3, F4): same as above — kind "taken".
        RaiseManualChallenge("taken");
    }

    // Raises FillChallenge for a manual (non-driver) pause, once per
    // kind: _pausedKind is the guard — these methods are called once
    // per pause (the tick returns early while _challengePaused), and
    // the tick's kind-change branch re-raises on a real kind change.
    private void RaiseManualChallenge(string kind)
    {
        if (_pausedKind == kind) return;
        _pausedKind = kind;
        try { FillChallenge?.Invoke(this, new FillChallengeEventArgs(kind, _originalEmail)); } catch { }
    }

    private void FinishFill()
    {
        if (_fillDone) return;
        _fillDone = true;
        _fillTimer?.Stop();
        SetStatus(L.T("Bw_StepDone"));
        try { FillFinished?.Invoke(this, EventArgs.Empty); } catch { }
    }

    // v0.25 (Item 11): what this window ended as, for
    // MainWindow.OnBulkWindowClosed — judged by what happened, not
    // by the fact that it closed. Order matters: a finished 2FA
    // wizard wins; a Microsoft block is Failed even though the
    // tick stopped; a finished fill is Created; landing on a
    // post-creation step (notice / passkey / stay-signed-in / done)
    // proves creation even if FillFinished never fired (the window
    // closed first); anything else is Unknown.
    public CreationOutcome Outcome
    {
        get
        {
            if (_twoFactorCompleted) return CreationOutcome.TwoFactorDone();
            if (_blockedReported && !string.IsNullOrEmpty(_blockedReason))
                return CreationOutcome.Failed(_blockedReason);
            if (_fillDone) return CreationOutcome.Created();
            if (_lastFillStep is "notice" or "passkey" or "staysignedin" or "done")
                return CreationOutcome.Created();
            return CreationOutcome.Unknown();
        }
    }

    // v0.16 (Task 5): one tick of the two-step-verification wizard.
    // The engine reports the page's step; C# owns the decisions:
    //  - key found -> TwoFactorKeyFound ONCE (the main window saves
    //    it to Credential Manager immediately — the key is shown once
    //    only) and keep it here for code generation.
    //  - verify-code -> a FRESH TOTP from the saved key, only when at
    //    least 10 s of the 30 s window are left; max 2 attempts, then
    //    pause for the user. The code is never stored.
    //  - identity / sign-in / no-Other-option -> PAUSE for the user
    //    (watch mode: the timer keeps ticking; when the step changes,
    //    the flow resumes by itself).
    //  - recovery code -> TwoFactorRecoveryCodeFound (save only) and
    //    keep ticking — the wizard still has Next, Next, Finish.
    //  - done -> TwoFactorCompleted once, timer stops.
    //  FillFinished is NEVER raised here — the account already exists,
    //  there is nothing to auto-save.
    private async Task RunTwoFactorTickAsync(WebView2 wv)
    {
        if (_twoFactorCompleted || _fillPaused) return;
        if (!await EnsureFillEngineAsync()) return;
        // v0.53 (Item 2): start the engine's 60 s settling clock on the
        // first tick (the engine is guaranteed injected here —
        // BeginTwoFactorSetup cannot call it: the page may still be
        // loading when the loop starts).
        if (!_twoFactorSessionStartNotified)
        {
            _twoFactorSessionStartNotified = true;
            try { await wv.CoreWebView2.ExecuteScriptAsync("try{var E=window.OAMFillEngine;if(E&&E.twoFactorSessionStart)E.twoFactorSessionStart();}catch(e){}"); } catch { }
        }
        string raw;
        try { raw = await wv.CoreWebView2.ExecuteScriptAsync(TwoFactorDriverScript); }
        catch { return; }
        string? inner = null;
        try { inner = JsonSerializer.Deserialize<string>(raw); } catch { }
        if (inner == null) return;
        using var doc = JsonDocument.Parse(inner);
        var root = doc.RootElement;
        string Step() => root.TryGetProperty("step", out var v) ? v.GetString() ?? "unknown" : "unknown";
        bool Flag(string n) => root.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
        string Text(string n) => root.TryGetProperty(n, out var v) ? v.GetString() ?? "" : "";
        var step = Step();
        // Watch mode: paused for the user, but the wizard moved on —
        // resume by itself.
        // v0.52 (Item 4): the old rule resumed on ANY non-identity /
        // signin / unknown step — including 'verify-code' with NO key,
        // the very challenge that paused it. The next tick re-paused
        // and re-logged, so "Paused: twofactor-help" flapped every
        // ~4-5 s (live 2026-12-03). Resume ONLY on genuine progress:
        // a step the engine can drive (key / recovery / finishing /
        // done / intro / choose-app / setup-app / app-password /
        // post-creation), a clicked action this tick, or a verify-code
        // page WITH a key now available. Anything else stays paused
        // (the 90 s still-waiting reminder is the only repeat log).
        if (_challengePaused)
        {
            // v0.53 (Item 4): the tick used to return here with NO diag
            // at all — the Logs went silent for the whole
            // manual-completion window (live 2026-12-04: 71 s, no
            // diag). Emit the diag even while paused: on a change,
            // and on the 90 s still-waiting cadence (the fill loop's
            // reminder, which the 2FA path never reached), so a stall
            // always leaves its evidence. The raise below shares
            // _twoFactorLastDiag, so a diag is never logged twice.
            var pausedDiag = Text("diag");
            if (!string.IsNullOrEmpty(pausedDiag) && pausedDiag != _twoFactorLastDiag)
            {
                _twoFactorLastDiag = pausedDiag;
                RaiseTwoFactorDiag(pausedDiag);
            }
            else if (Flag("diagRepeat") && DateTime.UtcNow - _lastStillWaitingUtc >= TimeSpan.FromSeconds(90))
            {
                _lastStillWaitingUtc = DateTime.UtcNow;
                RaiseStillWaiting(_pausedKind, step);
                if (!string.IsNullOrEmpty(_twoFactorLastDiag)) RaiseTwoFactorDiag(_twoFactorLastDiag);
            }
            if (step is "identity" or "signin" or "unknown") return;
            var progressStep = step is "key" or "recovery" or "recovery-generate" or "finishing" or "done" or "intro" or "choose-app" or "setup-app" or "app-password" or "notice" or "passkey" or "staysignedin";
            var clickedSomething = !string.IsNullOrEmpty(Text("action"));
            var codeReady = step == "verify-code" && (!string.IsNullOrEmpty(Text("key")) || !string.IsNullOrEmpty(_twoFactorKey));
            if (!progressStep && !clickedSomething && !codeReady) return;
            ResumeAutoFill();
            return;
        }
        // v0.51 (Item 1): the post-creation notice / passkey /
        // stay-signed-in interstitial can sit between creation-finish
        // and the wizard — the driver script clicks it (see
        // TwoFactorDriverScript); log the click and keep ticking.
        // Without this the wizard sat on 'unknown' with no log at all
        // (v0.50 live: the 3-minute silent gap).
        if (step is "notice" or "passkey" or "staysignedin")
        {
            if (!_twoFactorNoticeLogged)
            {
                _twoFactorNoticeLogged = true;
                // v0.53 (Item 3): the click is logged with what the
                // page actually said (capture) — the v0.52 log had no
                // notice line at all (live 2026-12-04).
                RaiseNoticeClicked(step, Text("noticeDiag"));
            }
            return;
        }
        if (Flag("done")) { CompleteTwoFactor(null); return; }
        // v0.41 (Item H): post-Finish completion — after the Finish
        // click the wizard lands on the account home page, where the
        // engine sees 'unknown' (no wizard markers) and the 60 s
        // fallback above never fires (progress WAS seen). Two
        // consecutive 'unknown' ticks after a Finish click mean the
        // wizard is over — complete it.
        if (Text("action") == "clickedFinish") { _twoFactorFinishClicked = true; _twoFactorUnknownTicks = 0; }
        else if (_twoFactorFinishClicked)
        {
            if (step == "unknown")
            {
                if (++_twoFactorUnknownTicks >= 2) { CompleteTwoFactor(null); return; }
            }
            else _twoFactorUnknownTicks = 0;
        }
        var recoveryCode = Text("recoveryCode");
        // v0.25 (Item 10, Update 6 step 4): on the /additional fallback
        // page there is no wizard to finish — once the generated code
        // was reported on an EARLIER tick (this tick is a repeat, not
        // the first report), the setup is done. The one-tick delay
        // matters: the save handler runs between the two ticks.
        if (step == "recovery" && !string.IsNullOrEmpty(recoveryCode)
            && recoveryCode == _twoFactorRecoveryReportedCode && IsTwoFactorAdditionalPage())
        { CompleteTwoFactor(null); return; }
        if (!string.IsNullOrEmpty(recoveryCode) && recoveryCode != _twoFactorRecoveryReportedCode)
        {
            // v0.25 (Item 10, Update 6 step 3): SAVE ONLY — the wizard
            // is NOT done when the code shows (Next, Next, Finish
            // still owed). The old code completed here and the wizard
            // tail was never driven. Report once per code (it stays
            // visible across ticks) and keep ticking.
            _twoFactorRecoveryReportedCode = recoveryCode;
            try { TwoFactorRecoveryCodeFound?.Invoke(this, new TwoFactorRecoveryCodeEventArgs(_originalEmail, recoveryCode)); } catch { }
            SetStatus(L.T("Bw_TwoFactorRecoveryFound"));
        }
        // v0.41 (Item E): the recovery page shows but its code cannot
        // be read — raise it ONCE (loud in the Logs) instead of
        // stalling silently.
        if (Flag("recoveryCodeUnreadable") && !_twoFactorRecoveryUnreadableLogged)
        {
            _twoFactorRecoveryUnreadableLogged = true;
            try { TwoFactorRecoveryUnreadable?.Invoke(this, EventArgs.Empty); } catch { }
        }

        // v0.50 (Item 11): the key page shows but the key cannot be
        // read — raise it ONCE (loud in the Logs) instead of stalling
        // silently. The wizard still advances by hand; the log names
        // the reason so the next report says exactly where it stopped.
        if (Flag("keyUnreadable") && !_twoFactorKeyUnreadableLogged)
        {
            _twoFactorKeyUnreadableLogged = true;
            try { TwoFactorKeyUnreadable?.Invoke(this, new TwoFactorKeyUnreadableEventArgs(Text("keyDiag"))); } catch { }
        }
        // v0.52 (Item 3): the recovery / finishing page shows but its
        // Next/Finish button cannot be found — raise it ONCE (loud in
        // the Logs) instead of sitting on the page silently (live
        // 2026-12-03: code visible, Next unclicked, no log).
        if (Flag("noAdvanceButton") && !_twoFactorNoAdvanceButtonLogged)
        {
            _twoFactorNoAdvanceButtonLogged = true;
            RaiseTwoFactorNoAdvanceButton(step);
        }
        else if (!Flag("noAdvanceButton")) _twoFactorNoAdvanceButtonLogged = false;
        // v0.52 (Item 4): one-line stuck-tick diagnosis (step + URL +
        // key reason + frames) — log each NEW diag once, so the next
        // live report names the exact page instead of guessing.
        var diag = Text("diag");
        if (!string.IsNullOrEmpty(diag) && diag != _twoFactorLastDiag)
        {
            _twoFactorLastDiag = diag;
            RaiseTwoFactorDiag(diag);
        }
        // v0.25 (Item 10, Update 2): EnableTfa never opened the wizard
        // (redirected elsewhere) — after 60 s with no wizard step at
        // all, go to the Additional security manage page ONCE. Sign-in
        // is NOT a trigger: the user signs in and the wizard continues.
        // v0.53 (Item 2): 30 s -> 60 s, and never while the engine
        // still reports settling — the 18 s pause (live 2026-12-04)
        // was possibly a mid-redirect page, and the fallback must not
        // fire on a page that is still loading either.
        if (step is "identity" or "intro" or "choose-app" or "setup-app" or "qr" or "key" or "verify-code" or "recovery" or "recovery-generate" or "finishing" or "done" or "app-password")
        {
            _twoFactorProgressSeen = true;
            _twoFactorNoticeLogged = false;
        }
        // v0.55 (Item 2): re-auth happened but the wizard never came
        // back (Microsoft lands on the account home page, step
        // 'unknown') — return to EnableTfa ONCE, 20 s after the
        // sign-in click. The v0.54 return lived INSIDE the 60 s
        // no-progress fallback below, which requires
        // !_twoFactorProgressSeen — when any wizard step (intro /
        // choose-app) was seen BEFORE the re-auth, the return never
        // fired and the wizard stalled on the home page forever
        // (key never read, no code, empty Excel column).
        if (_twoFactorReauthDone && !_twoFactorReauthReturnTried && step == "unknown"
            && !Flag("settling")
            && (DateTime.UtcNow - _twoFactorReauthAt).TotalSeconds >= 20)
        {
            _twoFactorReauthReturnTried = true;
            var returnUrl = _twoFactorEntryUrl ?? _twoFactorFallbackUrl;
            if (!string.IsNullOrEmpty(returnUrl)) Navigate(returnUrl);
            return;
        }
        else if (!_twoFactorProgressSeen && !_twoFactorFallbackTried && step == "unknown"
            && !string.IsNullOrEmpty(_twoFactorFallbackUrl)
            && !Flag("settling")
            && (DateTime.UtcNow - _twoFactorStartedAt).TotalSeconds >= 60)
        {
            _twoFactorFallbackTried = true;
            Navigate(_twoFactorFallbackUrl);
            return;
        }
        // v0.51 (Item 2): the wizard sat on an 'unknown' page with
        // progress already seen but no completion for 90 s — log it
        // loud with the URL instead of ticking silently. The 60 s
        // no-progress fallback above already ran; this catches a
        // stall AFTER progress (v0.50 live: 3 min, nothing logged).
        if (step == "unknown" && _twoFactorProgressSeen && !_twoFactorFinishClicked)
        {
            if (_twoFactorLastProgressUtc == DateTime.MinValue) _twoFactorLastProgressUtc = DateTime.UtcNow;
            if (!_twoFactorStalledLogged && (DateTime.UtcNow - _twoFactorLastProgressUtc).TotalSeconds >= 90)
            {
                _twoFactorStalledLogged = true;
                try { RaiseTwoFactorStalled(wv.Source.ToString()); } catch { }
            }
        }
        else
        {
            _twoFactorLastProgressUtc = DateTime.UtcNow;
            _twoFactorStalledLogged = false;
        }
        var key = Text("key");
        if (!string.IsNullOrEmpty(key) && !_twoFactorKeyReported)
        {
            _twoFactorKeyReported = true;
            _twoFactorKey = key;
            try { TwoFactorKeyFound?.Invoke(this, new TwoFactorKeyEventArgs(_originalEmail, key)); } catch { }
            SetStatus(L.T("Bw_TwoFactorKeyFound"));
            return; // next tick sees the verify-code step
        }
        if (Flag("needIdentity")) { PauseForChallenge("twofactor-identity"); return; }
        // v0.54 (Item 1): the wizard landed on Microsoft's sign-in
        // page (re-auth) — sign back in with the account's OWN
        // password instead of pausing forever (live 2026-12-06).
        if (Flag("needSignIn"))
        {
            if (await TryTwoFactorSignInAsync()) return;
            PauseForChallenge("twofactor-help"); return;
        }
        if (Flag("needOther")) { PauseForChallenge("twofactor-help"); return; }
        // v0.42 (2FA combined page): the page wants a code but the code
        // input cannot be found — pause with guidance, never click Next
        // on an empty code box.
        if (Flag("codeInputMissing")) { PauseForChallenge("twofactor-help"); return; }
        if (Flag("needCode"))
        {
            // v0.55 (Item 2): no in-memory key does not always mean no
            // key — the wizard may have shown (and saved) it in an
            // earlier session / the extension path, or this session
            // restarted past the key page. Read the saved key from
            // Windows Credential Manager (same target the wizard
            // writes) before pausing; only a genuinely missing key
            // pauses. Never invent a key or a code.
            if (string.IsNullOrEmpty(_twoFactorKey))
            {
                try { _twoFactorKey = CredentialService.ReadTwoFactorKey(_originalEmail); } catch { _twoFactorKey = null; }
            }
            if (string.IsNullOrEmpty(_twoFactorKey)) { PauseForChallenge("twofactor-help"); return; }
            // A code that dies in under 10 s may expire mid-submit —
            // wait for the next window instead of entering a dying code.
            if (TotpService.SecondsRemaining(DateTimeOffset.UtcNow) < 10) return;
            if (_twoFactorCodeAttempts >= 2)
            {
                PauseForChallenge("twofactor-help");
                return;
            }
            var code = TotpService.GenerateCode(_twoFactorKey);
            if (string.IsNullOrEmpty(code)) { PauseForChallenge("twofactor-help"); return; }
            if (await EnterTwoFactorCodeAsync(code))
            {
                _twoFactorCodeAttempts++;
                _twoFactorCodeAt = DateTime.UtcNow;
                SetStatus(L.T("Bw_TwoFactorCodeEntered"));
                // v0.51 (Item 2): log the put — a generated code that
                // never lands in the box used to be invisible.
                RaiseCodePut(true, _twoFactorCodeAttempts);
            }
            else
            {
                // v0.40 (Item 5, link 4): a FAILED enter used to count
                // for nothing — the driver retried forever with a
                // fresh code each tick, silently. Count it; the
                // attempts>=2 guard above pauses on the next tick.
                _twoFactorCodeAttempts++;
                RaiseCodePut(false, _twoFactorCodeAttempts);
            }
            return;
        }
        // choose-app / qr clicks and mid-transition steps: the engine
        // already clicked; the next tick sees the new screen.
        SetStatus(L.T("Bw_TwoFactorStepFmt", step));
    }

    private void CompleteTwoFactor(string? recoveryCode)
    {
        if (_twoFactorCompleted) return;
        _twoFactorCompleted = true;
        _fillDone = true;
        _fillTimer?.Stop();
        CaptchaBanner.Visibility = Visibility.Collapsed;
        SetStatus(L.T("Bw_TwoFactorDone"));
        try { TwoFactorCompleted?.Invoke(this, new TwoFactorCompletedEventArgs(_originalEmail, recoveryCode)); } catch { }
    }

    private async Task<bool> EnterTwoFactorCodeAsync(string code)
    {
        try
        {
            var wv = CurrentWebView;
            if (wv?.CoreWebView2 == null) return false;
            if (!await EnsureFillEngineAsync()) return false;
            // The code travels only into the page's own field — never
            // into a log, never into storage.
            var script = "try{var E=window.OAMFillEngine;if(!E)false;else E.twoFactorEnterCode('" + code + "');}catch(e){false;}";
            var raw = await wv.CoreWebView2.ExecuteScriptAsync(script);
            return raw == "true";
        }
        catch { return false; }
    }

    // v0.54 (Item 1): 2FA re-auth — the wizard landed on Microsoft's
    // sign-in page and the engine only paused there (live 2026-12-06:
    // login.srf, "twofactor-help" forever). Sign back in with the
    // account's OWN password: the in-memory creation data first
    // (this session created the account minutes ago), Windows
    // Credential Manager second (saved there at creation). The
    // password travels only into the page's own field via the engine
    // (same pattern as the TOTP code above) — never into a log, never
    // into storage. A challenge page is never filled (the engine
    // reports it and we pause); two failed attempts pause too — never
    // loop on a wrong password. True = the engine clicked something
    // or is waiting on a load (next tick decides); false = pause.
    // (ExecuteScriptAsync returns a JSON-encoded string, so the
    // engine's JSON result is unwrapped before parsing.)
    private async Task<bool> TryTwoFactorSignInAsync()
    {
        try
        {
            if (_twoFactorSignInAttempts >= 2) return false;
            string? password = _fill?.Password;
            if (string.IsNullOrEmpty(password))
            {
                try { password = CredentialService.Read(_originalEmail); } catch { password = null; }
            }
            if (string.IsNullOrEmpty(password)) return false;
            var wv = CurrentWebView;
            if (wv?.CoreWebView2 == null) return false;
            if (!await EnsureFillEngineAsync()) return false;
            var script = "try{var E=window.OAMFillEngine;if(!E||!E.twoFactorSignIn)'null';else JSON.stringify(E.twoFactorSignIn(" + JsonSerializer.Serialize(_originalEmail) + "," + JsonSerializer.Serialize(password) + "));}catch(e){'null';}";
            var raw = await wv.CoreWebView2.ExecuteScriptAsync(script);
            string? inner = null;
            try { inner = JsonSerializer.Deserialize<string>(raw); } catch { }
            if (string.IsNullOrEmpty(inner) || inner == "null") return false;
            using var doc = JsonDocument.Parse(inner);
            var root = doc.RootElement;
            bool SFlag(string n) => root.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
            string SText(string n) => root.TryGetProperty(n, out var v) ? v.GetString() ?? "" : "";
            if (SFlag("challenge") || SFlag("noField")) return false;
            if (SFlag("failed")) { _twoFactorSignInAttempts++; return false; }
            if (SFlag("waiting")) return true;
            var action = SText("action");
            if (!string.IsNullOrEmpty(action))
            {
                _twoFactorReauthDone = true;
                _twoFactorReauthAt = DateTime.UtcNow;
                RaiseTwoFactorReauth(action);
                return true;
            }
            return false;
        }
        catch { return false; }
    }

    private async Task RunFillTickAsync()
    {
        // v0.09: _challengePaused no longer blocks the tick — the timer
        // keeps running in watch mode and the branch below resumes by
        // itself when the challenge disappears.
        if (_fill == null || _fillDone || _fillPaused || _filling) return;
        _filling = true;
        try
        {
            var wv = CurrentWebView;
            if (wv?.CoreWebView2 == null) return;

            // v0.16 (Task 5): 2FA setup window — the wizard driver, not
            // the signup driver. Same tick, same engine file.
            // v0.37 (Item 4): dispatched BEFORE the host check (CDP
            // parity) — the wizard lives on account.live.com, and the
            // old order returned before ever reaching this branch, so
            // a queued 2FA wizard never ticked at all in a built-in
            // window.
            if (_twoFactorMode) { await RunTwoFactorTickAsync(wv); return; }

            var host = new Uri(wv.Source.ToString()).Host.ToLowerInvariant();
            if (!FillHosts.Contains(host)) return;

            // v0.07: make sure the shared fill engine is injected before
            // the driver runs (once per page). Without it the driver
            // returns step "unknown" and the fields are left for the user.
            if (!await EnsureFillEngineAsync()) return;

            var data = new
            {
                username = _currentUsername,
                email = _fill.Email ?? "",
                password = _fill.Password ?? "",
                firstName = _fill.FirstName ?? "",
                lastName = _fill.LastName ?? "",
                dob = _fill.Dob?.ToString("yyyy-MM-dd") ?? "",
                country = _fill.Country ?? "",
                recoveryEmail = _fill.RecoveryEmail ?? "",
                skipRecovery = _fill.SkipRecoveryEmail,
                forceEmail = _forceEmail ?? "",
                retryFill = _takenAttempts > 0,
                watch = _challengePaused
            };
            var script = FillDriverScript.Replace("__FILL_JSON__", JsonSerializer.Serialize(data));
            string raw = await wv.CoreWebView2.ExecuteScriptAsync(script);
            string? inner = null;
            try { inner = JsonSerializer.Deserialize<string>(raw); } catch { }
            if (inner == null) return;
            using var doc = JsonDocument.Parse(inner);
            var root = doc.RootElement;
            string Step() => root.TryGetProperty("step", out var v) ? v.GetString() ?? "unknown" : "unknown";
            bool Flag(string n) => root.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
            string Text(string n) => root.TryGetProperty(n, out var v) ? v.GetString() ?? "" : "";
            var step = Step();
            var challenge = Text("challenge");
            var blocked = Text("blocked");
            var done = Flag("done");
            var takenError = Flag("takenError");
            var clickedNext = Flag("clickedNext");
            var recoverySkipped = Flag("recoverySkipped");
            var pageError = Text("pageError");
            var currentEmail = Text("currentEmailValue");

            // v0.25 (Item 11): outcome tracking — remember the last
            // fill step (a post-creation notice/passkey/stay-signed-in
            // step proves the account was created even if the window
            // closes before FillFinished fires) and the block reason.
            if (!string.IsNullOrEmpty(step)) _lastFillStep = step;
            if (!string.IsNullOrEmpty(blocked)) _blockedReason = blocked;

            // v0.51 (Item 1): the notice was seen and its button clicked —
            // report it even while paused (the driver script clicks OK
            // before the watch return, so this flag is the only record of
            // the click; without it a working click is invisible in the
            // Logs, exactly like the v0.50 live test).
            if (step != "notice" && step != "passkey" && step != "staysignedin") _noticeClickedReported = false;
            else if (Flag("noticeClicked") && !_noticeClickedReported)
            {
                _noticeClickedReported = true;
                // v0.53 (Item 3): the fill driver script copies the
                // notice capture into noticeDiag — same evidence as the
                // 2FA path.
                RaiseNoticeClicked(step, Text("noticeDiag"));
            }

            // v0.51 (Item 1): done needs TWO consecutive ticks — the first
            // 'done' only arms the finish. A notice that renders a tick
            // late (v0.50 live: the loop had already exited, so the notice
            // sat unclicked) is seen on the second tick instead of being
            // missed forever.
            if (done)
            {
                if (_doneConfirmTicks < 1) { _doneConfirmTicks++; return; }
                FinishFill(); return;
            }
            _doneConfirmTicks = 0;
            // v0.21 (Item 2): browser startup-setup screen — same as
            // the CDP driver: report once (status + event), keep
            // ticking so the signup page fills when it appears.
            // Stuck: banner + event, the user clicks by hand.
            if (step == "setup")
            {
                if (Flag("setupClicked") && !_setupReported)
                {
                    _setupReported = true;
                    SetStatus(L.T("Bw_SetupHandled"));
                    try { FillSetupHandled?.Invoke(this, EventArgs.Empty); } catch { }
                }
                if (Flag("setupStuck") && !_setupStuckReported)
                {
                    _setupStuckReported = true;
                    CaptchaBannerText.Text = L.T("Bw_SetupStuck");
                    CaptchaBanner.Visibility = Visibility.Visible;
                    SetStatus(L.T("Bw_SetupStuck"));
                    try { FillSetupStuck?.Invoke(this, EventArgs.Empty); } catch { }
                }
                return;
            }
            // v0.43 (Item 10): Microsoft Loading interstitial — the DOB
            // Next worked and Microsoft is holding the request. Do
            // NOTHING here: no clicks, no reload, no timeout. Report
            // once per episode and keep waiting until the next real
            // step appears (the user can stop manually).
            if (step == "loading")
            {
                if (!_loadingReported)
                {
                    _loadingReported = true;
                    try { FillLoading?.Invoke(this, new FillLoadingEventArgs(_originalEmail)); } catch { }
                }
                return;
            }
            _loadingReported = false;
            // Watch mode (v0.09): paused, but the timer kept running and
            // the driver reported only the challenge/step (no filling).
            // Resume by itself when the user finishes — Resume is only a
            // manual fallback, never required.
            if (_challengePaused)
            {
                // v0.51 (Item 3): still waiting — the engine is paused on
                // one kind, not stuck. Remind the Logs at most once per
                // 90 s so a minutes-long silent wait is visible instead
                // of a dead log (v0.50 live: 3+ min with nothing logged).
                if ((DateTime.UtcNow - _lastStillWaitingUtc).TotalMinutes >= 1.5)
                {
                    _lastStillWaitingUtc = DateTime.UtcNow;
                    RaiseStillWaiting(_pausedKind, step);
                }
                if (!string.IsNullOrEmpty(challenge))
                {
                    // v0.16 (Task 3, F4): a kind change mid-pause is a
                    // NEW challenge for the main window (CDP parity:
                    // CdpBrowserService re-raises on kind change).
                    // RaiseManualChallenge sets _pausedKind itself.
                    if (challenge != _pausedKind) { UpdateChallengeBanner(challenge); RaiseManualChallenge(challenge); }
                    return;
                }
                // v0.50 (Item 10 — MANUAL DOB): the DOB latch — stay
                // paused while still on the DOB page (step 'dob' or
                // the shared country+DOB page); resume by itself when
                // the page advances (the user typed the DOB and
                // clicked Next by hand). The old retry-cap trigger
                // (dobNextStuck) is DELETED with the auto-fill.
                if (_waitingDobNext)
                {
                    if (step != "dob" && step != "country") { _waitingDobNext = false; _dobNextStuckReported = false; ResumeAutoFill(); return; }
                    return;
                }
                if (_waitingRecoverySkip)
                {
                    // v0.14 (Task 4): user typed the address instead of
                    // skipping — resume; the engine respects the typed
                    // value and clicks Next from there.
                    if (Flag("recoveryTyped")) { _waitingRecoverySkip = false; ResumeAutoFill(); return; }
                    if (Flag("waitingRecoverySkip")) return; // still on the recovery page
                    _waitingRecoverySkip = false;
                    ResumeAutoFill();
                    return;
                }
                if (_waitingRecoveryEmail)
                {
                    if (Flag("needRecoveryEmail")) return; // user has not typed it yet
                    _waitingRecoveryEmail = false;
                    ResumeAutoFill();
                    return;
                }
                if (_manualTakenPause) return; // wait for the user's Resume click
                ResumeAutoFill(); // challenge gone — resume by itself
                return;
            }
            if (!string.IsNullOrEmpty(challenge)) { PauseForChallenge(challenge); return; }
            // No stored recovery email — pause so the user types it on
            // the page (never invented); watch mode resumes by itself.
            if (Flag("needRecoveryEmail")) { PauseForManualRecovery(); return; }
            // v0.14 (Task 4): skip is ON but the page offers no skip
            // control — pause with guidance instead of filling anything.
            if (Flag("needRecoverySkipManual")) { PauseForManualRecoverySkip(); return; }
            // v0.14 (Task 4): the page's own skip control was clicked.
            // Report once per window (status + Create page via event);
            // the flow keeps going and FillFinished / auto-save follow.
            if (recoverySkipped && !_recoverySkippedReported)
            {
                _recoverySkippedReported = true;
                SetStatus(L.T("Bw_RecoverySkipped"));
                try { FillRecoverySkipped?.Invoke(this, EventArgs.Empty); } catch { }
            }
            // v0.08: Microsoft refused this signup — stop, record the
            // outcome (created / blocked + page error) and tell the user.
            // Never a bypass; the user may retry later or in another
            // browser. Reported once per window.
            if (!string.IsNullOrEmpty(blocked) && !_blockedReported)
            {
                _blockedReported = true;
                _fillTimer?.Stop();
                SetStatus(L.T("Bw_BlockedFmt", blocked));
                try { FillBlocked?.Invoke(this, new FillBlockedEventArgs(_originalEmail, blocked)); } catch { }
                return;
            }
            // v0.18 (Item 2): the DOB would not fill — mirror the
            // extension (content.js): 3 straight failure ticks =>
            // report once (banner + FillDobFailed event), then keep
            // ticking (watch mode resumes by itself when the user
            // types the DOB). Before 0.18 the driver dropped
            // res.dobFailure entirely, so the reason never reached
            // the Logs and the page just sat there.
            var dobFailure = Text("dobFailure");
            // v0.36: the DOB step's plain-language trail — rides with
            // the failure report so the Logs show where it stopped.
            var dobLog = Text("dobLog");
            if ((step == "dob" || step == "country") && !string.IsNullOrEmpty(dobFailure))
            {
                _dobFailStreak++;
                if (_dobFailStreak >= 3 && !_dobFailedReported)
                {
                    _dobFailedReported = true;
                    _dobBannerShown = true;
                    CaptchaBannerText.Text = L.T("Bw_DobBannerFmt", dobFailure);
                    CaptchaBanner.Visibility = Visibility.Visible;
                    SetStatus(CaptchaBannerText.Text);
                    try { FillDobFailed?.Invoke(this, new FillDobFailedEventArgs(_originalEmail, dobFailure, dobLog)); } catch { }
                }
            }
            else
            {
                _dobFailStreak = 0;
                _dobFailedReported = false;
                if (_dobBannerShown && !_challengePaused)
                {
                    _dobBannerShown = false;
                    CaptchaBanner.Visibility = Visibility.Collapsed;
                }
            }

            // v0.50 (Item 10 — MANUAL DOB): the DOB page is showing with
            // empty fields — pause once with guidance (the user types
            // the form's DOB and clicks Next himself). The latch in the
            // paused branch above resumes by itself when the page
            // advances; Resume is the manual fallback.
            if ((step == "dob" || step == "country") && Flag("needDob") && !_dobNextStuckReported)
            {
                _dobNextStuckReported = true;
                _waitingDobNext = true;
                PauseForChallenge("dobnext");
                return;
            }

            // v0.50 (Item 10 — MANUAL DOB): the user typed the DOB on
            // the page — report it once so the main window sets the
            // account record to the typed DOB (the record matches the
            // page, never a silent random DOB).
            var dobTyped = Text("dobTyped");
            if (!string.IsNullOrEmpty(dobTyped) && dobTyped != _dobTypedReported)
            {
                _dobTypedReported = dobTyped;
                RaiseDobTyped(dobTyped);
            }
            if (step != "dob" && step != "country") _dobTypedReported = "";

            // v0.50 (Item 9): the notice is showing but its OK button
            // could not be found — pause once with guidance (the user
            // clicks OK himself) and log what the engine saw, so the
            // next live report names the exact page shape.
            if (Flag("noticeNoButton") && !_noticeNoButtonReported)
            {
                _noticeNoButtonReported = true;
                RaiseNoticeNoButton(Text("noticeDiag"));
                PauseForChallenge("notice");
                return;
            }

            // v0.29 (Item 7): write failure — mirror the dobFailure
            // block above (3 straight failure ticks => report once:
            // banner + FillWriteFailed event), then keep ticking
            // (watch mode resumes by itself when the user types the
            // field on the page). The dobFailure block only fires on
            // the dob/country steps; a writeFailure can come from
            // email/password/name/recovery, so the step check is
            // "any step with a writeFailure", and the dob banner
            // (if shown) gives way to this one.
            var writeFailure = Text("writeFailure");
            if (!string.IsNullOrEmpty(writeFailure))
            {
                _writeFailStreak++;
                if (_writeFailStreak >= 3 && !_writeFailedReported)
                {
                    _writeFailedReported = true;
                    _writeBannerShown = true;
                    CaptchaBannerText.Text = L.T("Bw_WriteBannerFmt", writeFailure);
                    CaptchaBanner.Visibility = Visibility.Visible;
                    SetStatus(CaptchaBannerText.Text);
                    try { FillWriteFailed?.Invoke(this, new FillWriteFailedEventArgs(_originalEmail, writeFailure)); } catch { }
                }
            }
            else
            {
                _writeFailStreak = 0;
                _writeFailedReported = false;
                if (_writeBannerShown && !_challengePaused)
                {
                    _writeBannerShown = false;
                    CaptchaBanner.Visibility = Visibility.Collapsed;
                }
            }

            // Manual-username resume: adopt whatever username the user
            // typed into the page field.
            if (_adoptManualUsername && !string.IsNullOrEmpty(currentEmail))
            {
                _adoptManualUsername = false;
                var manual = currentEmail.Split('@')[0];
                if (!string.IsNullOrEmpty(manual) && manual != _currentUsername)
                {
                    _currentUsername = manual;
                    _baseUsername = manual;
                    // v0.37 (Item 2): the taken count is NOT reset — the
                    // adopted name follows a taken error, so it must
                    // fill BARE (retryFill stays true), never FULL.
                    _takenReported = false;
                    if (_fill != null) { _fill.Username = manual; _fill.Email = manual + "@outlook.com"; }
                }
            }

            // The variant we forced into the field stuck: clear the force
            // flag so later ticks fill normally.
            if (!string.IsNullOrEmpty(_forceEmail) && currentEmail == _forceEmail)
                _forceEmail = null;

            // Taken-retry state machine.
            if (_pendingTakenCheck != null)
            {
                var (at, _) = _pendingTakenCheck.Value;
                if (step != "email")
                {
                    // The step advanced: the variant was accepted.
                    _pendingTakenCheck = null;
                    if (_takenAttempts > 0 && !_takenReported && _fill != null)
                    {
                        _takenReported = true;
                        try { FillUsernameAccepted?.Invoke(this, new UsernameAcceptedEventArgs(_originalEmail, _currentUsername)); } catch { }
                    }
                }
                else if ((DateTime.UtcNow - at).TotalSeconds >= 1.5)
                {
                    if (takenError) RetryTaken();
                    else if ((DateTime.UtcNow - at).TotalSeconds > 6)
                        _pendingTakenCheck = null; // slow page; next tick retries the fill/click
                }
            }
            else if (step == "email" && clickedNext)
            {
                _pendingTakenCheck = (DateTime.UtcNow, currentEmail);
            }

            if (!string.IsNullOrEmpty(pageError) && !takenError)
                SetStatus(L.T("Bw_PageErrorFmt", pageError));
            else if (step != "unknown" && !recoverySkipped)
                SetStatus(L.T("Bw_FillStepFmt", StepNumber(step), TotalSteps(), StepText(step)));
        }
        catch
        {
            // Auto-fill must never break the browser window.
        }
        finally
        {
            _filling = false;
            // Human-like pacing (v0.13, Task 4): the fill timer ran on a
            // fixed 2.0 s cadence — perfectly regular ticks are a machine
            // tell. Re-roll the interval to 1.7–2.6 s after every tick
            // (the extension driver jitters the same way). The engine's
            // own 0.9–2.5 s pause before Next is unchanged.
            if (_fillTimer != null && !_fillDone)
            {
                try { _fillTimer.Interval = TimeSpan.FromMilliseconds(1700 + Random.Shared.Next(0, 900)); } catch { }
            }
        }
    }

    private int TotalSteps() => !string.IsNullOrEmpty(_fill?.FirstName) || !string.IsNullOrEmpty(_fill?.LastName) ? 6 : 2;

    private static int StepNumber(string step) => step switch
    {
        "email" => 1, "password" => 2, "name" => 3, "country" => 4, "dob" => 5, "recovery" => 6, _ => 1
    };

    private static string StepText(string step) => step switch
    {
        "email" => L.T("Bw_StepEmail"),
        "password" => L.T("Bw_StepPassword"),
        "name" => L.T("Bw_StepName"),
        "country" => L.T("Bw_StepCountry"),
        "dob" => L.T("Bw_StepDob"),
        "recovery" => L.T("Bw_StepRecovery"),
        _ => L.T("Bw_StepWaiting")
    };

    // Username variant for a taken name (v0.07 format — mirrors
    // fill-engine.js makeVariant exactly). Sequence (v0.15, Task 10):
    // attempts 1-3 PLAIN — firstname+lastname with digits only, no
    // dot/underscore/dash separator; attempts 4-8 DOTTED —
    // firstname.lastname + a fresh random 2-4 digit suffix every time
    // (e.g. emma.wilson47). Max 8 attempts; RetryTaken pauses after
    // that. The base is sanitized the same way (letters/digits only,
    // starts with a letter). The dot NEVER appears in the first fill
    // or the name picker (BuildUsername stays dot-free) — retry only.
    // When first/last names are missing the dotted form cannot be
    // built — attempts 4+ fall back to the plain form with fresh
    // digits rather than failing.
    private string MakeVariant(string baseName, int attempt, string? firstName = null, string? lastName = null)
    {
        var rnd = Random.Shared;
        if (attempt >= 4)
        {
            var dotted = DottedUsernameBase(firstName, lastName);
            if (!string.IsNullOrEmpty(dotted))
            {
                var n = rnd.Next(2, 5); // 2, 3 or 4 digits
                var dsuffix = new string(Enumerable.Repeat(0, n).Select(_ => (char)('0' + rnd.Next(0, 10))).ToArray());
                var dmax = Math.Max(1, 64 - dsuffix.Length);
                var d = dotted;
                if (d.Length > dmax)
                {
                    // Truncate the LAST part first so the dot + first name survive.
                    var dotAt = d.IndexOf('.');
                    var head = d[..(dotAt + 1)];
                    var tail = d[(dotAt + 1)..];
                    tail = tail[..Math.Max(1, dmax - head.Length)];
                    d = head + tail;
                }
                return d + dsuffix;
            }
        }
        string suffix = attempt switch
        {
            1 => rnd.Next(0, 100).ToString("D2"),
            2 => rnd.Next(100, 1000).ToString(),
            3 => rnd.Next(0, 100).ToString("D2"),
            4 => DateTime.Now.Year.ToString(),
            _ => rnd.Next(1000, 10000).ToString()
        };
        var clean = new string((baseName ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        if (string.IsNullOrEmpty(clean) || !char.IsLetter(clean[0])) clean = "user" + clean;
        // v0.09 (Task 6): the suffix is 2-4 digits, NEVER 5+. The base
        // may already end in digits (a previous variant, e.g.
        // "jenniferjohnson87") — strip them first, or "87" + "532"
        // becomes 5 trailing digits (the jenniferjohnson87532 bug).
        clean = clean.TrimEnd("0123456789".ToCharArray());
        if (string.IsNullOrEmpty(clean)) clean = "user";
        int maxBase = Math.Max(1, 64 - suffix.Length);
        var b = clean.Length > maxBase ? clean.Substring(0, maxBase) : clean;
        if (string.IsNullOrEmpty(b)) b = "user";
        return b + suffix;
    }

    // Dotted retry base (v0.15, Task 10 — mirrors fill-engine.js
    // dottedUsernameBase): "firstname.lastname", both parts
    // letters/digits only, lowercased. "" when either name is missing.
    private static string DottedUsernameBase(string? firstName, string? lastName)
    {
        var f = new string((firstName ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        var l = new string((lastName ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        if (string.IsNullOrEmpty(f) || string.IsNullOrEmpty(l)) return "";
        if (!char.IsLetter(f[0])) f = "user" + f;
        return f + "." + l;
    }

    private void RetryTaken()
    {
        _pendingTakenCheck = null;
        if (_takenAttempts >= 8)
        {
            PauseForManualUsername();
            return;
        }
        _takenAttempts++;
        var variant = MakeVariant(_baseUsername, _takenAttempts, _fill?.FirstName, _fill?.LastName);
        _currentUsername = variant;
        if (_fill != null) { _fill.Username = variant; _fill.Email = variant + "@outlook.com"; }
        // v0.12 (Shoaib 05:53 EST): the forced value is the BARE
        // username only (base + new digits) — NO @outlook.com, NO
        // .com. The domain was already set by the first FULL fill;
        // refilling the full address confuses the field/domain.
        // The driver clears the field when its value differs from
        // _forceEmail, and the engine fills the bare variant
        // (data.retryFill = _takenAttempts > 0).
        _forceEmail = variant;
        SetStatus(L.T("Bw_TakenFmt", variant, _takenAttempts));
    }

    // ---------- Fill engine (v0.07): the shared fill-engine.js ----------
    // The step logic lives in ONE place (extension/fill-engine.js) — the
    // extension content script loads the same file, so both hosts run the
    // EXACT same flow. This driver only injects the engine (once per
    // page) and calls its functions each tick. If the engine file is
    // missing (a dev run without the extension folder next to the exe),
    // the fill simply does not run — fields are left for the user and
    // nothing crashes.
    private static string? _fillEngineSource;

    private static string? LoadFillEngineSource()
    {
        if (_fillEngineSource != null) return _fillEngineSource;
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "extension", "fill-engine.js");
            if (!File.Exists(path)) return null;
            _fillEngineSource = File.ReadAllText(path);
            return _fillEngineSource;
        }
        catch { return null; }
    }

    private async Task<bool> EnsureFillEngineAsync()
    {
        var wv = CurrentWebView;
        if (wv?.CoreWebView2 == null) return false;
        try
        {
            string has = await wv.CoreWebView2.ExecuteScriptAsync("typeof window.OAMFillEngine");
            if ((JsonSerializer.Deserialize<string>(has) ?? "") == "object") return true;
        }
        catch { return false; }
        var src = LoadFillEngineSource();
        if (string.IsNullOrEmpty(src)) return false;
        try { await wv.CoreWebView2.ExecuteScriptAsync(src); return true; }
        catch { return false; }
    }

    // Thin per-tick driver: asks the engine for the step, fills it, and
    // auto-clicks Next when complete. Returns the same JSON shape the
    // old embedded script returned, so the C# state machine below is
    // unchanged (taken-retry, challenge pause, status text).
    private const string FillDriverScript = @"(function(){try{
var E=window.OAMFillEngine;var R={filled:[],clickedNext:false,step:'unknown',challenge:'',pageError:'',takenError:false,blocked:'',done:false,currentEmailValue:'',newEmailClicked:false,waiting:false,needRecoveryEmail:false,recoveryClicked:false,recoverySkipped:false,needRecoverySkipManual:false,waitingRecoverySkip:false,recoveryTyped:false,dobFailure:'',dobLog:'',writeFailure:'',setupClicked:false,setupStuck:false,needDob:false,dobTyped:'',noticeNoButton:false,noticeDiag:'',noticeClicked:false};
if(!E)return JSON.stringify(R);
var d=__FILL_JSON__;
var host=location.host.toLowerCase();
// v0.42 (Edge live): a post-creation overlay can sit on the inbox
// page too — ask the engine first (same Item B pattern as
// account.microsoft.com below); only a plain inbox is done.
if(host==='outlook.live.com'&&(location.pathname.indexOf('/mail')===0||location.pathname.indexOf('/owa')===0)){var _os=E.detectStep();if(_os!=='notice'&&_os!=='passkey'&&_os!=='staysignedin'){R.done=true;return JSON.stringify(R);}}
// v0.25 (Item 10): post-creation landing — after the notice /
// passkey / stay-signed-in steps the browser lands on the Microsoft
// account home page, NOT the inbox. That IS done (the account
// exists); without this FillFinished never fires (no auto-save,
// no 2FA queue) and the window just sits there. Only '/' —
// /security and /proofs/* are wizard pages, never done.
// v0.41 (Item B): the notice / passkey / stay-signed-in pages live
// on '/' too — the old short-circuit reported done here WITHOUT
// asking the engine, so the notice OK was never clicked. Ask the
// engine first: a post-creation step falls through to the normal
// flow below (its branch clicks OK/Cancel/No); only a plain home
// page (any other step) is done.
if(host==='account.microsoft.com'&&location.pathname==='/'){var _ps=E.detectStep();if(_ps!=='notice'&&_ps!=='passkey'&&_ps!=='staysignedin'){R.done=true;return JSON.stringify(R);}}
// v0.51 (Item 1): the post-creation step FIRST — before the
// challenge check below (a challenge marker must never shadow the
// notice) and before the watch-mode return (a paused driver must
// still click OK — v0.50 live: the notice sat unclicked while the
// driver was paused, with no log at all). fillStep clicks the
// button and reports waiting=true; no button => noticeNoButton +
// noticeDiag, same as the old path below.
var _pc=E.detectStep();
if(_pc==='notice'||_pc==='passkey'||_pc==='staysignedin'){var _nr=E.fillStep(_pc,d);R.step=_pc;R.noticeClicked=!!_nr.waiting;R.waiting=!!_nr.waiting;R.noticeNoButton=!!_nr.noticeNoButton;R.noticeDiag=_nr.noticeDiag||'';return JSON.stringify(R);}
var ch=E.challengePresent();if(ch){R.challenge=ch;return JSON.stringify(R);}
// v0.08: Microsoft refused the signup — report it and stop filling.
var bl=E.findBlockError();if(bl){R.blocked=bl;return JSON.stringify(R);}
var step=E.detectStep();R.step=step;
if(step==='done'){R.done=true;return JSON.stringify(R);}
// v0.21 (Item 2): browser startup-setup screen — the engine clicks
// the browser's own Continue/Skip (max 3); report the outcome and
// keep polling so the signup page fills as soon as it appears. This
// runs before the watch-mode return: a setup page is never a
// Microsoft challenge, so it is handled in every state.
if(step==='setup'){var sr=E.fillStep(step,d);R.setupClicked=!!sr.setupClicked;R.setupStuck=!!sr.setupStuck;R.waiting=!!sr.waiting;return JSON.stringify(R);}
if(step==='unknown'||step==='loading')return JSON.stringify(R);
var em=E.findEmail();if(em)R.currentEmailValue=em.value||'';
// v0.09 WATCH MODE: paused for a challenge / missing recovery email —
// report only, never fill. C# resumes by itself when the challenge
// disappears or the user types the recovery email on the page.
if(d.watch){if(step==='recovery'){var rf=E.findRecoveryEmailField();R.needRecoveryEmail=(!rf||!rf.value)&&!d.recoveryEmail;R.waitingRecoverySkip=!!d.skipRecovery;R.recoveryTyped=!!(rf&&rf.value);}return JSON.stringify(R);}
// Taken-retry variant: C# sets d.forceEmail (bare username on retry,
// v0.12 — NO @outlook.com) — clear the old username first (the engine
// never clobbers a filled field on its own), then the engine fills the
// variant (d.retryFill picks the bare value + leaves the domain alone).
if(step==='email'&&d.forceEmail&&em&&em.value&&em.value!==d.forceEmail){E.setNativeValue(em,'');}
var res=E.fillStep(step,d);
R.newEmailClicked=!!res.newEmailClicked;R.waiting=!!res.waiting;R.needRecoveryEmail=!!res.needRecoveryEmail;R.recoveryClicked=!!res.recoveryClicked;R.recoverySkipped=!!res.recoverySkipped;R.needRecoverySkipManual=!!res.needRecoverySkipManual;R.filled=res.fields||[];R.dobFailure=res.dobFailure||'';R.dobLog=res.dobLog||'';R.writeFailure=res.writeFailure||'';R.needDob=!!res.needDob;R.dobTyped=res.dobTyped||'';R.noticeNoButton=!!res.noticeNoButton;R.noticeDiag=res.noticeDiag||'';
if(res.newEmailClicked||res.waiting)return JSON.stringify(R);
if(res.needRecoveryEmail)return JSON.stringify(R);
if(res.needRecoverySkipManual)return JSON.stringify(R);
if(res.needDob)return JSON.stringify(R);
if(res.noticeNoButton)return JSON.stringify(R);
if(step==='email'&&em){var tk=E.findTakenError(em);if(tk){R.takenError=true;R.pageError=tk.substring(0,120);}}
if(!R.pageError){try{var al=document.querySelectorAll('[role=""alert""],[aria-live=""assertive""]');for(var i=0;i<al.length;i++){var t=(al[i].innerText||'').trim();if(t){R.pageError=t.substring(0,120);break;}}}catch(e){}}
if(res.filled&&E.allStepFieldsFilled(step,d)){R.clickedNext=E.clickNext();}
return JSON.stringify(R);
}catch(e){return JSON.stringify({filled:[],clickedNext:false,step:'unknown',challenge:'',pageError:'',takenError:false,blocked:'',done:false,currentEmailValue:'',newEmailClicked:false,waiting:false,needDob:false,dobTyped:'',noticeNoButton:false,noticeDiag:'',error:String((e&&e.message)||e)});}})()";

    // v0.16 (Task 5): thin per-tick driver for the two-step-
    // verification wizard — one call to E.twoFactorStep(), nothing
    // else. C# decides what the result means (save the key, generate
    // the code, pause for the user, finish).
    private const string TwoFactorDriverScript = @"(function(){try{
var E=window.OAMFillEngine;var R={step:'unknown',key:'',recoveryCode:'',needIdentity:false,needSignIn:false,needOther:false,needCode:false,codeInputMissing:false,keyUnreadable:false,keyDiag:'',noAdvanceButton:false,diag:'',diagRepeat:false,noticeDiag:'',settling:false,done:false,waiting:false,action:''};
if(!E)return JSON.stringify(R);
// v0.51 (Item 1): the post-creation notice / passkey /
// stay-signed-in interstitial can sit between creation-finish and
// the wizard — click it here (the creation driver is already
// finished), else the wizard stalls on 'unknown' with no log at all
// (v0.50 live: the 3-minute silent gap). Only the three
// post-creation steps are intercepted; a wizard page reports
// 'unknown' from detectStep and falls through untouched.
var _ps=E.detectStep();
if(_ps==='notice'||_ps==='passkey'||_ps==='staysignedin'){try{E.fillStep(_ps,{});}catch(e){}R.step=_ps;R.waiting=true;R.action='postcreation';try{R.noticeDiag=E.noticeDiagText?E.noticeDiagText():'';}catch(e2){}return JSON.stringify(R);}
var o=E.twoFactorStep();R.step=o.step||'unknown';R.key=o.key||'';R.recoveryCode=o.recoveryCode||'';R.needIdentity=!!o.needIdentity;R.needSignIn=!!o.needSignIn;R.needOther=!!o.needOther;R.needCode=!!o.needCode;R.codeInputMissing=!!o.codeInputMissing;R.keyUnreadable=!!o.keyUnreadable;R.keyDiag=o.keyDiag||'';R.noAdvanceButton=!!o.noAdvanceButton;R.diag=o.diag||'';R.diagRepeat=!!o.diagRepeat;R.settling=!!o.settling;R.done=!!o.done;R.waiting=!!o.waiting;R.action=o.action||'';
return JSON.stringify(R);
}catch(e){return JSON.stringify({step:'unknown',key:'',recoveryCode:'',needIdentity:false,needSignIn:false,needOther:false,needCode:false,codeInputMissing:false,keyUnreadable:false,keyDiag:'',noAdvanceButton:false,diag:'',diagRepeat:false,noticeDiag:'',settling:false,done:false,waiting:false,action:'',error:String((e&&e.message)||e)});}})()";

    private async void BackButton_Click(object s, RoutedEventArgs e)
    {
        var wv = CurrentWebView;
        if (wv == null) return;
        if (!await EnsureBrowserReadyAsync(wv)) return;
        wv.GoBack();
    }
    private async void ForwardButton_Click(object s, RoutedEventArgs e)
    {
        var wv = CurrentWebView;
        if (wv == null) return;
        if (!await EnsureBrowserReadyAsync(wv)) return;
        wv.GoForward();
    }
    private async void RefreshButton_Click(object s, RoutedEventArgs e)
    {
        // Task 8 (was line 662): Refresh crashed with
        // InvalidOperationException when CoreWebView2 was not initialized
        // yet — the window had just opened and init was still async, or
        // init had failed (Task 7's proxy config could cause that). Now it
        // initializes first, and shows the real reason instead of crashing
        // when init fails.
        var wv = CurrentWebView;
        if (wv == null) return;
        if (!await EnsureBrowserReadyAsync(wv)) return;
        wv.Reload();
    }
    private void HomeButton_Click(object s, RoutedEventArgs e) => Navigate("https://outlook.live.com/mail/0/inbox");
    private void NewTabButton_Click(object s, RoutedEventArgs e) => AddTab("https://outlook.live.com/mail/0/inbox");
    private void AddressBox_KeyDown(object s, KeyEventArgs e) { if (e.Key == Key.Enter) Navigate(AddressBox.Text); }
    private void FillPauseBtn_Click(object s, RoutedEventArgs e)
    {
        if (_fill == null) return;
        if (_fillPaused || _challengePaused) ResumeAutoFill();
        else PauseAutoFill();
    }
    private void FillResumeBtn_Click(object s, RoutedEventArgs e) => ResumeAutoFill();
}
