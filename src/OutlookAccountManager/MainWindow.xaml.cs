using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Navigation;
using System.Windows.Threading;
using OutlookAccountManager.Models;
using OutlookAccountManager.Services;
using OutlookAccountManager.Views;

namespace OutlookAccountManager;

public partial class MainWindow : Window
{
    private readonly DatabaseService _db = new();
    private readonly SettingsService _settings = new();
    private readonly LogService _logs;
    private readonly BrowserService _browsers = new();
    private readonly WindowTilingService _tiling = new();
    private readonly ResourceMonitorService _resources = new();
    private readonly VerificationService _verification = new();
    private readonly UpdateService _updates = new();
    private readonly DispatcherTimer _updateTimer = new();
    // v0.10 (Task 1): versions whose update FAILED in this session are
    // never re-prompted until the app restarts — the user already saw
    // the failure once, the popup must not nag them again and again.
    private static readonly HashSet<string> _failedUpdateVersions = new(StringComparer.OrdinalIgnoreCase);
    private bool _updateCheckRunning;
    private DateTime? _lastExportAt;
    private readonly ObservableCollection<Account> _accounts = new();
    private readonly List<Process> _browserProcesses = new();
    private readonly List<BrowserWindow> _builtInWindows = new();
    // v0.16 (Task 8): built-in windows closed BY the Edge fallback
    // itself (the blocked window is shut once the Edge attempt is
    // running). Their Closed hook must NOT run OnBulkWindowClosed —
    // that would mark the entry Failed while its Edge retry is still
    // Creating. Membership is removed by the hook itself.
    private readonly HashSet<BrowserWindow> _bulkFallbackClosing = new();
    // v0.14 (Task 2): live CDP sessions (external browsers driven
    // directly over their debugging port). Stopped on app close.
    private readonly List<CdpBrowserService> _cdpSessions = new();
    // v0.17 (Task 3): the Firefox CDP -> Extension fallback dialog
    // shows ONCE per session — every later Firefox CDP failure in
    // the same run is logged only, never nagged again. The log line
    // is written every time (the guard is around the dialog, not
    // the log).
    private bool _firefoxCdpFallbackShown;
    private readonly DispatcherTimer _resourceTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    // v0.20 (license system, FORAN LOCK): no tab/function works until
    // a key activates. _licenseActivated flips true only after a
    // successful online validate or a fresh (< 7 day) cached activation
    // while offline. Heartbeat every 5 min + a final beat on close.
    private readonly LicenseService _license = new();
    private bool _licenseActivated;
    private readonly DispatcherTimer _heartbeatTimer = new() { Interval = TimeSpan.FromMinutes(5) };
    private DateTime _lastHeartbeatUtc = DateTime.UtcNow;
    private int? _editingId;
    private double _lastCpuShown = -1, _lastRamShown = -1;
    private string _lastWarning = "\u0001";

    // Startup problems are collected, not fatal: one failing section must
    // never kill the whole app. The user sees a warning listing what did
    // not load, and the full cause goes to crash.log.
    private readonly List<string> _startupProblems = new();
    // v0.55 (Item 3): startup phase timings (ms), logged as ONE
    // summary line in the Logs page so a slow open on his PC shows
    // exactly which phase eats the time (before this, only >2 s
    // steps reached startup.log and nothing reached the Logs).
    private readonly List<string> _startupTimings = new();
    private readonly Stopwatch _startupClock = Stopwatch.StartNew();

    public MainWindow()
    {
        InitializeComponent();
        // v0.55 (Item 3): XAML load + field initialisers (SQLite /
        // settings open) — the first timed phase.
        _startupTimings.Add($"InitializeComponent={_startupClock.ElapsedMilliseconds}ms");
        // v0.21 (Item 4): the license client follows the app's IP Mode
        // (proxy) setting — the activation call goes through the same
        // proxy the browsers use, instead of always going direct
        // (UseProxy = false said "No internet" on a connected machine
        // whose traffic goes through a proxy).
        _license.SettingsProvider = () => _settings.Current;
        _logs = new LogService(_db);
        // v0.55 (Item 3): the log-history DB read is DEFERRED past
        // first paint (MainWindow_Loaded_DeferredStartup) — the
        // window must show before SQLite history is read. Entries
        // written during startup are in the DB, so the deferred
        // load still shows them, in order.
        // v0.44 (Item 3): About row shows just the version ("v0.43") like the mockup — the title above already names the tool.
        AboutVersionText.Text = AppVersion.Display;
        SafeStartupStep("LoadAccounts", LoadAccounts);
        // v0.29 (Item 1): RefreshBrowsers runs BEFORE
        // LoadSettingsIntoUi — the browser combos are filled from
        // detection first, so the saved DefaultBrowser loop finds its
        // item (the combos carry no fixed XAML items anymore).
        SafeStartupStep("RefreshBrowsers", RefreshBrowsers);
        SafeStartupStep("LoadSettingsIntoUi", LoadSettingsIntoUi);
        SafeStartupStep("ExportFolder", () =>
        {
            ExportFolderBox.Text = _settings.Current.ExportFolder;
            SetExportFolder.Text = _settings.Current.ExportFolder;
        });
        SafeStartupStep("BindLogLists", () =>
        {
            // v0.29 (Item 10): the Logs list filters IN PLACE via its
            // own view (same pattern as the account grids, Item 6) —
            // ApplyLogFilter refreshes the view instead of replacing
            // ItemsSource. DashLogsList stays bound to the raw entries
            // (unfiltered live feed).
            _logsView = new CollectionViewSource { Source = _logs.Entries }.View;
            _logsView.Filter = LogFilter;
            LogsList.ItemsSource = _logsView;
            DashLogsList.ItemsSource = _logs.Entries;
            BulkQueueList.ItemsSource = _bulkQueue;
            DashExportFolder.Text = _settings.Current.ExportFolder;
            // v0.18 (Item 4): new log rows auto-follow to the newest entry.
            // v0.29 (Item 8): the follow is suppressed for the single
            // "Log history cleared" entry (the flag is set in
            // ClearLogsBtn_Click and cleared here when its Add
            // arrives — a Reset from the clear itself must not eat it).
            _logs.Entries.CollectionChanged += (_, e) => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add && _suppressLogFollowOnce)
                {
                    _suppressLogFollowOnce = false;
                    return;
                }
                ScrollLogListToNewest(DashLogsList, always: true);
                ScrollLogListToNewest(LogsList, always: false);
            }));
            // The history was loaded before binding, so scroll to the
            // newest once the lists are laid out.
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
            {
                ScrollLogListToNewest(DashLogsList, always: true);
                ScrollLogListToNewest(LogsList, always: true);
            }));
        });
        SafeStartupStep("BulkNotes", () => { UpdateBulkCount(); UpdateBulkLowResNote(); });
        SafeStartupStep("BindAccountGrids", BindAccountGrids);
        SafeStartupStep("BrowserOptions", () => LoadBrowserOptions());
        // v0.08 (Task 4a/4d): creation defaults to the recommended
        // installed browser, and the Free-IP warning reflects the
        // current IP mode choice.
        SafeStartupStep("RecommendedBrowser", () => { ApplyRecommendedCreateBrowser(); UpdateFreeIpWarnings(); });
        _resourceTimer.Tick += (_, _) =>
        {
            try { RefreshResources(); }
            catch (Exception ex) { CrashLog.Write("Resource timer tick", ex); }
            // Extension accepted-username: the content script writes it when
            // a taken username is retried with a free variant.
            try { PollAcceptedUsername(); }
            catch (Exception ex) { CrashLog.Write("Accepted-username poll", ex); }
            // Extension blocked-creation (v0.08): Microsoft refused the
            // signup in an installed browser — record the outcome.
            try { PollBlockedCreation(); }
            catch (Exception ex) { CrashLog.Write("Blocked-creation poll", ex); }
            // Extension completed-creation (v0.14): the fill finished in
            // an installed browser — auto-save the account into the
            // Manager (external browsers have no FillFinished event).
            try { PollCompletedCreation(); }
            catch (Exception ex) { CrashLog.Write("Completed-creation poll", ex); }
            // Extension challenge marker (v0.16 Task 3, F5): the content
            // script pauses for a challenge in an installed browser —
            // without this the pill never leaves Ready on the Extension
            // fill method (there is no FillChallenge event there).
            try { PollChallenge(); }
            catch (Exception ex) { CrashLog.Write("Challenge poll", ex); }
            // Extension DOB failure (v0.17 Task 1, reworded v0.50):
            // the DOB page has a problem in an installed browser — the
            // marker carries the engine's reason, so the log says WHY
            // instead of leaving a silently unfilled DOB. NOT terminal:
            // the user fills the DOB by hand on the page and the flow
            // resumes, so no entry is failed here.
            try { PollDobFailed(); }
            catch (Exception ex) { CrashLog.Write("DOB-failed poll", ex); }
            // Extension typed DOB (v0.50 Item 10 — MANUAL DOB): the user
            // typed the DOB on the page in an installed browser — the
            // marker carries it, so the queue row takes the typed DOB.
            try { PollDobTyped(); }
            catch (Exception ex) { CrashLog.Write("DOB-typed poll", ex); }
            // Extension 2FA markers (v0.25 Item 10, extension path):
            // the wizard in an installed browser reports its key /
            // recovery code / done (and asks for TOTP codes) through
            // marker files — the app polls them here and falls back
            // to a fresh built-in window after 120 s of silence.
            try { PollTwoFactorMarkers(); }
            catch (Exception ex) { CrashLog.Write("Two-factor poll", ex); }
            // Extension live version (v0.18 Item 2): the extension
            // identifies itself ("hello" -> extension-version.json)
            // on every connect — the Browser Options page shows the
            // version actually running in the browser, so a stale
            // .xpi is visible instead of silent.
            try { PollExtensionVersion(); }
            catch (Exception ex) { CrashLog.Write("Extension-version poll", ex); }
            // Extension heartbeat (v0.40 routing watchdog): the
            // fillStatus liveness signal (fill-status.json) — the
            // app's only proof the extension is alive in the
            // browser for a given account.
            try { PollExtensionHeartbeat(); }
            catch (Exception ex) { CrashLog.Write("Extension-heartbeat poll", ex); }
            // Extension watchdog (v0.40): an Extension-method launch
            // with no marker activity at all for 45 s means the
            // extension is not installed in that browser profile —
            // fail LOUDLY instead of stalling silently.
            try { PollExtensionWatchdog(); }
            catch (Exception ex) { CrashLog.Write("Extension-watchdog poll", ex); }
        };
        _resourceTimer.Start();
        // v0.14 (Task 2): stop any live CDP sessions when the app
        // closes, so no debugging-port browser is left running behind.
        Closed += async (_, _) =>
        {
            foreach (var s in _cdpSessions.ToList())
            {
                try { await s.StopAsync(); } catch { }
            }
            // v0.20: final usage heartbeat (best-effort, max 3 s — the
            // close must never hang on a slow network).
            try
            {
                var secs = (int)(DateTime.UtcNow - _lastHeartbeatUtc).TotalSeconds;
                await Task.WhenAny(SendHeartbeatAsync(Math.Max(0, secs)), Task.Delay(3000));
            }
            catch { }
        };
        // v0.20 (license, FORAN LOCK): validate once the window is
        // loaded — before the user can touch any tab. Loaded (not the
        // constructor): the activation dialog needs a visible owner.
        Loaded += MainWindow_Loaded_License;
        // v0.55 (Item 3): RefreshResources (PerformanceCounter first
        // call is notoriously slow) is deferred past first paint —
        // the 2 s resource timer covers it from then on.
        // v0.52 (Item 5): the running version AND the exe path, on
        // every launch — the v0.51 live report could not tell whether
        // the user was even running v0.51 (no version anywhere in the
        // Logs; the 1-hour update throttle can hide a fresh release).
        // The next screenshot proves the build AND the location.
        SafeStartupStep("StartupLog", () => _logs.Log("Application Started", L.T("Log_StartedFmt", AppVersion.Display, Environment.ProcessPath ?? AppContext.BaseDirectory)));
        // v0.55 (Item 3): PruneLogs (SQLite DELETE) deferred too.
        SafeStartupStep("ShowPage", () =>
        {
            // "Last open tab" startup behaviour: reopen the tab the user
            // was on; otherwise the Dashboard. (v0.32: the stored value
            // is the Tag "LastTab" now; the old hardcoded Roman Urdu
            // string still maps, for installs saved before 0.32.)
            var start = StartupIsLastTab(_settings.Current.StartupBehaviour)
                && !string.IsNullOrEmpty(_settings.Current.LastOpenTab)
                ? _settings.Current.LastOpenTab : "Dashboard";
            ShowPage(start);
        });
        // Auto-update (v0.29, Item 2): polite check on EVERY startup
        // (never throttled) + every hour while the app runs, so a
        // release that lands mid-session pops within ~1h. One check
        // an hour is far inside GitHub's 60/hr unauthenticated quota.
        _updateTimer.Tick += async (_, _) => await CheckForUpdatesAsync(false);
        ApplyUpdateTimerInterval();
        _updateTimer.Start();
        if (_settings.Current.CheckForUpdatesOnStartup) _ = CheckForUpdatesAsync(false, startup: true);
        // XAML is fully loaded now: events may run. Populate the grids once
        // (LoadAccounts' ApplyFilter returned early while _initialized was false).
        _initialized = true;
        SafeStartupStep("ApplyFilter", () => { ApplyFilter(); ApplyLogFilter(); RefreshExportPreview(); });
        // v0.55 (Item 3): deferred startup work runs at Background
        // priority after Loaded (first paint + license gate first):
        // log history, resource counters, log prune, recent-exports
        // folder scan. None of it is needed for the first frame.
        Loaded += MainWindow_Loaded_DeferredStartup;
        // v0.50 (Item 10 — MANUAL DOB): the startup auto-pick is
        // DELETED — the DOB fields start empty and the user picks /
        // types the DOB himself (form or page). The dice buttons still
        // regenerate a random 18+ date on demand (RandomDob18Plus).
        // v0.55 (Item 3): one timing line per launch in the Logs —
        // his next screenshot shows where the open time goes.
        try { _logs.Log("Application Started", L.T("Log_StartupTimingFmt", string.Join(", ", _startupTimings), _startupClock.ElapsedMilliseconds)); } catch { }
        if (_startupProblems.Count > 0)
        {
            var msg = L.T("Msg_StartupProblems", string.Join("\n- ", _startupProblems), CrashLog.LogPath);
            try { _logs.Log("Error Occurred", "Startup problems: " + string.Join("; ", _startupProblems)); } catch { }
            DialogService.Show(msg, L.T("Title_StartupWarning"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ---------- License (v0.20, FORAN LOCK) ----------
    // On launch: online validate first. No stored key, or a revoked /
    // expired / unbound key, opens the activation window and NOTHING
    // else works until a key activates (ShowPage + NavBuiltin re-check
    // the same flag). Offline the cached activation is trusted only
    // while it is fresh (< 7 days — LicenseService.OfflineGrace).
    // Closing the activation window without a key shuts the app down:
    // Shoaib gives keys manually, there is no grace period.
    private async void MainWindow_Loaded_License(object? sender, RoutedEventArgs e)
    {
        Loaded -= MainWindow_Loaded_License;
        // v0.55 (Item 3): license validation is async — the window is
        // already visible (tabs locked by the ShowPage guard) while
        // it runs; the tool unlocks only after validate succeeds and
        // a network timeout leaves the lock in place (NO-GRACE rule
        // unchanged). Timed into the Logs like every startup phase.
        var sw = Stopwatch.StartNew();
        await EnsureLicensedAsync();
        sw.Stop();
        try { _logs.Log("Application Started", L.T("Log_StartupTimingFmt", $"LicenseValidate={sw.ElapsedMilliseconds}ms", sw.ElapsedMilliseconds)); } catch { }
        LogInputRenderCheck();
    }

    // v0.55 (Item 3): work the first frame does not need, run once
    // at Background priority after Loaded — the window paints (and
    // the license gate runs) before any of it. Each step keeps its
    // SafeStartupStep guard + timing; a second summary line names
    // the deferred phases so the split is visible in the Logs.
    private void MainWindow_Loaded_DeferredStartup(object? sender, RoutedEventArgs e)
    {
        Loaded -= MainWindow_Loaded_DeferredStartup;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            var before = _startupTimings.Count;
            SafeStartupStep("Log history (deferred)", () => _logs.LoadRecent(_settings.Current.LogRetentionDays));
            SafeStartupStep("RefreshResources (deferred)", RefreshResources);
            SafeStartupStep("PruneLogs (deferred)", () => _db.PruneLogs(_settings.Current.LogRetentionDays));
            SafeStartupStep("RecentExports (deferred)", RefreshRecentExports);
            try { _logs.Log("Application Started", L.T("Log_StartupTimingFmt", string.Join(", ", _startupTimings.Skip(before)), _startupClock.ElapsedMilliseconds)); } catch { }
        }));
    }

    // v0.45 (item 1 — invisible typed text, live v0.44): the palette/style
    // chain is provably dark-on-white in every theme, yet his live screen
    // showed no glyphs at all — and the v0.44 audit measured palette values
    // only, so it passed while the screen failed. This logs the COMPUTED
    // values of the Add Account inputs at startup, so the next live test
    // produces proof: if the log says dark-on-white but the screen shows
    // nothing, the cause is the renderer/font on that PC (or a stale exe),
    // not the app's values. Diagnostic only — never breaks startup.
    private void LogInputRenderCheck()
    {
        try
        {
            string BrushHex(System.Windows.Media.Brush? b)
                => b is System.Windows.Media.SolidColorBrush s
                    ? $"#{s.Color.R:X2}{s.Color.G:X2}{s.Color.B:X2}" : (b?.ToString() ?? "?");
            _logs.Log("InputRender",
                $"theme={ThemeService.Current} " +
                $"AddClientName fg={BrushHex(AddClientName.Foreground)} bg={BrushHex(AddClientName.Background)} font={AddClientName.FontFamily.Source} fontSize={AddClientName.FontSize} caret={BrushHex(AddClientName.CaretBrush)} | " +
                $"AddEmail fg={BrushHex(AddEmail.Foreground)} bg={BrushHex(AddEmail.Background)} font={AddEmail.FontFamily.Source} fontSize={AddEmail.FontSize} | " +
                $"AddPassword fg={BrushHex(AddPassword.Foreground)} bg={BrushHex(AddPassword.Background)} font={AddPassword.FontFamily.Source} fontSize={AddPassword.FontSize} caret={BrushHex(AddPassword.CaretBrush)} | " +
                $"CrUsername fontSize={CrUsername.FontSize} | DashCrUsername fontSize={DashCrUsername.FontSize}");
        }
        catch { /* diagnostic only */ }
    }

    // v0.46 (item 1): runtime GEOMETRY proof. The v0.45 log carried colours
    // + FontFamily only, so a live failure could not say whether the host
    // was laid out tiny (template/layout) or the glyphs failed (rendering).
    // Called (via Dispatcher, Loaded priority) when the Dashboard and the
    // CreateAccount page are shown, so layout has run: hostH 18-20 means
    // the host is laid out fine and the glyphs are the problem; hostH ~2
    // means the host itself is laid out tiny. Diagnostic only.
    private void LogFieldGeometry(string page, System.Windows.Controls.TextBox box, string label)
    {
        try
        {
            var host = box.Template.FindName("PART_ContentHost", box) as System.Windows.Controls.ScrollViewer;
            _logs.Log("InputRender",
                $"{page} {label} fontSize={box.FontSize} hostH={(host == null ? -1 : host.ActualHeight):0.#} hostW={(host == null ? -1 : host.ActualWidth):0.#} boxH={box.ActualHeight:0.#}");
        }
        catch { /* diagnostic only */ }
    }

    private async Task<bool> EnsureLicensedAsync()
    {
        if (_licenseActivated) return true;
        var check = await _license.ValidateAsync();
        if (check.Activated)
        {
            _licenseActivated = true;
            if (check.Offline)
            {
                try { _logs.Log("License", "Offline — saved activation use ho rahi hai (last online check < 7 days ago)."); } catch { }
            }
            RefreshLicenseStatus();
            StartHeartbeatTimer();
            // v0.27 (Item 5): existing user — the VPN tip on the
            // FIRST launch of the day only (same-day relaunch stays
            // quiet; the stamp lives in settings).
            MaybeShowDailyVpnTip();
            // v0.55 (Item 1): one-time 2FA mode pop-up (first launch
            // after the update only — the flag persists in settings).
            MaybeShowTwoFactorModeTip();
            return true;
        }
        // v0.21 (Item 4): the REAL failure reason in the log too
        // (same text the activation window shows) — "not_activated"
        // is a first run, not a failure, so it is not logged.
        // v0.22: + the sanitized detail and, when every route failed,
        // the firewall hint (browser reaches Supabase but no app
        // route does = Firewall/antivirus likely blocking the app).
        if (check.Reason != "not_activated")
        {
            try
            {
                var logText = "License check failed (" + check.Reason + "): " + L.T(LicenseService.ReasonI18nKey(check.Reason), 0, 0);
                if (!string.IsNullOrEmpty(check.Detail)) logText += " — " + check.Detail;
                if (_license.LastAllRoutesFailed) logText += " — " + L.T("Lic_FirewallHint");
                _logs.Log("License", logText);
            }
            catch { }
        }
        var dlg = new Views.ActivationWindow(_license, check.Reason);
        dlg.Owner = this;
        var ok = dlg.ShowDialog() == true && dlg.IsActivated;
        if (!ok)
        {
            System.Windows.Application.Current.Shutdown();
            return false;
        }
        _licenseActivated = true;
        RefreshLicenseStatus();
        StartHeartbeatTimer();
        // v0.27 (Item 5): new user — the key JUST activated, so the
        // VPN tip shows once right now (and stamps today, so a
        // same-day relaunch does not repeat it).
        ShowVpnTipAfterActivation();
        // v0.55 (Item 1): one-time 2FA mode pop-up (see above).
        MaybeShowTwoFactorModeTip();
        return true;
    }

    private void RefreshLicenseStatus()
    {
        try
        {
            var stored = _license.ReadStored();
            if (stored == null)
            {
                LicenseStatusText.Text = L.T("Lic_StatusInactive");
                // v0.44 (Item 3): mockup .v.ok is green only when active — "Not activated" reads amber instead.
                if (TryFindResource("AmberBrush") is System.Windows.Media.Brush amber)
                    LicenseStatusText.Foreground = amber;
            }
            else
            {
                LicenseStatusText.Text = L.T("Lic_StatusActive", stored.DevicesUsed, stored.DeviceLimit);
                LicenseStatusText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "SuccessDarkBrush");
            }
            // v0.50 (Item 3): Deactivate is only meaningful while a key
            // is active — disabled when nothing is stored.
            if (LicenseDeactivateKeyBtn != null) LicenseDeactivateKeyBtn.IsEnabled = stored != null;
            RefreshSidebarLicense(stored);
        }
        catch
        {
            LicenseStatusText.Text = L.T("Lic_StatusInactive");
            if (TryFindResource("AmberBrush") is System.Windows.Media.Brush amber2)
                LicenseStatusText.Foreground = amber2;
            if (LicenseDeactivateKeyBtn != null) LicenseDeactivateKeyBtn.IsEnabled = false;
            RefreshSidebarLicense(null);
        }
    }

    // v0.32: the sidebar license card (HTML mockup) mirrors the About
    // license status live — bare "Active" when keyed (green, the XAML
    // default), "Not activated" when unkeyed (amber), device = machine
    // name always, used-of-limit only when a key exists (no key -> the
    // count row collapses, never a "—" placeholder).
    private void RefreshSidebarLicense(LicenseService.StoredActivation? stored)
    {
        if (SideLicenseStatus == null || SideDeviceName == null || SideLicenseCount == null) return;
        SideDeviceName.Text = LicenseService.DeviceName();
        // v0.44 (Item 3): the About Device row shows the same machine name as the sidebar license card.
        if (AboutDeviceText != null) AboutDeviceText.Text = LicenseService.DeviceName();
        if (stored == null)
        {
            SideLicenseStatus.Text = L.T("Lic_StatusInactive");
            if (TryFindResource("AmberBrush") is System.Windows.Media.Brush amber)
                SideLicenseStatus.Foreground = amber;
            SideLicenseCount.Visibility = Visibility.Collapsed;
        }
        else
        {
            SideLicenseStatus.Text = L.T("Bulk_Active");
            // v0.33: explicit light-green #4ADE80 (HTML .license-card
            // .ok, font-weight 800) — never ClearValue back to a theme
            // brush; a theme brush or ClearValue chain must never dull it.
            SideLicenseStatus.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x4A, 0xDE, 0x80));
            SideLicenseCount.Text = L.T("Side_LicenseCountFmt", stored.DevicesUsed, stored.DeviceLimit);
            SideLicenseCount.Visibility = Visibility.Visible;
        }
    }

    // Change key (Settings > About): re-opens the activation window;
    // a successful new key replaces the stored one (ActivateAsync
    // overwrites the Credential Manager entry).
    private void LicenseChangeKeyBtn_Click(object sender, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        var dlg = new Views.ActivationWindow(_license, "");
        dlg.Owner = this;
        if (dlg.ShowDialog() == true && dlg.IsActivated) RefreshLicenseStatus();
    }

    // v0.50 (Item 3 — key deactivation, his 12:02 EST order): the user
    // deactivates BEFORE reinstalling Windows — otherwise the old
    // hardware id stays bound and re-activation fails with
    // "limit_reached". Confirm first; the service wipes the local
    // cached activation ONLY after the server confirms the delete.
    // Server unreachable / RPC missing (migration 3 never run) → loud
    // message, everything stays as-is. On success the app is unlicensed
    // again, so the activation window opens (FORAN LOCK).
    private async void LicenseDeactivateKeyBtn_Click(object sender, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        var stored = _license.ReadStored();
        if (stored == null || string.IsNullOrWhiteSpace(stored.Key))
        {
            DialogService.ShowInfo(L.T("Lic_DeactivateNoKey"), L.T("Lic_DeactivateTitle"));
            return;
        }
        if (!DialogService.Confirm(L.T("Lic_DeactivateConfirm"), L.T("Lic_DeactivateTitle"))) return;
        var result = await _license.DeactivateAsync();
        if (result.Ok)
        {
            _licenseActivated = false;
            RefreshLicenseStatus();
            try { _logs.Log("License", L.T("Lic_DeactivateDone")); } catch { }
            DialogService.ShowInfo(L.T("Lic_DeactivateDone"), L.T("Lic_DeactivateTitle"));
            _ = EnsureLicensedAsync();
            return;
        }
        var failText = result.Reason == "not_bound"
            ? L.T("Lic_DeactivateNotBound")
            : L.T("Lic_DeactivateFailed") + " — " + L.T(LicenseService.ReasonI18nKey(result.Reason));
        if (!string.IsNullOrEmpty(result.Detail)) failText += " — " + result.Detail;
        try { _logs.Log("License", "Deactivate failed (" + result.Reason + "): " + result.Detail); } catch { }
        DialogService.ShowError(failText, L.T("Lic_DeactivateTitle"));
    }

    // v0.36 credit link, v0.55 renamed "Developed by Meta Box Elevate"
    // (Settings → About + sidebar card) — opens the credit link
    // (https://share.google/W6NwtHOGuRd02Ed1H) in the default browser.
    private void DeveloperLink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); } catch { }
        e.Handled = true;
    }

    private void StartHeartbeatTimer()
    {
        _lastHeartbeatUtc = DateTime.UtcNow;
        _heartbeatTimer.Tick += async (_, _) => { await SendHeartbeatAsync(); };
        _heartbeatTimer.Start();
    }

    private async Task SendHeartbeatAsync() => await SendHeartbeatAsync(-1);

    // seconds < 0: since the last beat (the 5-minute timer path).
    // seconds >= 0: explicit value (the on-close final beat).
    private async Task SendHeartbeatAsync(int seconds)
    {
        try
        {
            var now = DateTime.UtcNow;
            if (seconds < 0) seconds = (int)(now - _lastHeartbeatUtc).TotalSeconds;
            _lastHeartbeatUtc = now;
            if (seconds < 0) seconds = 0;
            var installId = EnsureInstallId();
            await _license.HeartbeatAsync(installId, seconds, AppVersion.Current);
        }
        catch { /* heartbeat never blocks the app */ }
    }

    private Guid EnsureInstallId()
    {
        if (Guid.TryParse(_settings.Current.InstallId, out var id) && id != Guid.Empty) return id;
        id = Guid.NewGuid();
        _settings.Current.InstallId = id.ToString();
        try { _settings.Save(); } catch { }
        return id;
    }

    private void SafeStartupStep(string name, Action step)
    {
        // Time every step: on a cold machine a step can take far longer than
        // expected (first-run JIT, PerformanceCounter init, emulator scans).
        // Steps slower than 2s go to startup.log, so a slow start can be
        // told apart from a stuck app without guessing.
        var sw = Stopwatch.StartNew();
        try { step(); }
        catch (Exception ex)
        {
            _startupProblems.Add(name + ": " + InnermostMessage(ex));
            CrashLog.Write("Startup step failed: " + name, ex);
            try { _logs.Log("Error Occurred", "Startup step failed (" + name + "): " + ex.Message); } catch { }
        }
        finally
        {
            sw.Stop();
            // v0.55 (Item 3): every phase is timed into the Logs
            // summary line, not only the >2 s ones.
            _startupTimings.Add($"{name}={sw.ElapsedMilliseconds}ms");
            if (sw.Elapsed.TotalSeconds > 2)
                StartupLog.Write(name, sw.Elapsed);
        }
    }

    // The innermost message is the real cause (TargetInvocationException and
    // friends only wrap it).
    private static string InnermostMessage(Exception ex)
    {
        var e = ex;
        while (e.InnerException != null) e = e.InnerException;
        var m = e.Message ?? "";
        var nl = m.IndexOf('\n');
        if (nl >= 0) m = m.Substring(0, nl);
        return m.Length > 200 ? m.Substring(0, 200) + "..." : m;
    }

    private static string ComboText(System.Windows.Controls.ComboBox cb) => (cb.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "";
    private static string ComboTextOr(string? fallback, System.Windows.Controls.ComboBox cb) => string.IsNullOrEmpty(ComboText(cb)) ? (fallback ?? "") : ComboText(cb);

    // ---------- Navigation (pages built once, shown/hidden) ----------
    private readonly Dictionary<string, Grid> _pages = new();
    private void ShowPage(string name)
    {
        // v0.20 (FORAN LOCK): no tab switches while unlicensed — a
        // nav click reopens the activation window instead. Skipped
        // before _initialized: the constructor's own first ShowPage
        // runs before Loaded, and the Loaded handler is the gate.
        if (!_licenseActivated && _initialized)
        {
            _ = EnsureLicensedAsync();
            return;
        }
        if (_pages.Count == 0)
        {
            _pages["Dashboard"] = PageDashboard; _pages["AccountManager"] = PageAccountManager;
            _pages["AddAccount"] = PageAddAccount; _pages["CreateAccount"] = PageCreateAccount;
            _pages["MultiWindow"] = PageMultiWindow; _pages["BrowserOptions"] = PageBrowserOptions;
            _pages["MobileTab"] = PageMobileTab; _pages["Export"] = PageExport;
            _pages["Logs"] = PageLogs; _pages["Settings"] = PageSettings;
        }
        foreach (var kv in _pages) kv.Value.Visibility = kv.Key == name ? Visibility.Visible : Visibility.Collapsed;
        // Active tab — v0.18 Style 3 Accent (Shoaib picked 2026-11-29):
        // amber icon+text #F5A623, light amber tint #33F5A623 (20% amber
        // over the navy sidebar), 3px amber left bar via
        // NavAccent.IsActive (template trigger in App.xaml), semibold.
        // v0.42: the nav icons are fixed multi-colour fills now — they
        // do NOT bind Foreground, so setting Foreground here recolors
        // the TEXT only (the icon stays identical in both states).
        // v0.19 (Item 2): ApplyNavAccent covers ALL 11 buttons —
        // NavBuiltin was never in this loop (no Tag, opens a window),
        // so it could never go amber and the previous tab stayed amber.
        System.Windows.Controls.Button? activeButton = null;
        foreach (var b in new[] { NavDashboard, NavAccounts, NavAdd, NavCreate, NavMulti, NavBrowser, NavBuiltin, NavMobileTab, NavExport, NavLogs, NavSettings })
            if ((string?)b.Tag == name) activeButton = b;
        ApplyNavAccent(activeButton);
        // Remember the tab for the "Last open tab" startup behaviour.
        _settings.Current.LastOpenTab = name;
        try { _settings.Save(); } catch { }
        if (name == "Logs") { _logs.LoadRecent(_settings.Current.LogRetentionDays); ApplyLogFilter(); }
        if (name == "Settings") { UpdateSettingsDataCard(); RefreshLicenseStatus(); }
        if (name == "BrowserOptions") { LoadBrowserOptions(); UpdateExtensionStatus(); }
        if (name == "Export") { RefreshExportPreview(); RefreshRecentExports(); }
        if (name == "AccountManager") UpdateManagerBadge();
        if (name == "Dashboard") { RefillEmptyRecoveryBoxes(); RefreshDashboard(); Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => LogFieldGeometry("Dashboard", DashCrUsername, "DashCrUsername"))); }
        // v0.43 (Item 15): the CreateAccount page holds both the
        // Create and the Bulk forms — detect the IP country when it
        // is shown (cached per mode+proxy, so repeat visits are free).
        if (name == "CreateAccount") { RefillEmptyRecoveryBoxes(); _ = RefreshIpCountryDisplayAsync(); Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => LogFieldGeometry("CreateAccount", CrUsername, "CrUsername"))); }
    }
    // v0.19 (Item 2): ONE amber nav item, all 11 buttons. NavBuiltin
    // included — it opens a window, not a page, but the sidebar must
    // still show it active while it is the thing the user opened
    // (before this fix it could never go amber). Exactly one button
    // is active at a time; pass null to clear all (never used by a
    // page — ShowPage always finds its button by Tag).
    // No DropShadowEffect on the active row (v0.19): the Style 3
    // mock-up is flat — tint + amber bar only; the shadow was an
    // extra that made the live row look different from the mock-up.
    private void ApplyNavAccent(System.Windows.Controls.Button? activeButton)
    {
        foreach (var b in new[] { NavDashboard, NavAccounts, NavAdd, NavCreate, NavMulti, NavBrowser, NavBuiltin, NavMobileTab, NavExport, NavLogs, NavSettings })
        {
            var active = b == activeButton;
            b.Background = active
                ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0x2B, 0xF5, 0xA6, 0x23))
                : System.Windows.Media.Brushes.Transparent;
            b.Foreground = active
                ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF5, 0xA6, 0x23))
                : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xD9, 0xC8, 0xB2));
            NavAccent.SetIsActive(b, active);
            b.FontWeight = active ? FontWeights.ExtraBold : FontWeights.SemiBold;
        }
    }
    private void Nav_Click(object s, RoutedEventArgs e) => ShowPage((string)((System.Windows.Controls.Button)s).Tag);

    // v0.13 (Task 2) — Settings sub-tabs, modelled on ShowPage. The old
    // TabControl is gone (its header TabPanel ignored ItemsPanel, so the
    // 5 pills stayed bunched left); 5 pill Buttons in a UniformGrid 1x5
    // strip switch 5 content Grids. Active pill = #3A2A1C + #FFF4E2 text,
    // SAME SIZE as the others — only the colours change. Inactive pills
    // ClearValue Background/Foreground (back to the style defaults) so
    // the SettingsTabButton hover trigger still applies; the active pill
    // keeps its local sidebar colour (hover is not needed on the active pill).
    private void ShowSettingsTab(int index)
    {
        if (SetTabGeneralBtn == null || SettingsTabGeneral == null) return;
        // v0.32 (re-audit): 5 sub-tabs now — Appearance is its own tab
        // (HTML mockup order General / Browser / Appearance / About),
        // with Export & Security kept between Appearance and About.
        var buttons = new[] { SetTabGeneralBtn, SetTabBrowserBtn, SetTabAppearanceBtn, SetTabExportBtn, SetTabAboutBtn };
        var panels = new[] { SettingsTabGeneral, SettingsTabBrowser, SettingsTabAppearance, SettingsTabExport, SettingsTabAbout };
        if (index < 0 || index >= buttons.Length) index = 0;
        for (var i = 0; i < buttons.Length; i++)
        {
            var active = i == index;
            panels[i].Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            if (active)
            {
                // v0.18 (Item 8): the live AmberBrush, not a hardcoded
                // blue — the active Settings pill follows the theme
                // accent. v0.25: a live resource REFERENCE, not a
                // one-time brush instance — a direct assignment would
                // keep the old theme's colour after a theme change.
                buttons[i].SetResourceReference(System.Windows.Controls.Button.BackgroundProperty, "SidebarBrush");
                buttons[i].Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0xF4, 0xE2));
            }
            else
            {
                buttons[i].ClearValue(System.Windows.Controls.Button.BackgroundProperty);
                buttons[i].ClearValue(System.Windows.Controls.Button.ForegroundProperty);
            }
        }
    }
    private void SettingsTabBtn_Click(object s, RoutedEventArgs e)
    {
        if (s is System.Windows.Controls.Button b && int.TryParse((string)b.Tag, out var i)) ShowSettingsTab(i);
    }

    // v0.18 (Item 8): theme + font apply LIVE the moment the user picks
    // (ThemeService replaces the resource entries — v0.25, the 0.18
    // mutate design crashed on frozen brushes; FontService swaps the
    // DynamicResource font values — no restart) and save immediately,
    // so the choice sticks even if Settings is closed without the
    // Save button. Guarded by _initialized: SelectionChanged also
    // fires during InitializeComponent().
    // v0.32 (re-audit): the theme picker is 4 cards now (Settings ->
    // Appearance tab, HTML mockup), not the SetTheme combo — the combo
    // is gone. The selected card is the amber-bordered one; the choice
    // applies live and saves immediately, like the font combos.
    private string _selectedTheme = "Amber";

    private void ThemeCard_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        if (!_initialized) return;
        if (s is not System.Windows.Controls.Button b) return;
        var theme = ThemeService.NormalizeKey((string?)b.Tag);
        _selectedTheme = theme;
        ThemeService.Apply(theme);
        try { _settings.Current.Theme = theme; _settings.Save(); } catch { }
        RefreshThemeCards();
    }

    private void RefreshThemeCards()
    {
        var cards = new[] { ThemeCardLightBlue, ThemeCardDark, ThemeCardGreen, ThemeCardAmber };
        foreach (var c in cards)
        {
            if (c == null) continue;
            var selected = string.Equals((string?)c.Tag, _selectedTheme, StringComparison.OrdinalIgnoreCase);
            if (selected)
            {
                c.SetResourceReference(System.Windows.Controls.Button.BorderBrushProperty, "AmberBrush");
                c.SetResourceReference(System.Windows.Controls.Button.BackgroundProperty, "AmberTintBrush");
            }
            else
            {
                c.ClearValue(System.Windows.Controls.Button.BorderBrushProperty);
                c.ClearValue(System.Windows.Controls.Button.BackgroundProperty);
            }
        }
    }

    private void AppearanceCombo_Changed(object s, SelectionChangedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        if (!_initialized) return;
        FontService.Apply(ComboText(SetFontFamily), ComboText(SetFontSize));
        try
        {
            _settings.Current.FontFamily = FontService.NormalizeFamily(ComboText(SetFontFamily));
            _settings.Current.FontSize = FontService.NormalizeSize(ComboText(SetFontSize));
            _settings.Save();
        }
        catch { }
    }

    // v0.07 (Task 4) — scroll chaining. A DataGrid's internal
    // ScrollViewer swallows the mouse wheel even when it cannot scroll
    // any further, so the page feels stuck after a small scroll. The
    // wheel tunnels (PreviewMouseWheel), so these handlers run BEFORE
    // the inner viewer: when the nested scrollable is already at its
    // limit in the wheel's direction, the wheel is forwarded to the
    // outer ScrollViewer and marked handled. When it CAN scroll, the
    // event is left alone and the inner viewer scrolls normally.
    // v0.08 (Task 1) — SAFE tree-walk. The 0.07 chaining handler called
    // VisualTreeHelper.GetParent on e.OriginalSource — but when the mouse
    // is over text in a DataGrid cell, OriginalSource is a
    // System.Windows.Documents.Run, which is a DependencyObject but NOT a
    // Visual, so GetParent throws InvalidOperationException ("'Run' is not
    // a Visual or Visual3D") and the app crashed on every wheel tick over
    // text. Rule: only call VisualTreeHelper on Visuals; for anything
    // else (Run, etc.) climb the LOGICAL tree (a Run's logical parent is
    // its TextBlock). Never throws.
    private static System.Windows.DependencyObject? ParentOf(System.Windows.DependencyObject? obj)
    {
        if (obj == null) return null;
        if (obj is System.Windows.Media.Visual)
            return System.Windows.Media.VisualTreeHelper.GetParent(obj);
        return System.Windows.LogicalTreeHelper.GetParent(obj);
    }

    private static System.Windows.Controls.ScrollViewer? FindNestedScrollViewer(System.Windows.DependencyObject? start, System.Windows.Controls.ScrollViewer outer)
    {
        var current = start;
        while (current != null)
        {
            if (current is System.Windows.Controls.ScrollViewer sv && !ReferenceEquals(sv, outer)) return sv;
            current = ParentOf(current);
        }
        return null;
    }

    private void MainScrollViewer_PreviewMouseWheel(object s, System.Windows.Input.MouseWheelEventArgs e)
    {
        // Safety net (v0.08): a scroll handler must NEVER crash the app —
        // any unexpected failure is swallowed, the wheel just does nothing.
        try
        {
            if (e.Handled) return;
            var nested = FindNestedScrollViewer(e.OriginalSource as System.Windows.DependencyObject, MainScrollViewer);
            if (nested == null) return;
            bool atTop = nested.VerticalOffset <= 0;
            bool atBottom = nested.VerticalOffset >= nested.ScrollableHeight - 0.5;
            if ((e.Delta > 0 && atTop) || (e.Delta < 0 && atBottom))
            {
                MainScrollViewer.ScrollToVerticalOffset(MainScrollViewer.VerticalOffset - e.Delta / 3.0);
                e.Handled = true;
            }
        }
        catch { /* scrolling must never crash the app */ }
    }

    // ---------- Accounts ----------
    private void LoadAccounts()
    {
        // v0.29 (Item 10, Layer A): re-binding the accounts re-measures
        // the grids — keep the page where it was, for every caller.
        using var _scrollGuard = new ScrollGuard(this);
        _accounts.Clear();
        foreach (var a in _db.GetAccounts()) _accounts.Add(a);
        ApplyFilter();
        RefreshDashboard();
    }

    private void RefreshDashboard()
    {
        CardTotal.Text = _accounts.Count.ToString();
        CardActive.Text = _accounts.Count(a => a.Status == LoginStatus.Active).ToString();
        // "Pending Action" = login required + pending verification.
        CardPending.Text = _accounts.Count(a => a.Status == LoginStatus.LoginRequired || a.Status == LoginStatus.PendingVerification).ToString();
        // "Today Activity" = log entries written today.
        var today = _logs?.Entries?.Count(e => e.Time.Date == DateTime.Today) ?? 0;
        CardToday.Text = today.ToString();
    }

    // Set true only at the END of the constructor, after every XAML element
    // exists. During InitializeComponent() ComboBox SelectionChanged events
    // already fire (FilterCombo default selection) — before this flag those
    // handlers must do nothing, or ApplyFilter touches fields that are
    // still null and the app dies with a NullReferenceException wrapped in
    // a TargetInvocationException (Event 1026, 2026-11-27).
    private bool _initialized;

    // v0.29 (Item 10 — GENERAL RULE: no button may move the page).
    // A same-page action that reloads/re-binds the UI
    // (LanguageService.Apply, LoadSettingsIntoUi, LoadBrowserOptions,
    // LoadAccounts, RefreshBrowsers), shows a toast/dialog, or
    // triggers the log follow can reset MainScrollViewer to the top
    // (the Save-in-Settings complaint: Apply re-evaluates the whole
    // visual tree's DynamicResources, the layout pass re-measures,
    // and the offset is lost). A ScrollGuard saves the offset at
    // entry and restores it after the handler finishes and layout
    // settles (Loaded priority — after the re-measure; the restore
    // clamps to the new ScrollableHeight when content shrank).
    // `using var` disposes at the end of the handler — including
    // after awaits in async handlers, and on every early return.
    // Navigation handlers (ShowPage/ShowSettingsTab) are DELIBERATELY
    // unguarded: switching pages/tabs starts at the top by design.
    private sealed class ScrollGuard : IDisposable
    {
        private readonly MainWindow _window;
        private readonly double _offset;
        public ScrollGuard(MainWindow window)
        {
            _window = window;
            _offset = window.MainScrollViewer?.VerticalOffset ?? 0;
        }
        public void Dispose()
        {
            _window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                try { _window.MainScrollViewer?.ScrollToVerticalOffset(_offset); } catch { }
            }));
        }
    }

    // v0.29 (Item 6): the account grids filter IN PLACE now. The old
    // ApplyFilter replaced both grids' ItemsSource with a fresh list
    // on every keystroke, which reset the grids' scroll and snapped
    // MainScrollViewer back to the top while the user was typing in
    // the search box. Two ICollectionViews (one per grid — the
    // default view is shared per source, so each grid gets its own
    // CollectionViewSource) over the same _accounts collection filter
    // + sort in place; the ItemsSource is set ONCE (BindAccountGrids,
    // called from the constructor) and never replaced afterwards.
    // A ~250 ms debounce keeps a fast typist from re-running the
    // filter on every keystroke.
    private ICollectionView? _dashboardAccountsView;
    private ICollectionView? _accountsView;
    private DispatcherTimer? _filterDebounceTimer;

    private void BindAccountGrids()
    {
        _dashboardAccountsView = new CollectionViewSource { Source = _accounts }.View;
        _accountsView = new CollectionViewSource { Source = _accounts }.View;
        _dashboardAccountsView.Filter = AccountFilter;
        _accountsView.Filter = AccountFilter;
        DashboardGrid.ItemsSource = _dashboardAccountsView;
        AccountsGrid.ItemsSource = _accountsView;
    }

    private void ApplyFilter()
    {
        // Compared by index, never by text: the pill labels are
        // translated now, so their text differs per language.
        // Filter: 0=All, 1=Active, 2=Login Required, 3=Not Ready.
        // (v0.16 Task 2: the "Ready" option is gone — no Ready state
        // exists in the enum, it filtered exactly like Active.)
        // Sort: 0=Name A-Z, 1=Last Login, 2=Status, 3=Date Added.
        // Browser: 0=All, 1=Chrome, 2=Edge, 3=Firefox, 4=Built-in.
        if (!_initialized) return;
        if (_dashboardAccountsView == null || _accountsView == null) return;
        // Save the page position first: a filter refresh re-measures
        // the grids, and without this the page can still snap to the
        // top (the v0.29 Item 6 complaint). Restored after layout
        // settles (Loaded priority); ScrollToVerticalOffset clamps to
        // the new ScrollableHeight when the filtered list is shorter.
        var offset = MainScrollViewer?.VerticalOffset ?? 0;
        ApplyAccountSort();
        _dashboardAccountsView.Refresh();
        _accountsView.Refresh();
        UpdateManagerBadge();
        UpdateManagerSelectedText();
        SetManagerPillVisuals();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            try { MainScrollViewer?.ScrollToVerticalOffset(offset); } catch { }
        }));
    }

    private void ApplyAccountSort()
    {
        // The four sorts map 1:1 to SortDescriptions (same order as
        // the old LINQ sorts: Name A-Z then AccountName; Last Login
        // desc with nulls last; Status then ClientName; Date Added
        // desc). A nullable LastAccessed sorts nulls last on
        // Descending, matching the old `?? DateTime.MinValue`.
        var sort = SortCombo?.SelectedIndex ?? 0;
        foreach (var view in new[] { _dashboardAccountsView, _accountsView })
        {
            if (view == null) continue;
            view.SortDescriptions.Clear();
            switch (sort)
            {
                case 1:
                    view.SortDescriptions.Add(new SortDescription(nameof(Account.LastAccessed), ListSortDirection.Descending));
                    break;
                case 2:
                    view.SortDescriptions.Add(new SortDescription(nameof(Account.Status), ListSortDirection.Ascending));
                    view.SortDescriptions.Add(new SortDescription(nameof(Account.ClientName), ListSortDirection.Ascending));
                    break;
                case 3:
                    view.SortDescriptions.Add(new SortDescription(nameof(Account.CreatedAt), ListSortDirection.Descending));
                    break;
                default:
                    view.SortDescriptions.Add(new SortDescription(nameof(Account.ClientName), ListSortDirection.Ascending));
                    view.SortDescriptions.Add(new SortDescription(nameof(Account.AccountName), ListSortDirection.Ascending));
                    break;
            }
        }
    }

    private bool AccountFilter(object item)
    {
        // The filter predicate for BOTH account views — same
        // semantics as the old LINQ chain in ApplyFilter (query +
        // status + browser), read live at Refresh() time so the
        // combos and the search box stay the single source of truth.
        if (item is not Account a) return false;
        var q = (SearchBox?.Text ?? DashSearchBox?.Text ?? "").Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(q) && !(a.ClientName + " " + a.AccountName + " " + a.Email).ToLowerInvariant().Contains(q)) return false;
        var filter = _managerFilterIndex;
        if (filter == 1 && a.Status != LoginStatus.Active) return false;
        if (filter == 2 && a.Status != LoginStatus.LoginRequired) return false;
        if (filter == 3 && a.Status != LoginStatus.PendingVerification) return false;
        var browser = ManagerBrowserCombo?.SelectedIndex ?? 0;
        if (browser == 1 && a.Browser != "Chrome") return false;
        if (browser == 2 && a.Browser != "Edge") return false;
        if (browser == 3 && a.Browser != "Firefox") return false;
        if (browser == 4 && a.Browser != "BuiltIn") return false;
        return true;
    }

    private void ScheduleFilterRefresh()
    {
        // v0.29 (Item 6): typing in the search box refreshes the
        // filter ~250 ms after the last keystroke, not on every
        // keystroke — a fast typist no longer rebuilds the filter
        // (and the page) under their own typing.
        if (_filterDebounceTimer == null)
        {
            _filterDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _filterDebounceTimer.Tick += (_, _) => { _filterDebounceTimer.Stop(); ApplyFilter(); };
        }
        _filterDebounceTimer.Stop();
        _filterDebounceTimer.Start();
    }

    private void SearchBox_TextChanged(object s, TextChangedEventArgs e) { if (!_initialized) return; ScheduleFilterRefresh(); }

    private void UpdateManagerBadge()
    {
        if (!_initialized) return;
        int active = _accounts.Count(a => a.Status == LoginStatus.Active);
        ManagerBadge.Text = L.T("Mgr_BadgeFmt", _accounts.Count, active);
    }

    private void UpdateManagerSelectedText()
    {
        if (!_initialized) return;
        int selected = _accounts.Count(a => a.IsSelected);
        ManagerSelectedText.Text = L.T("Mgr_SelectedFmt", selected);
    }

    // v0.42: the Accounts filter combo is gone — 4 FilterPillButtons
    // (All / Active / Login Required / Not Ready, Tag 0-3, HTML order).
    // The active pill is painted locally (sidebar bg + cream text);
    // inactive pills clear the local values so the FilterPillButton
    // style (incl. hover) applies. ApplyFilter calls the visuals at
    // its end, so the startup state (All active) is painted too.
    private int _managerFilterIndex;
    private Button[] MgrPills => new[] { MgrPillAll, MgrPillActive, MgrPillLogin, MgrPillNotReady };
    private void MgrPill_Click(object s, RoutedEventArgs e)
    {
        if (s is Button b && int.TryParse(b.Tag?.ToString(), out int idx))
        {
            _managerFilterIndex = idx;
            SetManagerPillVisuals();
            ApplyFilter();
        }
    }
    private void SetManagerPillVisuals()
    {
        if (MgrPillAll == null) return;
        foreach (var p in MgrPills)
        {
            if (p == null) continue;
            bool active = int.TryParse(p.Tag?.ToString(), out int idx) && idx == _managerFilterIndex;
            if (active)
            {
                p.Background = (Brush)FindResource("SidebarBrush");
                p.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xF4, 0xE2));
                p.BorderBrush = (Brush)FindResource("SidebarBrush");
            }
            else
            {
                p.ClearValue(Button.BackgroundProperty);
                p.ClearValue(Button.ForegroundProperty);
                p.ClearValue(Button.BorderBrushProperty);
            }
        }
    }
    private void SortCombo_Changed(object s, SelectionChangedEventArgs e) { if (!_initialized) return; ApplyFilter(); }
    private void ManagerBrowserCombo_Changed(object s, SelectionChangedEventArgs e) { if (!_initialized) return; ApplyFilter(); }

    private void ManagerSelectAllCheck_Click(object s, RoutedEventArgs e)
    {
        bool check = ManagerSelectAllCheck.IsChecked == true;
        foreach (var a in _accounts) a.IsSelected = check;
        AccountsGrid.Items.Refresh();
        UpdateManagerSelectedText();
    }

    private void ManagerRowCheck_Changed(object s, RoutedEventArgs e) => UpdateManagerSelectedText();

    private void AccountsGrid_SelectionChanged(object s, SelectionChangedEventArgs e) => UpdateManagerSelectedText();

    private List<Account> SelectedAccounts()
    {
        var sel = _accounts.Where(a => a.IsSelected).ToList();
        // v0.50 (Item 5 — crash, screenshot image-0e178600.png):
        // SelectedItems can hold a NON-Account item: the DataGrid's
        // "new item" placeholder (MS.Internal.NamedObject) — with all
        // accounts deleted the grid holds ONLY that row, it gets
        // selected, and Cast<Account>() threw InvalidCastException on
        // it, unhandled, closing the tool. OfType<Account>() silently
        // skips non-Account items. (Item 1's CanUserAddRows="False"
        // removes the placeholder itself; this is the belt to its
        // braces — SelectedAccounts must never throw on grid junk.)
        if (sel.Count == 0) sel = AccountsGrid.SelectedItems.OfType<Account>().ToList();
        if (sel.Count == 0 && DashboardGrid.SelectedItem is Account d) sel.Add(d);
        return sel;
    }

    private void DashRowMenuBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        // Row ▾ menu: open this account in a different browser without
        // changing the account's saved browser.
        if (s is not System.Windows.Controls.Button btn) return;
        if (btn.DataContext is not Account a) return;
        var menu = new ContextMenu();
        // v0.49 (item 2): the menu opens below its chevron button (WPF
        // flips/shifts it to stay on-screen when the row is near an edge).
        menu.Placement = PlacementMode.Bottom;
        // v0.29 (Item 1): the row menu offers the same detected
        // browsers as the pickers (BuiltIn first) — never a fixed
        // list that offers a browser that is not installed.
        var menuBrowsers = new List<(string Code, string Label)> { ("BuiltIn", "Built-in Browser") };
        try
        {
            foreach (var b in _browsers.DetectInstalled())
                if (!menuBrowsers.Any(m => m.Code.Equals(b.Kind, StringComparison.OrdinalIgnoreCase)))
                    menuBrowsers.Add((b.Kind, b.Name));
        }
        catch { }
        foreach (var (code, label) in menuBrowsers)
        {
            var item = new MenuItem { Header = label, Tag = code };
            // v0.49 (item 2): each browser shows its real logo
            // (BrowserLogoService — the same assets as the Browser Options
            // page); kinds with no logo asset keep a text-only row.
            var logo = BrowserLogoService.GetLogo(code);
            if (logo != null)
                item.Icon = new Image { Source = logo, Width = 18, Height = 18, Stretch = Stretch.Uniform };
            item.Click += async (_, _) =>
            {
                var copy = new Account
                {
                    Id = a.Id, ClientName = a.ClientName, AccountName = a.AccountName,
                    Email = a.Email, BrowserProfile = a.BrowserProfile, Browser = code,
                    Notes = a.Notes, RecoveryEmail = a.RecoveryEmail, CreatedAt = a.CreatedAt,
                    LastAccessed = a.LastAccessed, Status = a.Status,
                    AssignedEmulator = a.AssignedEmulator, HasStoredPassword = a.HasStoredPassword,
                    IpMode = a.IpMode
                };
                await OpenAccountAsync(copy, BrowserService.OutlookLoginUrl, null);
            };
            menu.Items.Add(item);
        }
        menu.PlacementTarget = btn;
        menu.IsOpen = true;
    }

    private void MgrRowMenuBtn_Click(object s, RoutedEventArgs e)
    {
        // v0.48 (item 2): the Manager grid now has the same row ▾ menu as the
        // Dashboard grid — open this account in a different browser without
        // changing the account's saved browser. Same handler logic.
        DashRowMenuBtn_Click(s, e);
    }

    // Saves the Add Account form. Returns the saved account, or null when
    // validation/save failed (a message is shown inside).
    private Account? SaveAddAccount()
    {
        var email = AddEmail.Text.Trim();
        if (!BrowserService.IsValidEmail(email)) { DialogService.Show(L.T("Msg_InvalidEmail"), L.T("Title_InvalidEmail"), MessageBoxButton.OK, MessageBoxImage.Warning); return null; }
        if (string.IsNullOrWhiteSpace(AddAccountName.Text)) { DialogService.Show(L.T("Msg_MissingAccountName"), L.T("Title_MissingAccountName"), MessageBoxButton.OK, MessageBoxImage.Warning); return null; }
        var a = new Account
        {
            Id = _editingId ?? 0,
            ClientName = AddClientName.Text.Trim(), AccountName = AddAccountName.Text.Trim(), Email = email,
            BrowserProfile = string.IsNullOrWhiteSpace(AddProfile.Text) ? "Default" : AddProfile.Text.Trim(),
            Browser = ComboText(AddBrowserCombo), Notes = AddNotes.Text.Trim(),
            RecoveryEmail = AddRecovery.Text.Trim(),
            Status = LoginStatus.LoginRequired, CreatedAt = DateTime.Now
        };
        try
        {
            if (_editingId.HasValue) { _db.UpdateAccount(a); _logs.Log("Account Added", $"Account updated: {a.Email}"); }
            else { a.Id = _db.AddAccount(a); _logs.Log("Account Added", $"Account added: {a.Email}"); }
            var pwd = GetAddPassword();
            if (!string.IsNullOrEmpty(pwd))
            {
                CredentialService.Save(email, pwd);
                a.HasStoredPassword = true; _db.UpdateAccount(a);
            }
            _editingId = null;
            AddClientName.Text = AddAccountName.Text = AddEmail.Text = AddNotes.Text = AddRecovery.Text = ""; SetAddPassword("");
            ResetPasswordVisibility(AddPassword, AddPasswordVisible, AddEyeBtn);
            LoadAccounts();
            return a;
        }
        catch (Exception ex) { DialogService.Show(L.T("Msg_SaveFailed", ex.Message), L.T("Title_DatabaseError"), MessageBoxButton.OK, MessageBoxImage.Error); _logs.Log("Error Occurred", "Save account failed: " + ex.Message); return null; }
    }

    private void SaveAccountBtn_Click(object s, RoutedEventArgs e)
    {
        if (SaveAddAccount() == null) return;
        DialogService.Toast(L.T("Msg_SavedAccount"));
        ShowPage("AccountManager");
    }

    private async void AddSaveOpenBtn_Click(object s, RoutedEventArgs e)
    {
        var saved = SaveAddAccount();
        if (saved == null) return;
        // Open the login page; suppress the stored-password auto-fill when
        // the user unchecked "Auto-fill" on the Add form.
        var (win, _) = await OpenAccountAsync(saved, BrowserService.OutlookLoginUrl, null,
            suppressAutoFill: AddAutoFillCheck.IsChecked != true);
        if (win != null && AddBackgroundCheck.IsChecked == true)
            win.WindowState = WindowState.Minimized;
        ShowPage("AccountManager");
    }
    private void ClearAddBtn_Click(object s, RoutedEventArgs e)
    {
        _editingId = null;
        AddClientName.Text = AddAccountName.Text = AddEmail.Text = AddNotes.Text = AddRecovery.Text = ""; SetAddPassword("");
        ResetPasswordVisibility(AddPassword, AddPasswordVisible, AddEyeBtn);
        // v0.16 (Task 5): a cleared form is a NEW account — no 2FA section.
        RefreshAddTwoFactor("");
    }

    private void EditBtn_Click(object s, RoutedEventArgs e)
    {
        var a = SelectedAccounts().FirstOrDefault();
        if (a == null) { DialogService.Show(L.T("Msg_SelectAccount"), L.T("Title_NoAccountSelected"), MessageBoxButton.OK, MessageBoxImage.Information); return; }
        _editingId = a.Id;
        AddClientName.Text = a.ClientName; AddAccountName.Text = a.AccountName; AddEmail.Text = a.Email;
        AddProfile.Text = a.BrowserProfile; AddNotes.Text = a.Notes; AddRecovery.Text = a.RecoveryEmail;
        foreach (ComboBoxItem i in AddBrowserCombo.Items) if ((string)i.Content == a.Browser) AddBrowserCombo.SelectedItem = i;
        // v0.16 (Task 5): the 2FA section shows this account's saved
        // key + recovery code (from Credential Manager, never the DB).
        RefreshAddTwoFactor(a.Email);
        ShowPage("AddAccount");
    }

    // v0.16 (Task 5): fills the Add/Edit form's 2FA section for one
    // account. The KEY is shown in full with a Copy button — this is
    // the only place it can be recovered (Microsoft shows it once,
    // during setup, and never again). The recovery code is shown in
    // its own field. Both are read-only here: the key is never typed
    // in by hand, it only arrives from the wizard. When the form is
    // for a NEW account (no email yet) the section stays hidden.
    private void RefreshAddTwoFactor(string email)
    {
        if (AddTwoFactorSection == null) return;
        if (string.IsNullOrWhiteSpace(email) || !_editingId.HasValue)
        {
            AddTwoFactorSection.Visibility = Visibility.Collapsed;
            AddTwoFactorKey.Text = ""; AddRecoveryCode.Text = "";
            return;
        }
        AddTwoFactorSection.Visibility = Visibility.Visible;
        string? key = null;
        string? recCode = null;
        try { key = CredentialService.ReadTwoFactorKey(email); } catch { key = null; }
        try { recCode = CredentialService.ReadRecoveryCode(email); } catch { recCode = null; }
        AddTwoFactorKey.Text = key ?? "";
        AddRecoveryCode.Text = recCode ?? "";
        var enabled = !string.IsNullOrEmpty(key);
        AddTwoFactorStatus.Text = L.T(enabled ? "TwoFa_Enabled" : "TwoFa_NotEnabled");
        CopyTwoFactorKeyBtn.IsEnabled = enabled;
    }

    private void CopyTwoFactorKeyBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        if (string.IsNullOrEmpty(AddTwoFactorKey.Text)) return;
        try
        {
            Clipboard.SetText(AddTwoFactorKey.Text);
            DialogService.Toast(L.T("TwoFa_KeyCopied"));
        }
        catch (Exception ex) { DialogService.Show(L.T("Msg_CopyFailed", ex.Message), L.T("Title_TwoFactor"), MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    // "Set up 2FA" on the Add/Edit form — opens the wizard for THIS
    // account (an existing account that was created before 2FA, or
    // whose setup was skipped). The form itself is not saved first:
    // the wizard keys off the email shown in the form.
    private void AddSetupTwoFactorBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        var email = AddEmail.Text.Trim();
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
        {
            DialogService.Show(L.T("Msg_TwoFactorNeedEmail"), L.T("Title_TwoFactor"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        QueueTwoFactorSetup(email);
        DialogService.Toast(L.T("TwoFa_QueuedFmt", email));
    }

    private void RemoveBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        var sel = SelectedAccounts();
        if (sel.Count == 0) { DialogService.Show(L.T("Msg_SelectAccount"), L.T("Title_NoAccountSelected"), MessageBoxButton.OK, MessageBoxImage.Information); return; }
        var names = string.Join(", ", sel.Select(a => a.Email));
        if (DialogService.Show(L.T("Msg_RemoveConfirm", sel.Count, names), L.T("Title_RemoveAccount"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        foreach (var a in sel)
        {
            _db.DeleteAccount(a.Id);
            try { CredentialService.Delete(a.Email); } catch { }
            // v0.16 (Task 5): the account's 2FA secrets go with it —
            // the key + recovery code must not outlive the account in
            // Credential Manager (the app never deletes the real
            // Microsoft account — that stays the user's job, on
            // Microsoft's site).
            try { CredentialService.DeleteTwoFactorKey(a.Email); } catch { }
            try { CredentialService.DeleteRecoveryCode(a.Email); } catch { }
            _logs.Log("Account Added", $"Account removed from app (Microsoft account untouched): {a.Email}");
            // v0.16 (Task 3, F2): a deleted account cannot be verified
            // anymore — the pill/banner must not keep naming it. Forced:
            // even a Test Login pause for this account ends here, the
            // account itself is gone.
            ClearVerificationFor(a.Email, force: true);
        }
        LoadAccounts();
    }

    private void ChangeProfileBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        var a = SelectedAccounts().FirstOrDefault();
        if (a == null) { DialogService.Show(L.T("Msg_SelectAccount"), L.T("Title_NoAccountSelected"), MessageBoxButton.OK, MessageBoxImage.Information); return; }
        var next = Prompt(L.T("Title_ChangeProfile"), L.T("Msg_NewProfileName"), a.BrowserProfile);
        if (next == null) return;
        a.BrowserProfile = string.IsNullOrWhiteSpace(next) ? "Default" : next.Trim();
        _db.UpdateAccount(a); LoadAccounts();
        _logs.Log("Account Added", $"Browser profile changed for {a.Email} to {a.BrowserProfile}");
    }

    private static string? Prompt(string title, string label, string current)
    {
        var win = new Window { Title = title, Width = 380, Height = 180, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0xFF, 0xFF)), Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x0F, 0x24, 0x40)) };
        var tb = new System.Windows.Controls.TextBox { Text = current, Margin = new Thickness(0, 8, 0, 12) };
        var ok = new System.Windows.Controls.Button { Content = "OK", Width = 80 };
        var cancel = new System.Windows.Controls.Button { Content = "Cancel", Width = 80, Margin = new Thickness(8, 0, 0, 0) };
        string? result = null;
        ok.Click += (_, _) => { result = tb.Text; win.Close(); };
        cancel.Click += (_, _) => win.Close();
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = label });
        panel.Children.Add(tb);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(ok); row.Children.Add(cancel);
        panel.Children.Add(row);
        win.Content = panel;
        win.ShowDialog();
        return result;
    }

    // ---------- One-click open / test login ----------
    // Returns the built-in window (BuiltIn) or the CDP session (external
    // browser on the CDP fill method) — at most one is non-null. The
    // Extension path returns (null, null): there is no in-process handle
    // to hook, so StartSignupAsync registers a pending-external record
    // for the completed-creation marker poll instead.
    // ipModeOverride: per-account IP mode ("Global"/null = global setting).
    private async Task<(BrowserWindow? Window, CdpBrowserService? Cdp)> OpenAccountAsync(Account a, string url, BrowserFillData? fill = null, string? ipModeOverride = null, bool suppressAutoFill = false, ResolvedProxy? resolvedProxy = null, bool proxyResolved = false, bool warnOnFreeFailure = true, bool twoFactorSetup = false, bool freshProfile = false)
    {
        _logs.Log("Login Started", $"Login started for {a.Email}");
        // v0.41 (Items F + H): the user is opening this account — if
        // a 2FA completion is still pending (dialog Stay / expiry),
        // the verification is happening now, so the status applies
        // (Active + 2FA flag, dashboard included). No-op for a fresh
        // creation (nothing pending yet).
        ApplyPendingTwoFactorCompletion(a.Email);
        // Login auto-fill: when the caller did not supply fill data
        // (signup does), use the stored credential so the Built-in
        // browser can fill the login form. External browsers ignore
        // fill data — they open the page for the user to type in.
        // suppressAutoFill: the Add form's "Auto-fill" checkbox was off.
        if (fill == null && a.HasStoredPassword && !suppressAutoFill)
        {
            try
            {
                var pwd = CredentialService.Read(a.Email);
                if (!string.IsNullOrEmpty(pwd)) fill = new BrowserFillData { Email = a.Email, Password = pwd };
            }
            catch { }
        }
        // Proxy (v0.05, hardened v0.09): resolved BEFORE the window is
        // created — WebView2 takes the proxy when its environment is
        // created, so resolving here is the only way the proxy can apply.
        // Free mode tests the cached proxy first, then fetches a fresh
        // working one; Custom mode is connectivity-tested too (v0.09).
        // If none works, the window opens on System IP with ONE warning
        // (never a silent fallback, never a dead proxy). The value is
        // already normalized (never carries credentials — those go to the
        // browser's proxy-auth prompt instead).
        ResolvedProxy proxy;
        if (proxyResolved) proxy = resolvedProxy ?? new ResolvedProxy(null, null, null, null, null);
        else
        {
            proxy = await ResolveProxyArgAsync(ipModeOverride ?? a.IpMode);
            if (proxy.FailedMode != null && warnOnFreeFailure)
                DialogService.Show(ProxyFailDialogText(proxy), L.T("Title_BrowserOptions"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        // v0.43 (Item 15): IP-country auto-detect — the detected
        // country becomes data.country (fill.Country) when the
        // setting is ON, so fillCountryField + the item-14 listbox
        // auto-pick use it. The resolution runs on the proxy that
        // was JUST resolved above, so it reflects the IP the browser
        // will actually use (Free: the proxy list's country; System/
        // Custom: a lookup through that egress; a dead proxy fell
        // back to System IP, so the lookup goes direct too). OFF:
        // the manual/default country, as today. Never blocks: a
        // failed detection keeps the manual country + a log line.
        if (fill != null && !string.IsNullOrEmpty(fill.Country) && _settings.Current.AutoDetectCountry)
        {
            var ipModeForCountry = string.IsNullOrEmpty(ipModeOverride) || ipModeOverride == ProxyModes.Global ? _settings.Current.IpMode : ipModeOverride;
            var detected = await IpCountryService.DetectForStartAsync(ipModeForCountry, proxy.Arg, proxy.User, proxy.Pass, proxy.Country, _settings.Current.ProxyCountry);
            if (detected != null && !string.Equals(detected.DisplayName, fill.Country, StringComparison.OrdinalIgnoreCase))
            {
                _logs.Log("Account Creation Started", "IP country detected as " + detected.DisplayName + " (" + detected.Source + ") — using it instead of " + fill.Country + " for " + a.Email + ".");
                fill.Country = detected.DisplayName;
            }
            else if (detected == null)
            {
                _logs.Log("Account Creation Started", "IP country could not be detected (" + ipModeForCountry + ") — using " + fill.Country + " for " + a.Email + ".");
            }
        }
        // v0.16 (Task 5): a 2FA setup window is ALWAYS built-in — only
        // there can C# generate the TOTP code inline and read the key.
        // The creation browser may differ; the built-in window shares
        // the account's profile dir, so a built-in creation stays
        // signed in, while an external-browser creation signs in here
        // first (the wizard pauses with guidance, never auto-filled).
        if (a.Browser == "BuiltIn" || twoFactorSetup)
        {
            // v0.27 (Item 3e): a blocked retry runs on a FRESH profile
            // dir (never the persistent one the block was seen on).
            // The extension path never passes freshProfile (it keeps
            // the persistent profile — the extension lives in it).
            var profileDir = freshProfile ? _browsers.ProfileDirForFresh(a) : _browsers.ProfileDirFor(a);
            var w = new BrowserWindow(a, profileDir, url, fill, proxy, twoFactorSetup);
            _builtInWindows.Add(w);
            // v0.16 (Task 3, F2): a closed window cannot be verified
            // anymore — its pause leaves with it (the Test Login pause
            // is the exception: AskTestLoginResult owns that one, so
            // ClearVerificationFor never clears a security pause).
            // v0.41 (Items F + H): a hand close settles the status —
            // a pending 2FA completion applies, and a finished
            // creation with no 2FA becomes Active.
            w.Closed += (_, _) => { _builtInWindows.Remove(w); ClearVerificationFor(a.Email); SettleAccountStatusOnSessionClose(a.Email); RefreshDashboard(); };
            w.Show();
            // v0.41 (Item G): record the profile dir this window
            // ACTUALLY runs on (fresh-retry dir) — the sign-in lives
            // there, so the dashboard reopen must use it.
            // v0.50 (Item 6): targeted access update ONLY — full
            // UpdateAccount would persist the (possibly overridden)
            // Browser of a one-off copy as the saved preference.
            a.LastAccessed = DateTime.Now; a.EffectiveProfileDir = w.EffectiveProfileDir ?? ""; _db.UpdateAccessInfo(a.Id, a.LastAccessed ?? DateTime.Now, a.EffectiveProfileDir ?? "");
            // v0.16 (Task 8): the desktop Edge UA version in effect, so
            // the log shows what Microsoft actually saw.
            _logs.Log("Browser Opened", $"Built-in browser opened for {a.Email} (desktop Edge UA {BrowserWindow.EffectiveEdgeVersion})");
            RefreshDashboard();
            return (w, null);
        }
        try
        {
            // v0.14 (Task 2): CDP fill method — drive the external
            // browser directly over its debugging port (no extension,
            // no pending fill). Fill runs in-process via the session's
            // events, exactly like a built-in window. Built-in is
            // unaffected (handled above); the Extension path below is
            // untouched.
            // v0.43 (Item 13): DuckDuckGo can NEVER load the extension
            // (only Bitwarden + LastPass) — BrowserService already
            // refuses it — yet the v0.40 45 s watchdog still fired
            // for DDG, so some path paired DDG + Extension. Force CDP
            // for DDG here (same browser, method only — NEVER a
            // silent fallback to another browser).
            if (fill != null && BrowserService.IsExternalBrowser(a.Browser)
                && (string.Equals(_settings.Current.ExternalFillMethod, CdpBrowserService.FillMethodCdp, StringComparison.OrdinalIgnoreCase)
                    || BrowserService.IsAliasLaunchedBrowser(a.Browser)))
            {
                var session = new CdpBrowserService();
                var launched = false;
                // v0.27 (Item 3e): a blocked retry runs on a FRESH
                // profile dir (same rule as the built-in branch above).
                var requestedProfile = freshProfile ? _browsers.ProfileDirForFresh(a) : _browsers.ProfileDirFor(a);
                try
                {
                    // v0.27 (Item 4-CDP): the saved proxy login travels
                    // with the launch — CDP answers the proxy's auth
                    // challenge (Fetch.authRequired) instead of the
                    // browser popping its dialog. Null when no proxy
                    // credentials are saved (dialog, as today).
                    // Firefox + auth proxy: BiDi has no proxy-auth
                    // API — the service logs the guidance to use the
                    // Extension method (FirefoxAuthProxyNeedsExtension).
                    await session.LaunchAsync(a.Browser, requestedProfile, url, fill, a.Email, proxy.Arg, proxy.User, proxy.Pass);
                    launched = true;
                }
                catch (Exception cdpEx) when (a.Browser == "Firefox")
                {
                    // v0.15 (Task 8): Firefox CDP attach failed (after
                    // the -no-remote fix + one retry inside the
                    // service) — do NOT fail the create. Fall back to
                    // the Extension method in this same call: the
                    // branch below writes the pending fill and opens
                    // Firefox the extension way, so auto-fill still
                    // runs (through the installed extension). The
                    // dialog says so plainly, WITH the attach stage
                    // that failed (v0.17, Task 3 — no more generic
                    // "could not be attached"); the full reason +
                    // trace is in the log. Edge/Chrome CDP failures
                    // are NOT caught here — they still fail with the
                    // error dialog below (CDP is expected to work
                    // there). The dialog shows ONCE per session
                    // (v0.17, Task 3): later failures in the same run
                    // are logged only, never nagged again.
                    _logs.Log("Error Occurred", "Firefox CDP attach failed for " + a.Email + ", falling back to the Extension method: " + cdpEx.Message);
                    if (!_firefoxCdpFallbackShown)
                    {
                        _firefoxCdpFallbackShown = true;
                        var stageLine = CdpBrowserService.DescribeFailure(cdpEx);
                        DialogService.Show(string.IsNullOrEmpty(stageLine) ? L.T("Cdp_FirefoxFallback") : L.T("Cdp_FirefoxFallbackFmt", stageLine),
                            L.T("Title_CdpFallback"), MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
                if (launched)
                {
                    _cdpSessions.Add(session);
                    // v0.16 (Task 3, F2): a CDP session that exits
                    // mid-pause takes its pause with it, like a closed
                    // built-in window.
                    // v0.41 (Items F + H): a hand close settles the
                    // status — a pending 2FA completion applies, and a
                    // finished creation with no 2FA becomes Active.
                    // v0.41 (Item G): record the profile dir this
                    // session ACTUALLY ran on (suffixed/fresh dir) —
                    // the sign-in lives there, so the dashboard reopen
                    // must use it.
                    session.Exited += (_, _) => { _cdpSessions.Remove(session); ClearVerificationFor(a.Email); SettleAccountStatusOnSessionClose(a.Email); };
                    if (session.Process != null) _browserProcesses.Add(session.Process);
                    // v0.50 (Item 6): targeted access update ONLY (see the
                    // built-in branch above — same reason).
                    a.LastAccessed = DateTime.Now;
                    a.EffectiveProfileDir = session.EffectiveProfileDir ?? "";
                    _db.UpdateAccessInfo(a.Id, a.LastAccessed ?? DateTime.Now, a.EffectiveProfileDir ?? "");
                    // v0.15 (Task 9): the session may run on a suffixed
                    // profile dir ("<dir>-2") when the account's own dir
                    // is already held by another CDP window — log it so
                    // the extra folder is explainable, not mysterious.
                    _logs.Log("Browser Opened", $"Browser opened for {a.Email} in its own profile (CDP fill method)" +
                        (!string.Equals(session.EffectiveProfileDir, requestedProfile, StringComparison.OrdinalIgnoreCase)
                            ? " — separate session profile: " + session.EffectiveProfileDir : ""));
                    RefreshDashboard();
                    return (null, session);
                }
                // Firefox CDP failed: fall through to the Extension
                // branch below (pending fill + OpenAccount) instead
                // of failing the create.
            }
            // Extension (Edge / Chrome / Firefox): hand the fill data to
            // the native host so the content script auto-fills the page
            // when it loads (auto-attach). The extension reads the
            // pending fill from the host; without this the external
            // browser is open-only. Firefox shares the SAME host +
            // pending-fill queue (same background.js / fill-engine.js),
            // so it gets the fill exactly like Edge/Chrome — its own
            // queued entry, claimed by the host (v0.17 Task 1).
            if (fill != null && BrowserService.IsExternalBrowser(a.Browser))
            {
                try { NativeHostBridge.WritePendingFill(fill, a.Email, LanguageService.CurrentCode); }
                catch (Exception ex) { _logs.Log("Error Occurred", "Could not write pending fill for the extension: " + ex.Message); }
            }
            var proc = _browsers.OpenAccount(a, url, new List<BrowserWindowInfo>(), proxy.Arg);
            if (proc != null) _browserProcesses.Add(proc);
            // v0.50 (Item 6): targeted access update ONLY (see the
            // built-in branch above — same reason).
            a.LastAccessed = DateTime.Now; _db.UpdateAccessInfo(a.Id, a.LastAccessed ?? DateTime.Now, a.EffectiveProfileDir ?? "");
            _logs.Log("Browser Opened", $"Browser opened for {a.Email} in its own profile");
        }
        catch (Exception ex) { DialogService.Show(ex.Message, L.T("Title_BrowserLaunchFailed"), MessageBoxButton.OK, MessageBoxImage.Error); _logs.Log("Error Occurred", "Browser launch failed: " + ex.Message); }
        RefreshDashboard();
        return (null, null);
    }

    private void OpenBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        var sel = SelectedAccounts();
        if (sel.Count == 0) { DialogService.Show(L.T("Msg_SelectAccount"), L.T("Title_NoAccountSelected"), MessageBoxButton.OK, MessageBoxImage.Information); return; }
        foreach (var a in sel) { WarnIfNoSavedLogin(a); _ = OpenAccountAsync(a, BrowserService.OutlookLoginUrl); }
        LoadAccounts();
    }

    // v0.42 (login persist): a Dashboard/Manager Open on a profile dir
    // with no browser state at all means the sign-in was never saved
    // there (swallowed launch, fresh dir, wiped profile) — say so BEFORE
    // the browser opens, instead of leaving the user on a bare sign-in
    // page wondering why. Info only (OK) — the open still proceeds so
    // he can sign in by hand. Cookies-present-but-expired cannot be
    // detected here; that case still lands on the sign-in page.
    private void WarnIfNoSavedLogin(Account a)
    {
        try
        {
            var dir = _browsers.ProfileDirFor(a);
            if (BrowserService.ProfileHasSavedLogin(dir)) return;
            DialogService.ShowInfo(L.T("Msg_OpenNoSavedLogin"), L.T("Title_NoSavedLogin"));
        }
        catch { /* a warning that fails changes nothing — the open proceeds */ }
    }

    private async void TestLoginBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        // FALSE-FAILURE FIX (0.04): the old code asked "did the mailbox
        // open?" IMMEDIATELY after opening the login page — before the
        // user could even sign in. Answering No marked the account Failed
        // and logged "Login failed", which is where the false "email
        // failed" came from. Now the question is asked only when the
        // browser window closes (built-in) or when the user presses
        // Resume (external browsers) — never automatically.
        var a = SelectedAccounts().FirstOrDefault();
        if (a == null) { DialogService.Show(L.T("Msg_SelectAccount"), L.T("Title_NoAccountSelected"), MessageBoxButton.OK, MessageBoxImage.Information); return; }
        var (win, _) = await OpenAccountAsync(a, BrowserService.OutlookLoginUrl);
        RequireVerification(VerificationState.WaitingSecurityConfirmation, a.Email);
        _logs.Log("Verification Required", $"Waiting for security confirmation for {a.Email}");
        if (win != null)
            win.Closed += (_, _) => AskTestLoginResult(a);
        else
            // v0.16 (Task 3, F6): an external browser has no window to
            // hook — closing it fires no dialog. Resume is the only exit
            // there (it asks the result, and Cancel now offers a real
            // dismiss instead of looping forever).
            _logs.Log("Verification Required", $"Test login opened in an external browser for {a.Email} — press Resume to answer, or dismiss from there.");
    }

    // Asks the Test Login result once, and only once, for the account that
    // is waiting for security confirmation. Yes = Active, No = Failed,
    // Cancel = dismiss or leave paused (v0.16 Task 3, F6): the old code
    // left Cancel paused with NO exit except Resume -> Cancel in a loop.
    // Cancel now asks once whether to dismiss — dismiss clears the pill
    // WITHOUT marking the account (status stays exactly as it was).
    private void AskTestLoginResult(Account a)
    {
        if (_verification.State != VerificationState.WaitingSecurityConfirmation) return;
        if (!string.Equals(_verification.AccountEmail, a.Email, StringComparison.OrdinalIgnoreCase)) return;
        var result = DialogService.Show(L.T("Msg_TestLoginAsk"), L.T("Title_TestLogin"), MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (result == MessageBoxResult.Yes) { a.Status = LoginStatus.Active; _verification.MarkLogin(true, a.Email); _logs.Log("Login Successful", $"Login successful for {a.Email}"); }
        else if (result == MessageBoxResult.No) { a.Status = LoginStatus.Failed; _verification.MarkLogin(false, a.Email); _logs.Log("Login Failed", $"Login failed for {a.Email}"); }
        else if (DialogService.Show(L.T("Msg_TestLoginDismiss"), L.T("Title_TestLogin"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            _verification.ClearFor(a.Email); UpdateVerificationUi();
            _logs.Log("Verification Required", $"Test login dismissed for {a.Email} — account status unchanged.");
            return;
        }
        else { _logs.Log("Verification Required", $"Test login result not answered yet for {a.Email}"); }
        _db.UpdateAccount(a); LoadAccounts(); UpdateVerificationUi();
    }

    // ---------- Multi-window ----------
    private int RequestedWindowCount()
    {
        // Single Mode: one window at a time, whatever the count says.
        if (ModeSingle.IsChecked == true) return 1;
        var t = ComboText(WinCountCombo);
        if (t == "Custom" && int.TryParse(CustomWinCount.Text, out var c)) return Math.Clamp(c, 1, 12);
        return int.TryParse(t, out var n) ? n : 2;
    }
    private void WinCountCombo_Changed(object s, SelectionChangedEventArgs e) { if (CustomWinCount != null) CustomWinCount.IsEnabled = ComboText(WinCountCombo) == "Custom"; }

    private void LaunchWindowsBtn_Click(object s, RoutedEventArgs e) => LaunchSelectedWindows();

    private async void LaunchSelectedWindows(string? browserOverride = null)
    {
        var count = RequestedWindowCount();
        var browser = browserOverride ?? ComboText(LaunchBrowserCombo);
        if (string.IsNullOrEmpty(browser)) browser = _settings.Current.DefaultBrowser;
        var selected = SelectedAccounts();
        var targets = selected.Count > 0 ? selected : _accounts.ToList();
        // v0.15 (Task 2): no accounts is not a dead end — instead of a
        // "No accounts" popup, take the user straight to the page where
        // accounts are added (Add Account). A short toast explains the
        // redirect; no modal popup is shown.
        if (targets.Count == 0) { ShowPage("AddAccount"); DialogService.Toast(L.T("Msg_NoAccounts")); _logs.Log("Browser Opened", "Launch: no accounts yet — redirected to Add Account instead of a popup."); return; }
        var warning = _resources.CheckLaunch(count, 0, _settings.Current.LowResourceMode);
        if (warning != null && DialogService.Show(warning + L.T("Msg_ResourceWarningContinue"), L.T("Title_ResourceWarning"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        if (!int.TryParse(MaxConcurrent.Text, out var max)) max = 4;
        max = Math.Clamp(max, 1, 12);
        var toOpen = targets.Take(count).ToList();
        var queued = targets.Skip(count).ToList();
        // v0.16 (Task 2, R5): the badge finally shows the REAL waiting
        // count — the old badge was hardcoded "Queue: 0 waiting" and
        // nothing ever updated it. Rows carry pills now (Task 2 §17):
        // opened = Running, beyond the count = Queued.
        UpdateMultiBadge(targets.Count);
        QueueList.ItemsSource = queued.Select(a => new MultiQueueRow { Email = a.Email, Status = "Queued" }).ToList();
        int opened = 0;
        foreach (var a in toOpen)
        {
            if (opened >= max)
            {
                // Max concurrent sessions reached: the rest wait for a
                // slot (Waiting, grey) and the beyond-count queue stays
                // Queued (blue).
                UpdateMultiBadge(targets.Count - opened);
                DialogService.Toast(L.T("Msg_QueueMax", opened, max));
                break;
            }
            var copy = new Account { Id = a.Id, ClientName = a.ClientName, AccountName = a.AccountName, Email = a.Email, BrowserProfile = a.BrowserProfile, Browser = browser, Notes = a.Notes, Status = a.Status, HasStoredPassword = a.HasStoredPassword, IpMode = a.IpMode };
            await OpenAccountAsync(copy, BrowserService.OutlookLoginUrl);
            opened++;
        }
        // Opened windows show as Running (green) above the not-yet-
        // opened ones (Waiting, grey) and the beyond-count queue (blue).
        QueueList.ItemsSource = toOpen.Take(opened).Select(x => new MultiQueueRow { Email = x.Email, Status = "Running" })
            .Concat(toOpen.Skip(opened).Select(x => new MultiQueueRow { Email = x.Email, Status = "Waiting" }))
            .Concat(queued.Select(x => new MultiQueueRow { Email = x.Email, Status = "Queued" })).ToList();
        UpdateMultiBadge(targets.Count - opened);
        _logs.Log("Browser Opened", $"Launched {opened} browser window(s); {queued.Count} queued.");
        TileOpenWindows();
        LoadAccounts();
    }

    private void TileOpenWindows()
    {
        var (rows, cols) = LayoutForCurrentSelection();
        var s = _settings.Current;
        var live = _browserProcesses.Where(p => !p.HasExited).ToList();
        var (ok, fail) = _tiling.TileProcesses(live, rows, cols, s.HorizontalSpacing, s.VerticalSpacing, s.WindowMargin, s.ScreenIndex);
        var handles = _builtInWindows.Where(w => w.IsVisible).Select(w => new WindowInteropHelper(w).Handle).ToList();
        var (ok2, fail2) = _tiling.TileWindowHandles(handles, rows, cols, s.HorizontalSpacing, s.VerticalSpacing, s.WindowMargin, s.ScreenIndex);
        if (ok + ok2 > 0) _logs.Log("Window Layout Applied", $"Tiled {ok + ok2} window(s) in a {rows}x{cols} layout.");
        if (fail + fail2 > 0) _logs.Log("Error Occurred", $"Window positioning failed for {fail + fail2} window(s).");
    }

    private (int Rows, int Cols) LayoutForCurrentSelection()
    {
        var layout = ComboText(LayoutCombo);
        if (string.IsNullOrEmpty(layout)) layout = _settings.Current.DefaultLayout;
        var total = Math.Max(1, _browserProcesses.Count(p => !p.HasExited) + _builtInWindows.Count);
        return layout switch
        {
            "Side by Side" => (1, 2),
            "Grid 2x2" => (2, 2),
            "Grid 3x2" => (2, 3),
            "Custom" => (_settings.Current.LayoutRows, _settings.Current.LayoutColumns),
            _ => (WindowTilingService.LayoutForCount(total).Rows, WindowTilingService.LayoutForCount(total).Cols)
        };
    }

    private void TileWindowsBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        TileOpenWindows(); DialogService.Show(L.T("Msg_LayoutApplied"), L.T("Title_LayoutApplied"), MessageBoxButton.OK, MessageBoxImage.Information);
    }

    // Creation tiling (v0.08): a bulk batch opens N browsers at once —
    // tile JUST that batch in mini windows (same WindowTilingService as
    // Multi-Window). v0.21 (Item 3): the batch tiles MOBILE PORTRAIT —
    // one row of 360x780 (capped) portrait tiles (layout 1 x total,
    // TileMixedDetailed with the mobile-rects flag on), so every
    // creation window is a phone-sized mini window, visible at the
    // same time like Multi-Window. Installed browsers move via Win32 on their REAL
    // window handle (v0.16, Task 7: FindExternalWindow — MainWindowHandle, then
    // EnumWindows by PID, then the launcher's child processes, then
    // any NEW window of the same exe via the knownBefore snapshot —
    // because Edge/Chrome/Firefox launchers exit after handing off,
    // no --window-size/--window-position flags needed, and Firefox
    // has no such flags anyway); a maximized window is restored
    // first (SW_RESTORE), then SetWindowPos puts it on its tile
    // rect. Built-in BrowserWindows move via their WPF handles.
    // Single create opens mobile-sized too, but NOT via tiling: one
    // window gets its size from the launch flags (external browsers:
    // --window-size=360,780 / Firefox -width/-height) or the
    // BrowserWindow default (built-in: 360x780), so TileCreationBatch
    // still returns early for total < 2. Tiling is
    // best-effort: a failure is logged, creation never stops for it.
    //
    // v0.17 (Task 2): the old single 4 s retry is gone. A slow
    // cold-starting browser can outlast one pass + one retry and
    // the batch stayed full-screen with no reason logged — that is
    // the 0.16 bug (Chrome full-screen, mini tiled nahi). Now the
    // first pass runs at once, then RetileCreationBatchAsync retries
    // ONLY the windows still unplaced, every 2 s for up to 60 s
    // (TilingMath policy), stopping early when all are placed; each
    // missed window is logged with its browser + account + the step
    // it died on (finder / place stage). procLabels is parallel to
    // procs ("Chrome alice@outlook.com") for that log; a missing
    // label falls back to the process name + pid, never blank.
    private void TileCreationBatch(IReadOnlyList<System.Diagnostics.Process> procs, IReadOnlyList<BrowserWindow> windows, IReadOnlySet<IntPtr>? knownBefore = null, IReadOnlyList<string>? procLabels = null)
    {
        try
        {
            var total = procs.Count + windows.Count;
            if (total < 2) return;
            var s = _settings.Current;
            // v0.21 (Item 3): mobile portrait layout — one row of
            // total portrait tiles (1 x total), not LayoutForCount's
            // 2x2 / 2x3 grids (those are the Multi-Window manual
            // layouts, untouched). The log line below reads "1xN".
            var layout = new TilingMath.Layout(1, total);
            var visibleWindows = windows.Where(w => w.IsVisible).ToList();
            var handles = visibleWindows.Select(w => new WindowInteropHelper(w).Handle).ToList();
            var handleLabels = visibleWindows.Select(w => "Built-in " + w.AccountEmail).ToList();
            // v0.25 (Item 5): per-batch placement memory — ONE pair
            // of dicts for the first pass AND every re-tile pass
            // (TileMixedDetailed updates them in place). placedRects
            // maps a handle to the tile it was VERIFIED on (so the
            // finder can never steal it for another proc, and a
            // window the user dragged away is left alone);
            // seenRects maps a handle to where it was last observed
            // without being placed. A fresh pair per batch: a handle
            // value can be reused by Windows for a different window
            // later, so last batch's memory must never leak into
            // the next one.
            var placedRects = new Dictionary<IntPtr, System.Drawing.Rectangle>();
            var seenRects = new Dictionary<IntPtr, System.Drawing.Rectangle>();
            var (ok, fail, attempts) = _tiling.TileMixedDetailed(procs, handles, layout.Rows, layout.Cols, s.HorizontalSpacing, s.VerticalSpacing, s.WindowMargin, s.ScreenIndex, knownBefore, mobileRects: true, placedRects: placedRects, seenRects: seenRects);
            var placedProcs = new HashSet<System.Diagnostics.Process>();
            var placedHandles = new HashSet<IntPtr>();
            var missStages = new Dictionary<System.Diagnostics.Process, string>();
            var missHandleStages = new Dictionary<IntPtr, string>();
            foreach (var a in attempts)
            {
                if (a.Placed)
                {
                    if (a.Proc != null) placedProcs.Add(a.Proc);
                    else placedHandles.Add(a.Handle);
                }
                else if (a.Proc != null) missStages[a.Proc] = a.FailureReason ?? TilingMath.StageUnknown;
                else missHandleStages[a.Handle] = a.FailureReason ?? TilingMath.StageUnknown;
            }
            if (ok > 0) _logs.Log("Window Layout Applied", $"Creation batch tiled: {ok} window(s) in a {layout.Rows}x{layout.Cols} layout.");
            if (fail == 0) return;
            LogMissedCreationWindows(attempts, procs, procLabels, handles, handleLabels, 1);
            _ = RetileCreationBatchAsync(procs, windows, knownBefore, procLabels, layout, placedProcs, placedHandles, missStages, missHandleStages, 1, placedRects, seenRects);
        }
        catch { }
    }

    // IReadOnlyList<T> has no IndexOf — linear scan (reference
    // equality for Process, value equality for handles).
    private static int IndexOfReadOnly<T>(IReadOnlyList<T> list, T item)
    {
        for (int i = 0; i < list.Count; i++) if (EqualityComparer<T>.Default.Equals(list[i], item)) return i;
        return -1;
    }

    // One log line per missed window of one tiling pass: browser +
    // account + pid + the step it died on. procLabels is parallel
    // to procs; handleLabels is parallel to handles.
    private void LogMissedCreationWindows(IReadOnlyList<WindowTilingService.TileAttempt> attempts, IReadOnlyList<System.Diagnostics.Process> procs, IReadOnlyList<string>? procLabels, IReadOnlyList<IntPtr> handles, IReadOnlyList<string> handleLabels, int pass)
    {
        var lines = new List<string>();
        foreach (var a in attempts)
        {
            if (a.Placed) continue;
            var stage = a.FailureReason ?? TilingMath.StageUnknown;
            if (a.Proc != null)
            {
                var idx = IndexOfReadOnly(procs, a.Proc);
                string who;
                int pid;
                try { pid = a.Proc.Id; } catch { pid = 0; }
                if (procLabels != null && idx >= 0 && idx < procLabels.Count && !string.IsNullOrEmpty(procLabels[idx])) who = procLabels[idx];
                else { string pn; try { pn = a.Proc.ProcessName; } catch { pn = "Browser"; } who = pn; }
                lines.Add(TilingMath.DescribeMiss(who, pid, stage));
            }
            else
            {
                var hIdx = IndexOfReadOnly(handles, a.Handle);
                var who = hIdx >= 0 && hIdx < handleLabels.Count ? handleLabels[hIdx] : "Built-in window";
                lines.Add(TilingMath.DescribeMiss(who, 0, stage));
            }
        }
        if (lines.Count == 0) return;
        _logs.Log("Error Occurred", $"Window positioning failed for {lines.Count} creation window(s) (re-tile pass {pass}/{TilingMath.MaxRetileAttempts}) — " + string.Join("; ", lines));
    }

    // Re-tile loop (v0.17, Task 2): every 2 s, up to 60 s total,
    // ONLY the windows still unplaced (already-placed windows keep
    // their tile and are never searched or moved again — the layout
    // is computed for the FULL batch every pass, so a retried window
    // keeps its own tile). Stops early when all are placed. A
    // built-in window closed meanwhile drops out of the pending
    // set (it is gone, not missed); an external window whose
    // process is gone stays pending until the budget ends, because
    // an exited launcher is normal — its real window may still
    // appear. placeableTotal counts only currently-visible
    // built-in windows, so a closed one cannot hold the loop open.
    // Tiling never breaks creation: everything is guarded.
    private async System.Threading.Tasks.Task RetileCreationBatchAsync(IReadOnlyList<System.Diagnostics.Process> procs, IReadOnlyList<BrowserWindow> windows, IReadOnlySet<IntPtr>? knownBefore, IReadOnlyList<string>? procLabels, TilingMath.Layout layout, HashSet<System.Diagnostics.Process> placedProcs, HashSet<IntPtr> placedHandles, Dictionary<System.Diagnostics.Process, string> missStages, Dictionary<IntPtr, string> missHandleStages, int attemptsMade, Dictionary<IntPtr, System.Drawing.Rectangle> placedRects, Dictionary<IntPtr, System.Drawing.Rectangle> seenRects)
    {
        try
        {
            var placeableTotal = procs.Count + windows.Count(w => w.IsVisible);
            while (TilingMath.ShouldKeepRetiling(placedProcs.Count + placedHandles.Count, placeableTotal, attemptsMade))
            {
                await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(TilingMath.RetileIntervalSeconds)).ConfigureAwait(false);
                (int Ok, int Fail, List<WindowTilingService.TileAttempt> Attempts, List<BrowserWindow> Visible, List<IntPtr> Handles, List<string> HandleLabels) pass = (0, 0, new List<WindowTilingService.TileAttempt>(), new List<BrowserWindow>(), new List<IntPtr>(), new List<string>());
                Dispatcher.Invoke(() =>
                {
                    try
                    {
                        var s = _settings.Current;
                        var vis = windows.Where(w => w.IsVisible).ToList();
                        var hs = vis.Select(w => new WindowInteropHelper(w).Handle).ToList();
                        var hl = vis.Select(w => "Built-in " + w.AccountEmail).ToList();
                        var r = _tiling.TileMixedDetailed(procs, hs, layout.Rows, layout.Cols, s.HorizontalSpacing, s.VerticalSpacing, s.WindowMargin, s.ScreenIndex, knownBefore, placedProcs, placedHandles, mobileRects: true, placedRects: placedRects, seenRects: seenRects);
                        pass = (r.Applied, r.Failed, r.Attempts, vis, hs, hl);
                    }
                    catch { /* pass stays empty — the loop still ends on budget */ }
                });
                attemptsMade++;
                foreach (var a in pass.Attempts)
                {
                    if (a.Placed)
                    {
                        if (a.Proc != null) { placedProcs.Add(a.Proc); missStages.Remove(a.Proc); }
                        else { placedHandles.Add(a.Handle); missHandleStages.Remove(a.Handle); }
                    }
                    else if (a.Proc != null) missStages[a.Proc] = a.FailureReason ?? TilingMath.StageUnknown;
                    else missHandleStages[a.Handle] = a.FailureReason ?? TilingMath.StageUnknown;
                }
                placeableTotal = procs.Count + pass.Visible.Count;
                var placedNow = placedProcs.Count + placedHandles.Count;
                if (pass.Ok > 0) _logs.Log("Window Layout Applied", $"Creation batch re-tile pass {attemptsMade}/{TilingMath.MaxRetileAttempts}: placed {pass.Ok} more window(s) ({placedNow}/{placeableTotal}).");
                if (pass.Fail > 0) LogMissedCreationWindows(pass.Attempts, procs, procLabels, pass.Handles, pass.HandleLabels, attemptsMade);
                if (placedNow >= placeableTotal) break;
            }
            // Final verdict after the full 60 s budget: still missing?
            var placedEnd = placedProcs.Count + placedHandles.Count;
            if (placedEnd < placeableTotal)
            {
                var parts = new List<string>();
                foreach (var p in procs.Where(p => !placedProcs.Contains(p)).ToList())
                {
                    var idx = IndexOfReadOnly(procs, p);
                    string who;
                    int pid;
                    try { pid = p.Id; } catch { pid = 0; }
                    if (procLabels != null && idx >= 0 && idx < procLabels.Count && !string.IsNullOrEmpty(procLabels[idx])) who = procLabels[idx];
                    else { string pn; try { pn = p.ProcessName; } catch { pn = "Browser"; } who = pn; }
                    parts.Add(TilingMath.DescribeMiss(who, pid, missStages.TryGetValue(p, out var st) ? st : TilingMath.StageUnknown));
                }
                foreach (var w in windows.Where(w => w.IsVisible).ToList())
                {
                    var h = new WindowInteropHelper(w).Handle;
                    if (placedHandles.Contains(h)) continue;
                    parts.Add(TilingMath.DescribeMiss("Built-in " + w.AccountEmail, 0, missHandleStages.TryGetValue(h, out var st) ? st : TilingMath.StageUnknown));
                }
                _logs.Log("Error Occurred", $"Window positioning failed for {placeableTotal - placedEnd} creation window(s) after {TilingMath.RetileWindowSeconds}s of re-tiling — still full-screen: " + string.Join("; ", parts) + ". Creation continues; use Tile Windows to place them.");
            }
        }
        catch { }
    }
    private void StopAllBrowsersBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        StopSelectedTasks();
    }

    private void StopSelectedTasks()
    {
        int stopped = 0;
        foreach (var p in _browserProcesses.Where(p => !p.HasExited).ToList()) { try { p.Kill(); stopped++; } catch { } }
        _browserProcesses.Clear();
        foreach (var w in _builtInWindows.ToList()) { try { w.Close(); stopped++; } catch { } }
        _builtInWindows.Clear();
        // v0.16 (Task 3, F2): every browser is dead — no verification
        // can be pending anymore. The pill must go Ready, not keep
        // pointing at a browser that no longer exists.
        _verification.Clear(); UpdateVerificationUi();
        _logs.Log("Browser Opened", $"Stopped {stopped} browser window(s).");
        RefreshDashboard();
    }

    // ---------- Browser options ----------
    // v0.08 (Task 4a, Firefox-first update): creation ke liye installed
    // browser (Firefox / Edge / Chrome + extension) recommended hai —
    // real browser ko Microsoft embedded browser ki tarah flag karna
    // mushkil hai. BuiltIn (WebView2) engine to Edge (Chromium) hi hai,
    // lekin embedded hone ki wajah se Microsoft kabhi-kabhi block kar
    // deta hai. Default: Firefox agar installed hai (Shoaib ke apne
    // test mein Firefox par blocking ratio kam tha — usne Firefox mein
    // account banaya, ban gaya, koi block nahi aaya; ye uska tajurba
    // hai, koi guarantee ya 90% ka waada nahi), warna Edge, warna
    // Chrome, warna BuiltIn. No 90% promise — blocking Microsoft-side
    // signals par depend karta hai.
    private string RecommendedCreateBrowser()
    {
        try
        {
            var kinds = _browsers.DetectInstalled().Select(b => b.Kind).ToList();
            // v0.38: an alias-launched browser (DuckDuckGo) is NEVER
            // the silent default for an automated create — its CDP
            // attach needs a fresh start (a running copy has no
            // debugging port) and it runs on one shared profile.
            // The user can still pick it by hand in the combo; the
            // silent default is the first non-alias browser, else
            // BuiltIn.
            kinds = kinds.Where(k => !BrowserService.IsAliasLaunchedBrowser(k)).ToList();
            if (kinds.Contains("Firefox")) return "Firefox";
            if (kinds.Contains("Edge")) return "Edge";
            if (kinds.Contains("Chrome")) return "Chrome";
            // v0.29 (Item 1): any other detected browser beats
            // BuiltIn too — named ones in canonical order, then the
            // first unknown Chromium browser in detection order.
            foreach (var k in new[] { "Brave", "Opera", "OperaGX", "Vivaldi", "Arc", "Dodo" })
                if (kinds.Contains(k)) return k;
            if (kinds.Count > 0) return kinds[0];
        }
        catch { }
        return "BuiltIn";
    }

    // v0.16 (Task 8): the built-in browser was blocked — is there an
    // installed Edge to fall back to? (Edge CDP / extension creation
    // is proven on his PC; Firefox/Chrome are NOT the fallback — the
    // recommendation order stays Firefox-first for a FRESH create,
    // this fallback is only the proven-Edge second line for a
    // built-in block.)
    private bool IsEdgeInstalled()
    {
        try { return _browsers.DetectInstalled().Any(b => b.Kind.Equals("Edge", StringComparison.OrdinalIgnoreCase)); }
        catch { return false; }
    }

    // v0.16 (Task 8): honest block reporting — the blocked log line
    // names the exact setup Microsoft saw (browser + UA version for
    // built-in + IP mode), so a block can be told apart from a bad
    // proxy or a stale UA instead of guessing afterwards.
    private static string BlockedContext(string browser, string? ipMode)
    {
        var ip = string.IsNullOrEmpty(ipMode) ? "global" : ipMode;
        if (string.Equals(browser, "BuiltIn", StringComparison.OrdinalIgnoreCase))
            return " [BuiltIn, desktop Edge UA " + BrowserWindow.EffectiveEdgeVersion + ", IP: " + ip + "]";
        return " [" + browser + ", IP: " + ip + "]";
    }

    private void ApplyRecommendedCreateBrowser()
    {
        var rec = RecommendedCreateBrowser();
        SetComboByContent(CrBrowserCombo, rec);
        SetComboByContent(BulkBrowserCombo, rec);
        UpdateFillMethodText();
    }

    // v0.40 (routing): the label that shows what will ACTUALLY run
    // for the chosen browser — the same decision OpenAccountAsync
    // makes. BuiltIn runs its own engine; an external browser runs
    // the saved fill method (CDP needs no extension, Extension
    // needs the extension installed in that profile). The user
    // reported the setting showing "Extension" while CDP seemed to
    // run — whatever the cause, this line always shows the driver
    // the next Start will use, and the watchdog (PollExtensionWatchdog)
    // shouts when the chosen method never reports back.
    private void UpdateFillMethodText()
    {
        try
        {
            if (CrFillMethodText != null)
            {
                var b = ComboText(CrBrowserCombo);
                CrFillMethodText.Text = string.IsNullOrEmpty(b) ? "" : L.T("Cr_FillMethodFmt", EffectiveFillMethodFor(b));
            }
            if (BulkFillMethodText != null)
            {
                var b = ComboText(BulkBrowserCombo);
                BulkFillMethodText.Text = string.IsNullOrEmpty(b) ? "" : L.T("Cr_FillMethodFmt", EffectiveFillMethodFor(b));
            }
        }
        catch { }
    }

    private string EffectiveFillMethodFor(string browser)
    {
        if (string.Equals(browser, "BuiltIn", StringComparison.OrdinalIgnoreCase)) return "Built-in";
        // v0.43 (Item 13): DuckDuckGo can never load the extension —
        // the form shows CDP for it whatever the setting says, so the
        // user never sees "Extension" for a browser that cannot run it.
        if (BrowserService.IsAliasLaunchedBrowser(browser)) return CdpBrowserService.FillMethodCdp;
        return string.Equals(_settings.Current.ExternalFillMethod, CdpBrowserService.FillMethodCdp, StringComparison.OrdinalIgnoreCase)
            ? CdpBrowserService.FillMethodCdp : CdpBrowserService.FillMethodExtension;
    }

    private void CrBrowserCombo_Changed(object s, SelectionChangedEventArgs e) { UpdateFillMethodText(); }
    private void BulkBrowserCombo_Changed(object s, SelectionChangedEventArgs e) { UpdateFillMethodText(); }

    // v0.08 (Task 4d): Free IP par warning — free proxies aksar Microsoft
    // blocking BARHATE hain; creation ke liye System IP ya apni proxy
    // behtar hai. "Global" means the global IP Mode setting.
    private void IpModeCombo_Changed(object s, SelectionChangedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        UpdateFreeIpWarnings();
        // v0.43 (Item 15): the IP changed, so the IP country may have
        // too — re-detect (cached per mode+proxy, so a same-mode
        // change costs nothing).
        _ = RefreshIpCountryDisplayAsync();
    }

    // v0.43 (Item 15): IP-country auto-detect — one setting mirrored
    // on the Create form, the Bulk form and Settings. The checkbox
    // handler syncs all three + saves; toggling ON clears the
    // session cache (a fresh attempt) and re-detects.
    private bool _syncingAutoDetectCountry;
    private void AutoDetectCountry_Checked(object s, RoutedEventArgs e)
    {
        if (!_initialized || _syncingAutoDetectCountry) return;
        var on = (s as CheckBox)?.IsChecked == true;
        _syncingAutoDetectCountry = true;
        try
        {
            _settings.Current.AutoDetectCountry = on;
            try { _settings.Save(); } catch { }
            if (CrAutoDetectCountry != null) CrAutoDetectCountry.IsChecked = on;
            if (BulkAutoDetectCountry != null) BulkAutoDetectCountry.IsChecked = on;
            if (SetAutoDetectCountry != null) SetAutoDetectCountry.IsChecked = on;
        }
        finally { _syncingAutoDetectCountry = false; }
        if (on)
        {
            IpCountryService.ClearCache();
            _ = RefreshIpCountryDisplayAsync();
        }
        else
        {
            CrIpCountryText.Visibility = Visibility.Collapsed;
            BulkIpCountryText.Visibility = Visibility.Collapsed;
        }
    }

    // The effective IP mode for a form: its own combo, or the global
    // setting when the combo says "Global" (same rule the proxy
    // resolver uses).
    private string EffectiveIpModeForForm(string comboMode) =>
        string.IsNullOrEmpty(comboMode) || comboMode == ProxyModes.Global ? _settings.Current.IpMode : comboMode;

    // The saved Custom (Apni) proxy as a lookup arg, with its login
    // (password from Credential Manager, never stored in settings).
    // Null arg = no usable proxy (not configured / bad format).
    private (string? Arg, string? User, string? Pass) CustomProxyForLookup()
    {
        var host = (_settings.Current.ProxyHost ?? "").Trim();
        var port = _settings.Current.ProxyPort;
        if (string.IsNullOrEmpty(host) || port <= 0) return (null, null, null);
        var proxyType = (_settings.Current.ProxyType ?? "").Trim();
        if (string.IsNullOrEmpty(proxyType)) proxyType = ProxyTypes.Http;
        var arg = ProxyService.NormalizeProxyArg(ProxyService.BuildProxyArg(host, port, proxyType));
        if (arg == null) return (null, null, null);
        var user = (_settings.Current.ProxyUsername ?? "").Trim();
        string? pass = null;
        if (!string.IsNullOrEmpty(user))
        {
            try { pass = CredentialService.Read("Proxy:" + host + ":" + user); } catch { }
        }
        return (arg, string.IsNullOrEmpty(user) ? null : user, pass);
    }

    // v0.43 (Item 15): show the detected IP country on one form and
    // set its country combo to it (so data.country carries it). A
    // manual combo change afterwards sticks until the next IP-mode
    // change / tab show — the user can always override. Never
    // blocks: a failed lookup leaves the manual country + a plain
    // message in the label.
    private async Task RefreshIpCountryDisplayAsync()
    {
        if (!_initialized) return;
        if (!_settings.Current.AutoDetectCountry)
        {
            CrIpCountryText.Visibility = Visibility.Collapsed;
            BulkIpCountryText.Visibility = Visibility.Collapsed;
            return;
        }
        await RefreshIpCountryForFormAsync(CrIpModeCombo, CrCountryCombo, CrIpCountryText);
        await RefreshIpCountryForFormAsync(BulkIpModeCombo, BulkCountryCombo, BulkIpCountryText);
    }

    private async Task RefreshIpCountryForFormAsync(ComboBox ipModeCombo, ComboBox countryCombo, TextBlock label)
    {
        var mode = EffectiveIpModeForForm(ComboText(ipModeCombo));
        string? proxyArg = null, proxyUser = null, proxyPass = null, freeCountry = null;
        if (mode == ProxyModes.Custom) (proxyArg, proxyUser, proxyPass) = CustomProxyForLookup();
        else if (mode == ProxyModes.Free) freeCountry = _settings.Current.ProxyCountry;
        var detected = await IpCountryService.DetectAsync(mode, proxyArg, proxyUser, proxyPass, freeCountry);
        // The user may have switched tabs, changed the mode again, or
        // turned the setting off while the lookup was in flight.
        if (!_initialized || !_settings.Current.AutoDetectCountry) return;
        var manual = ComboText(countryCombo);
        if (string.IsNullOrEmpty(manual)) manual = "United States";
        if (detected == null)
        {
            label.Text = mode == ProxyModes.Free
                ? L.T("IpCountry_RandomFree")
                : L.T("IpCountry_FailedFmt", manual);
            label.Visibility = Visibility.Visible;
            return;
        }
        if (detected.Note != null && detected.Note.StartsWith("unsupported:", StringComparison.OrdinalIgnoreCase))
        {
            var code = detected.Note["unsupported:".Length..];
            label.Text = L.T("IpCountry_UnsupportedFmt", code, detected.DisplayName);
        }
        else
        {
            label.Text = L.T("IpCountry_DetectedFmt", detected.DisplayName);
        }
        label.Visibility = Visibility.Visible;
        if (!string.Equals(manual, detected.DisplayName, StringComparison.OrdinalIgnoreCase))
            SetComboByContent(countryCombo, detected.DisplayName);
    }

    private void UpdateFreeIpWarnings()
    {
        try
        {
            CrFreeIpWarn.Visibility = IsFreeIpMode(ComboText(CrIpModeCombo)) ? Visibility.Visible : Visibility.Collapsed;
            BulkFreeIpWarn.Visibility = IsFreeIpMode(ComboText(BulkIpModeCombo)) ? Visibility.Visible : Visibility.Collapsed;
        }
        catch { }
    }

    private bool IsFreeIpMode(string mode) =>
        mode == ProxyModes.Free || (mode == ProxyModes.Global && _settings.Current.IpMode == ProxyModes.Free);

    private void RefreshBrowsers()
    {
        // v0.29 (Item 10, Layer A): re-binding the browser combos
        // re-measures the page — keep it where it was, for every caller.
        using var _scrollGuard = new ScrollGuard(this);
        var detected = _browsers.DetectInstalled();
        // The badge shows the REAL count (v0.05 fix: it was hardcoded "0"
        // and never updated, even when Edge/Chrome were detected).
        if (BrowserBadge != null) BrowserBadge.Text = L.T("Br_BadgeFmt", detected.Count);
        var rows = new List<BrowserRow>
        {
            // The built-in browser is always available. Its Path is a
            // hint, not a second "Always Ready" — the pill already says
            // that (v0.16 Task 2: the old code wrote the same text in
            // both columns). v0.42: it shows the 3D Orbit O app logo.
            new() { Icon = "Desktop", Name = "Built-in Browser", Path = L.T("Br_BuiltinHint"), Status = L.T("Br_AlwaysReady"), AlwaysReady = true, Logo = BrowserLogoService.GetLogo("BuiltIn"), IsDetected = true }
        };
        foreach (var b in detected)
            rows.Add(new BrowserRow { Icon = "Globe", Name = b.Name, Path = b.ExePath, Status = L.T("Br_Installed"), Logo = BrowserLogoService.GetLogo(b.Kind), IsDetected = true });
        // v0.42 (Shoaib's order, 2026-12-01): the seven logo kinds that
        // are NOT installed show as faded rows at the bottom, in
        // canonical order (Firefox, Edge, Chrome, Brave, Opera, Vivaldi,
        // DuckDuckGo) with a "Not detected" pill and an em-dash path.
        // v0.33's "no not-detected rows" rule is superseded by this —
        // the faded rows are the HTML mockup's design. The badge count
        // stays = detected count only. Kinds without a logo asset
        // (Opera GX, Arc, ...) never get a faded row — they have no
        // logo to show, and the list must not invent one.
        var detectedKinds = new HashSet<string>(detected.Select(b => b.Kind), StringComparer.OrdinalIgnoreCase);
        foreach (var kind in BrowserLogoService.LogoKinds)
        {
            if (detectedKinds.Contains(kind)) continue;
            rows.Add(new BrowserRow
            {
                Icon = "Globe",
                Name = BrowserService.DisplayNameForKind(kind),
                Path = "—",
                Status = L.T("Br_NotDetected"),
                Logo = BrowserLogoService.GetLogo(kind, detected: false),
                IsDetected = false
            });
        }
        DetectedBrowsersList.ItemsSource = rows;
        // v0.29 (Item 1): the same detection fills every browser
        // picker (Create / Bulk / Multi-Window / Add / defaults).
        RefreshBrowserCombos(detected);
    }

    // v0.29 (Item 1): every "pick a browser" combo is filled from the
    // SAME detection the Browser Options page shows — never a fixed
    // list. BuiltIn is always first; a browser that is not installed
    // never appears. The current pick survives a refresh while it is
    // still installed; otherwise Create/Bulk fall back to the
    // recommended browser and the rest to BuiltIn (or the saved
    // default when it is still installed). A failed detection leaves
    // BuiltIn-only combos (never empty), and with no browser at all
    // the Create/Bulk pages say so plainly (Cr_NoBrowserNote).
    private void RefreshBrowserCombos(List<BrowserService.InstalledBrowser>? detected = null)
    {
        try { detected ??= _browsers.DetectInstalled(); }
        catch { detected = new List<BrowserService.InstalledBrowser>(); }
        var kinds = new List<string> { "BuiltIn" };
        foreach (var b in detected)
            if (!kinds.Contains(b.Kind, StringComparer.OrdinalIgnoreCase)) kinds.Add(b.Kind);
        var recommended = RecommendedCreateBrowser();
        FillBrowserCombo(CrBrowserCombo, kinds, recommended);
        FillBrowserCombo(BulkBrowserCombo, kinds, recommended);
        FillBrowserCombo(LaunchBrowserCombo, kinds, "BuiltIn");
        FillBrowserCombo(AddBrowserCombo, kinds, "BuiltIn");
        FillBrowserCombo(DefaultBrowserCombo, kinds, _settings.Current.DefaultBrowser);
        FillBrowserCombo(SetDefaultBrowser, kinds, _settings.Current.DefaultBrowser);
        var noneDetected = detected.Count == 0;
        if (CrNoBrowserNote != null) CrNoBrowserNote.Visibility = noneDetected ? Visibility.Visible : Visibility.Collapsed;
        if (BulkNoBrowserNote != null) BulkNoBrowserNote.Visibility = noneDetected ? Visibility.Visible : Visibility.Collapsed;
        UpdateFillMethodText();
    }

    private void FillBrowserCombo(System.Windows.Controls.ComboBox cb, List<string> kinds, string fallback)
    {
        if (cb == null) return;
        var keep = ComboText(cb);
        cb.Items.Clear();
        foreach (var k in kinds) cb.Items.Add(new ComboBoxItem { Content = k });
        var pick = !string.IsNullOrEmpty(keep) && kinds.Contains(keep, StringComparer.OrdinalIgnoreCase) ? keep
            : !string.IsNullOrEmpty(fallback) && kinds.Contains(fallback, StringComparer.OrdinalIgnoreCase) ? fallback
            : "BuiltIn";
        SetComboByContent(cb, pick);
    }
    private void RefreshBrowsersBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        RefreshBrowsers(); _logs.Log("Browser Opened", "Browser detection refreshed.");
    }

    private void BrowserSaveBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        var st = _settings.Current;
        st.DefaultBrowser = ComboText(DefaultBrowserCombo);
        st.DefaultBrowserMode = ComboText(DefaultModeCombo);
        st.BrowserSeparateProfile = BrowserSeparateProfileCheck.IsChecked == true;
        st.BrowserAutoFill = BrowserAutoFillCheck.IsChecked == true;
        st.BrowserClearCookiesOnClose = BrowserClearCookiesCheck.IsChecked == true;
        st.ExternalFillMethod = ComboText(ExternalFillMethodCombo);
        try { _settings.Save(); } catch { }
        LoadSettingsIntoUi();
        _logs.Log("Application Started", "Browser options saved.");
        DialogService.Toast(L.T("Msg_SettingsSaved"));
    }

    // Extension host (Native Messaging) status + in-app registration.
    // v0.16 (Task 2): the pill is 3-state now. The old pill only knew
    // the HOST (registered / not) while the four rows below it listed
    // Edge / Chrome / Firefox / Host separately — Chrome on + Edge off
    // showed the same pill as everything on. All four registered =
    // green "Registered"; none = orange "Not registered"; anything in
    // between = blue "Partially registered".
    private void UpdateExtensionStatus()
    {
        var (chrome, edge, firefox) = NativeHostBridge.HostRegistration();
        var host = NativeHostBridge.IsHostRegistered();
        ExtChromeStatusText.Text = chrome ? L.T("Br_Registered") : L.T("Br_NotRegistered");
        ExtEdgeStatusText.Text = edge ? L.T("Br_Registered") : L.T("Br_NotRegistered");
        ExtFirefoxStatusText.Text = firefox ? L.T("Br_Registered") : L.T("Br_NotRegistered");
        ExtHostStatusText.Text = host ? L.T("Br_Registered") : L.T("Br_NotRegistered");
        int registeredCount = (chrome ? 1 : 0) + (edge ? 1 : 0) + (firefox ? 1 : 0) + (host ? 1 : 0);
        ExtStatusText.Text = registeredCount == 4 ? L.T("Br_Registered")
            : registeredCount == 0 ? L.T("Br_NotRegistered") : L.T("Br_Partial");
        ExtStatusPill.Background = registeredCount == 4 ? PillBrushes.GreenBg
            : registeredCount == 0 ? PillBrushes.OrangeBg : PillBrushes.BlueBg;
        ExtStatusText.Foreground = registeredCount == 4 ? PillBrushes.GreenFg
            : registeredCount == 0 ? PillBrushes.OrangeFg : PillBrushes.BlueFg;
        // v0.07 (Task 2): installed extension version vs the version this
        // app ships — a stale install (e.g. 0.05) is visible at a glance.
        try
        {
            var expected = "";
            if (Version.TryParse(AppVersion.Current, out var av)) expected = av.Major + "." + av.Minor + ".0";
            var manifestPath = Path.Combine(NativeHostBridge.InstalledExtensionDir, "manifest.json");
            if (!File.Exists(manifestPath))
            {
                ExtVersionText.Text = L.T("Br_ExtVersionMissing");
                ExtVersionText.Foreground = PillBrushes.OrangeFg;
            }
            else
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
                var installed = doc.RootElement.TryGetProperty("version", out var v) ? v.GetString() ?? "" : "";
                if (installed == expected)
                {
                    ExtVersionText.Text = L.T("Br_ExtVersionOkFmt", installed);
                    ExtVersionText.Foreground = PillBrushes.GreenFg;
                }
                else
                {
                    ExtVersionText.Text = L.T("Br_ExtVersionMismatchFmt", installed, expected);
                    ExtVersionText.Foreground = PillBrushes.OrangeFg;
                }
            }
        }
        catch { ExtVersionText.Text = "—"; }
        // v0.07 (Task 5): forcelist policy status.
        var (chromePolicy, edgePolicy) = ExtensionPolicyService.InstallForcelistStatus(AppVersion.Current);
        ExtPolicyStatusText.Text = (chromePolicy, edgePolicy) switch
        {
            (true, true) => L.T("Br_ExtPolicyOn"),
            (false, false) => L.T("Br_ExtPolicyOff"),
            (true, false) => L.T("Br_ExtPolicyPartialFmt", "Chrome"),
            (false, true) => L.T("Br_ExtPolicyPartialFmt", "Edge")
        };
    }

    private void ExtRegisterBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        // One click (v0.05): the extension ID is stable (manifest "key"),
        // so RegisterHost() writes the manifest + Chrome/Edge registry
        // keys with the known ID — no second Register press, no "ID not
        // known" step. On Windows the button writes directly.
        var code = NativeHostBridge.RegisterHost();
        string msg = code switch
        {
            "registered" => L.T("Ext_RegOk"),
            "windows-only" => L.T("Ext_RegWindowsOnly"),
            _ => L.T("Ext_RegFailed", code.StartsWith("failed: ") ? code["failed: ".Length..] : code)
        };
        UpdateExtensionStatus();
        _logs.Log("Application Started", "Extension host registration: " + code);
        DialogService.Show(msg, L.T("Title_ExtensionHost"), MessageBoxButton.OK, code == "registered" ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    // v0.07 (Task 5): auto-install via the ExtensionInstallForcelist
    // policy (Chrome + Edge). The browser picks it up on restart and
    // installs the .crx from the release's update manifest. Honest
    // limit: on an unmanaged personal PC Chrome/Edge ignore a
    // self-hosted forcelist — the note under the buttons says so, and
    // the manifest-reachability check below tells the user whether the
    // release assets are even published yet.
    private async void ExtAutoInstallBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        var code = ExtensionPolicyService.WriteForcelist(AppVersion.Current);
        var reachable = await IsUpdateManifestReachableAsync();
        string msg = code switch
        {
            "ok" => L.T("Br_ExtAutoInstallOk"),
            "windows-only" => L.T("Ext_RegWindowsOnly"),
            _ => L.T("Ext_RegFailed", code.StartsWith("failed: ") ? code["failed: ".Length..] : code)
        };
        if (code == "ok" && !reachable) msg += "\n\n" + L.T("Br_ExtManifestMissing");
        UpdateExtensionStatus();
        _logs.Log("Application Started", "Extension auto-install policy: " + code + ", update manifest reachable: " + reachable);
        DialogService.Show(msg, L.T("Title_ExtensionHost"), MessageBoxButton.OK, code == "ok" ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void ExtAutoRemoveBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        var code = ExtensionPolicyService.RemoveForcelist();
        UpdateExtensionStatus();
        _logs.Log("Application Started", "Extension auto-install policy removed: " + code);
        DialogService.Show(code == "ok" ? L.T("Br_ExtAutoRemoveOk") : L.T("Ext_RegFailed", code), L.T("Title_ExtensionHost"), MessageBoxButton.OK, code == "ok" ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void ExtOpenWithExtBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        // One-click fallback: open Edge/Chrome once with the extension
        // loaded (--load-extension, session-only). The browser must not
        // already be running, or the flags are ignored.
        // Firefox CANNOT load an extension from the command line (no
        // --load-extension), so it must NOT silently fall back to Edge:
        // open Firefox to the signup page and tell the user how to load
        // the .xpi temporarily (about:debugging). Firefox is the
        // recommended creation browser, so this branch matters.
        try
        {
            var kind = _settings.Current.DefaultBrowser;
            if (kind == "Firefox")
            {
                new BrowserService().OpenBrowserToUrl("Firefox", BrowserService.MicrosoftSignupUrl);
                var xpi = Path.Combine(NativeHostBridge.InstalledExtensionDir,
                    "OutlookAccountManager-Firefox-" + AppVersion.Current + ".xpi");
                _logs.Log("Application Started", "Firefox opened to signup (extension needs temporary .xpi install).");
                DialogService.Show(L.T("Br_ExtFirefoxNote", xpi), L.T("Title_BrowserOptions"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            new BrowserService().OpenBrowserWithExtension(kind);
            _logs.Log("Application Started", "Browser opened with extension loaded (" + kind + ").");
        }
        catch (Exception ex)
        {
            DialogService.Show(ex.Message, L.T("Title_BrowserOptions"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static async System.Threading.Tasks.Task<bool> IsUpdateManifestReachableAsync()
    {
        try
        {
            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            using var res = await http.GetAsync(ExtensionPolicyService.UpdateManifestUrl(AppVersion.Current));
            return res.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    // v0.19 (Item 2): opening the built-in browser marks its nav item
    // active like any page — before this, NavBuiltin was never in the
    // accent loop, so the sidebar kept showing the previous tab amber.
    private void NavBuiltin_Click(object s, RoutedEventArgs e)
    {
        // v0.20 (FORAN LOCK): the built-in browser is a function too —
        // it opens only after activation, like every other tab.
        if (!_licenseActivated && _initialized) { _ = EnsureLicensedAsync(); return; }
        ApplyNavAccent(NavBuiltin);
        OpenBuiltinBrowser();
    }

    // Opens the built-in browser for the selected account, or a blank
    // built-in window when nothing is selected.
    // v0.50 (Item 6 — "Built-in Browser opens external Edge"): the old
    // code passed the SELECTED account straight to OpenAccountAsync,
    // which honours the account's SAVED browser — so an Edge account
    // opened in Edge, not in the tool's own window. Now the open uses
    // a one-off COPY with Browser="BuiltIn" (same copy pattern as the
    // row ▾ menu + Multi-Window override), so the in-tool BrowserWindow
    // ALWAYS opens — and the saved browser is never touched (the copy
    // is never persisted; OpenAccountAsync's bookkeeping is the
    // targeted UpdateAccessInfo, which writes only LastAccessed +
    // EffectiveProfileDir). The two access fields are synced back onto
    // the real in-memory account afterwards, so the dashboard reopen
    // (v0.41 Item G) keeps using the profile dir this window ran on.
    private async void OpenBuiltinBrowser()
    {
        var a = SelectedAccounts().FirstOrDefault();
        if (a != null)
        {
            var openAs = new Account
            {
                Id = a.Id, ClientName = a.ClientName, AccountName = a.AccountName,
                Email = a.Email, BrowserProfile = a.BrowserProfile, Browser = "BuiltIn",
                Notes = a.Notes, RecoveryEmail = a.RecoveryEmail, CreatedAt = a.CreatedAt,
                LastAccessed = a.LastAccessed, Status = a.Status,
                AssignedEmulator = a.AssignedEmulator, HasStoredPassword = a.HasStoredPassword,
                HasTwoFactor = a.HasTwoFactor, EffectiveProfileDir = a.EffectiveProfileDir,
                IpMode = a.IpMode
            };
            await OpenAccountAsync(openAs, BrowserService.OutlookLoginUrl);
            a.LastAccessed = openAs.LastAccessed;
            a.EffectiveProfileDir = openAs.EffectiveProfileDir;
            return;
        }
        var blank = new Account { Email = "", Browser = "BuiltIn", BrowserProfile = "Default", Status = LoginStatus.LoginRequired };
        var proxy = await ResolveProxyArgAsync(null);
        if (proxy.FailedMode != null) DialogService.Show(ProxyFailDialogText(proxy), L.T("Title_BrowserOptions"), MessageBoxButton.OK, MessageBoxImage.Warning);
        var w = new BrowserWindow(blank, _browsers.ProfileDirFor(blank), BrowserService.OutlookLoginUrl, null, proxy);
        _builtInWindows.Add(w);
        w.Closed += (_, _) => { _builtInWindows.Remove(w); RefreshDashboard(); };
        w.Show();
    }

    private void EmuGotoBuiltinBtn_Click(object s, RoutedEventArgs e) => OpenBuiltinBrowser();
    private void EmuGotoBrowserBtn_Click(object s, RoutedEventArgs e) => ShowPage("BrowserOptions");

    // ---------- IP Mode (v0.04) ----------
    private string SelectedIpMode() => IpModeCustom.IsChecked == true ? ProxyModes.Custom
        : IpModeFree.IsChecked == true ? ProxyModes.Free : ProxyModes.System;

    // v0.25 (Item 12): HTTP (default) or SOCKS5 — the type selector
    // in the Custom panel. Index 1 is SOCKS5; anything else is HTTP.
    private string SelectedProxyType() => IpProxyTypeCombo != null && IpProxyTypeCombo.SelectedIndex == 1 ? ProxyTypes.Socks5 : ProxyTypes.Http;

    private void UpdateIpPanels()
    {
        if (IpCustomPanel == null || IpFreePanel == null) return;
        IpCustomPanel.Visibility = IpModeCustom.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        IpFreePanel.Visibility = IpModeFree.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    // Radio selection IS the choice: it is saved immediately, and the
    // matching panel (custom fields / free finder) is shown.
    private void IpMode_Checked(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        if (!_initialized) return;
        UpdateIpPanels();
        _settings.Current.IpMode = SelectedIpMode();
        try { _settings.Save(); } catch { }
        UpdateIpStatusAsync();
    }

    // Loads Browser Options from settings (called at startup and whenever
    // the Browser Options page is shown).
    private void LoadBrowserOptions()
    {
        // v0.29 (Item 10, Layer A): re-binding the Browser Options
        // controls re-measures the page — keep it where it was, for
        // every caller.
        using var _scrollGuard = new ScrollGuard(this);
        var s = _settings.Current;
        SetComboByContent(DefaultBrowserCombo, s.DefaultBrowser);
        SetComboByContent(DefaultModeCombo, s.DefaultBrowserMode);
        BrowserSeparateProfileCheck.IsChecked = s.BrowserSeparateProfile;
        BrowserAutoFillCheck.IsChecked = s.BrowserAutoFill;
        BrowserClearCookiesCheck.IsChecked = s.BrowserClearCookiesOnClose;
        SetComboByContent(ExternalFillMethodCombo, s.ExternalFillMethod);
        IpModeSystem.IsChecked = s.IpMode == ProxyModes.System;
        IpModeCustom.IsChecked = s.IpMode == ProxyModes.Custom;
        IpModeFree.IsChecked = s.IpMode == ProxyModes.Free;
        IpHostBox.Text = s.ProxyHost;
        IpPortBox.Text = s.ProxyPort > 0 ? s.ProxyPort.ToString() : "";
        IpUserBox.Text = s.ProxyUsername;
        IpProxyTypeCombo.SelectedIndex = s.ProxyType == ProxyTypes.Socks5 ? 1 : 0;
        IpCountryCombo.SelectedIndex = s.ProxyCountry switch { "US" => 1, "GB" => 2, "BD" => 3, "IN" => 4, _ => 0 };
        UpdateIpPanels();
        UpdateIpStatusAsync();
        UpdateFillMethodText();
    }

    private static void SetComboByContent(System.Windows.Controls.ComboBox cb, string? value)
    {
        if (cb == null) return;
        foreach (var item in cb.Items)
        {
            if (item is ComboBoxItem ci && string.Equals(ci.Content?.ToString(), value, StringComparison.OrdinalIgnoreCase))
            {
                cb.SelectedItem = item;
                return;
            }
        }
    }

    // v0.32: same as SetComboByContent, but the value lives in the
    // item's Tag (used by SetStartupBehaviour — its display text is a
    // localized TextBlock now, so Content is not a string anymore).
    private static void SetComboByTag(System.Windows.Controls.ComboBox cb, string? value)
    {
        if (cb == null) return;
        foreach (var item in cb.Items)
        {
            if (item is ComboBoxItem ci && string.Equals(ci.Tag as string, value, StringComparison.OrdinalIgnoreCase))
            {
                cb.SelectedItem = item;
                return;
            }
        }
    }

    // v0.32: startup behaviour values are Tags now ("Dashboard" /
    // "LastTab"). Installs saved before 0.32 hold the old hardcoded
    // Roman Urdu strings — both map, so an old setting keeps working.
    private static bool StartupIsLastTab(string? v)
        => v == "LastTab" || v == "Last open tab se khule";

    private static string NormalizeStartupBehaviour(string? v)
        => StartupIsLastTab(v) ? "LastTab" : "Dashboard";

    // The "Active IP" line shows the REAL visible IP + country, fetched
    // THROUGH the proxy (ipify + ip-api) — never just the mode name, and
    // never a false "System IP" when a proxy is failing. A stale call
    // (user switched mode mid-fetch) is dropped by the sequence guard.
    private int _ipStatusSeq;
    // v0.27 (Item 3 extension): the flagged-proxy warning dialog
    // shows at most once per session (the log line fires every time
    // the flagged proxy is resolved — the dialog would nag on every
    // create otherwise).
    private bool _proxyFlaggedWarned;
    // v0.27 (Item 5): the block pop-up throttle — one pop-up per
    // block EVENT, never a stack: at most one every 30 minutes (a
    // batch blocking twice, or an immediate retry blocking again,
    // does not re-pop). Separate from the daily tip: a block pops
    // even if the tip already showed today.
    private DateTime _blockedVpnPopupLastShownUtc = DateTime.MinValue;
    private async void UpdateIpStatusAsync()
    {
        if (IpActiveText == null) return;
        var seq = ++_ipStatusSeq;
        var s = _settings.Current;
        string? proxyArg = null;
        string? proxyUser = null;
        string? proxyPass = null;
        string modeName;
        if (s.IpMode == ProxyModes.Custom)
        {
            if (string.IsNullOrEmpty(s.ProxyHost) || s.ProxyPort <= 0)
            {
                IpActiveText.Text = L.T("Ip_ActiveSystem");
                IpActiveText.Foreground = (System.Windows.Media.Brush)FindResource("MutedBrush");
                return;
            }
            proxyUser = s.ProxyUsername.Trim();
            if (!string.IsNullOrEmpty(proxyUser))
            {
                try { proxyPass = CredentialService.Read("Proxy:" + s.ProxyHost + ":" + proxyUser); } catch { }
            }
            proxyArg = ProxyService.BuildProxyArg(s.ProxyHost, s.ProxyPort, s.ProxyType);
            modeName = L.T("Ip_Custom");
        }
        else if (s.IpMode == ProxyModes.Free)
        {
            if (string.IsNullOrEmpty(s.LastFreeProxy))
            {
                IpActiveText.Text = L.T("Ip_NeedFetch");
                IpActiveText.Foreground = (System.Windows.Media.Brush)FindResource("MutedBrush");
                return;
            }
            proxyArg = s.LastFreeProxy.Trim();
            modeName = ProxyService.CountryName(s.LastFreeProxyCountry);
        }
        else
        {
            // System IP: still verify the real visible IP (no proxy).
            proxyArg = null;
            modeName = L.T("Ip_System");
        }
        IpActiveText.Text = L.T("Ip_Verifying");
        IpActiveText.Foreground = (System.Windows.Media.Brush)FindResource("MutedBrush");
        if (s.IpMode == ProxyModes.Custom && s.ProxyType == ProxyTypes.Socks5)
        {
            // v0.25 (Item 12): HttpClient cannot fetch ipify through
            // SOCKS, so the SOCKS handshake test IS the liveness
            // proof here — the visible IP is the proxy itself.
            var socksAlive = await ProxyService.TestProxyAsync(new ProxyEndpoint(s.ProxyHost, s.ProxyPort, ""), proxyUser, proxyPass, proxyType: ProxyTypes.Socks5, probeUrl: "https://signup.live.com/");
            if (seq != _ipStatusSeq) return; // stale — the user switched mode
            if (!socksAlive)
            {
                IpActiveText.Text = L.T("Ip_ProxyDead");
                IpActiveText.Foreground = (System.Windows.Media.Brush)FindResource("RedBrush");
                return;
            }
            IpActiveText.Text = L.T("Ip_ActiveFmt", s.ProxyHost + ":" + s.ProxyPort, "SOCKS5");
            IpActiveText.Foreground = (System.Windows.Media.Brush)FindResource("MutedBrush");
            return;
        }
        var seen = await ProxyService.GetVisibleIpAsync(proxyArg, proxyUser, proxyPass);
        if (seq != _ipStatusSeq) return; // stale — the user switched mode
        if (seen == null)
        {
            if (s.IpMode == ProxyModes.System) { IpActiveText.Text = L.T("Ip_ActiveSystem"); return; }
            IpActiveText.Text = L.T("Ip_ProxyDead");
            IpActiveText.Foreground = (System.Windows.Media.Brush)FindResource("RedBrush");
            return;
        }
        IpActiveText.Text = L.T("Ip_ActiveFmt", seen.Value.Ip, string.IsNullOrEmpty(seen.Value.Country) ? modeName : seen.Value.Country);
        IpActiveText.Foreground = (System.Windows.Media.Brush)FindResource("MutedBrush");
    }

    private void IpSaveBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        var mode = SelectedIpMode();
        var host = IpHostBox.Text.Trim();
        var port = 0;
        if (mode == ProxyModes.Custom)
        {
            if (string.IsNullOrEmpty(host) || !int.TryParse(IpPortBox.Text.Trim(), out port) || port <= 0 || port > 65535)
            {
                DialogService.Show(L.T("Ip_Invalid"), L.T("Title_BrowserOptions"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }
        else int.TryParse(IpPortBox.Text.Trim(), out port);
        var user = IpUserBox.Text.Trim();
        var pass = IpProxyPassword();
        // v0.25 (Item 12): the password box is always empty on load
        // (passwords are never shown) — saving a NEW host without
        // re-typing the password used to orphan the credential under
        // the OLD host, so the new proxy 407'd and fell back to
        // System IP with no hint why. Carry the old host's
        // credential forward when the field was left untouched.
        var oldHost = (_settings.Current.ProxyHost ?? "").Trim();
        var proxyType = SelectedProxyType();
        _settings.Current.IpMode = mode;
        _settings.Current.ProxyHost = host;
        _settings.Current.ProxyPort = port;
        _settings.Current.ProxyUsername = user;
        _settings.Current.ProxyType = proxyType;
        try { _settings.Save(); } catch (Exception ex) { DialogService.Show(L.T("Msg_SettingsFailed", ex.Message), L.T("Title_SettingsError"), MessageBoxButton.OK, MessageBoxImage.Error); return; }
        // Proxy password: Windows Credential Manager only, never settings/logs.
        var passwordSaved = false;
        if (mode == ProxyModes.Custom && !string.IsNullOrEmpty(user) && !string.IsNullOrEmpty(pass))
        {
            try { CredentialService.Save("Proxy:" + host + ":" + user, pass); passwordSaved = true; } catch { }
        }
        else if (mode == ProxyModes.Custom && !string.IsNullOrEmpty(user) && string.IsNullOrEmpty(pass)
            && !string.IsNullOrEmpty(oldHost) && !string.Equals(oldHost, host, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var carried = CredentialService.Read("Proxy:" + oldHost + ":" + user);
                if (!string.IsNullOrEmpty(carried))
                {
                    CredentialService.Save("Proxy:" + host + ":" + user, carried);
                    passwordSaved = true;
                    _logs.Log("Application Started", "Proxy password carried over from " + oldHost + " to " + host + " (host changed, password field left empty).");
                }
            }
            catch { }
        }
        var passwordKnown = passwordSaved;
        if (mode == ProxyModes.Custom && !string.IsNullOrEmpty(user) && !passwordKnown)
        {
            try { passwordKnown = !string.IsNullOrEmpty(CredentialService.Read("Proxy:" + host + ":" + user)); } catch { }
        }
        if (mode == ProxyModes.Custom && !string.IsNullOrEmpty(user) && !passwordKnown)
        {
            // No credential exists for this host+user — the proxy WILL
            // 407 at the next open. Say so now instead of failing
            // silently there.
            IpCustomResultText.Text = L.T("Ip_NoProxyPassWarn");
        }
        else if (mode == ProxyModes.Custom && proxyType == ProxyTypes.Socks5 && !string.IsNullOrEmpty(user))
        {
            // Chromium cannot log in to a SOCKS5 proxy (no flag, no
            // prompt) — Firefox can (it asks once and remembers).
            IpCustomResultText.Text = L.T("Ip_SocksAuthNote");
        }
        else IpCustomResultText.Text = L.T("Ip_Saved");
        _logs.Log("Application Started", "IP Mode saved: " + mode + (mode == ProxyModes.Custom ? " (" + host + ":" + port + ")" : ""));
        UpdateIpStatusAsync();
    }

    private string IpProxyPassword() => IpPassVisible.Visibility == Visibility.Visible ? IpPassVisible.Text : IpPassBox.Password;

    private void IpEyeBtn_Click(object s, RoutedEventArgs e) => TogglePasswordVisibility(IpPassBox, IpPassVisible, IpEyeBtn);

    private async void IpTestBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        var host = IpHostBox.Text.Trim();
        if (string.IsNullOrEmpty(host) || !int.TryParse(IpPortBox.Text.Trim(), out var port) || port <= 0)
        {
            DialogService.Show(L.T("Ip_Invalid"), L.T("Title_BrowserOptions"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        IpTestBtn.IsEnabled = false;
        IpCustomResultText.Text = L.T("Ip_Testing");
        var user = IpUserBox.Text.Trim();
        // Field empty + saved credential exists -> use the saved password.
        var pass = IpProxyPassword();
        if (string.IsNullOrEmpty(pass) && !string.IsNullOrEmpty(user))
        {
            try { pass = CredentialService.Read("Proxy:" + host + ":" + user) ?? ""; } catch { pass = ""; }
        }
        var ok = await ProxyService.TestProxyAsync(
            new ProxyEndpoint(host, port, ""),
            string.IsNullOrEmpty(user) ? null : user,
            string.IsNullOrEmpty(user) || string.IsNullOrEmpty(pass) ? null : pass,
            proxyType: SelectedProxyType());
        IpTestBtn.IsEnabled = true;
        IpCustomResultText.Text = ok
            ? L.T("Ip_TestOk", host + ":" + port, L.T("Ip_Custom"))
            : L.T("Ip_TestFail", host + ":" + port);
    }

    private async void IpFindFreeBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        IpFindFreeBtn.IsEnabled = false;
        IpFreeResultText.Text = L.T("Ip_FreeFetching");
        var country = IpCountryCombo.SelectedIndex switch { 1 => "US", 2 => "GB", 3 => "BD", 4 => "IN", _ => "Random" };
        var found = await ProxyService.GetWorkingFreeProxyAsync(country);
        IpFindFreeBtn.IsEnabled = true;
        if (found == null)
        {
            IpFreeResultText.Text = L.T("Ip_FreeNone");
            _logs.Log("Application Started", "Free IP: no working proxy found for " + country + " — fell back to System IP.");
            UpdateIpStatusAsync();
            return;
        }
        _settings.Current.LastFreeProxy = found.Host + ":" + found.Port;
        _settings.Current.LastFreeProxyCountry = found.Country;
        _settings.Current.ProxyCountry = country;
        try { _settings.Save(); } catch { }
        IpFreeResultText.Text = L.T("Ip_TestOk", found.Host + ":" + found.Port, ProxyService.CountryName(found.Country));
        _logs.Log("Application Started", $"Free IP: working proxy {found.Host}:{found.Port} ({found.Country}).");
        UpdateIpStatusAsync();
    }

    // ---------- Mobile Tab (Coming Soon — v0.26) ----------
    // The heavy Android emulator is gone. The Mobile Tab page is a
    // placeholder (device picker + URL bar + 390x844 phone-frame
    // preview under a Coming Soon overlay) until the lightweight
    // mobile view goes live. These two buttons just navigate.
    private void MobGotoBuiltinBtn_Click(object s, RoutedEventArgs e) => OpenBuiltinBrowser();
    private void MobGotoBrowserBtn_Click(object s, RoutedEventArgs e) => ShowPage("BrowserOptions");
    // ---------- Password show / hide (PasswordBox + overlay TextBox swap) ----------
    private string GetAddPassword() => AddPasswordVisible.Visibility == Visibility.Visible ? AddPasswordVisible.Text : AddPassword.Password;
    private void SetAddPassword(string p) { AddPassword.Password = p; AddPasswordVisible.Text = p; }
    private string GetCrPassword() => CrPasswordVisible.Visibility == Visibility.Visible ? CrPasswordVisible.Text : CrPassword.Password;
    private void SetCrPassword(string p) { CrPassword.Password = p; CrPasswordVisible.Text = p; }
    private string GetDashCrPassword() => DashCrPasswordVisible.Visibility == Visibility.Visible ? DashCrPasswordVisible.Text : DashCrPassword.Password;
    private void SetDashCrPassword(string p) { DashCrPassword.Password = p; DashCrPasswordVisible.Text = p; }
    // v0.16 Task 1 — eye buttons hold two drawn Paths (GeoEye /
    // GeoEyeSlash); toggle swaps their Visibility, never a font glyph.
    // v0.42: the eye buttons are MiniButtons now — Content is a Grid
    // [icon Grid (2 Paths), "Show"/"Hide" TextBlock]. The icon swap
    // touches only the inner icon Grid's two children; the label
    // flips Show<->Hide. The old 2-Path direct shape still works as
    // a fallback (any button whose Content Grid holds the two Paths
    // directly).
    private void SetEyeState(Button eye, bool passwordVisible)
    {
        if (eye.Content is not Grid grid || grid.Children.Count < 2) return;
        if (grid.Children[0] is Grid iconGrid && iconGrid.Children.Count >= 2)
        {
            iconGrid.Children[0].Visibility = passwordVisible ? Visibility.Collapsed : Visibility.Visible;
            iconGrid.Children[1].Visibility = passwordVisible ? Visibility.Visible : Visibility.Collapsed;
            if (grid.Children[1] is TextBlock label)
                label.Text = L.T(passwordVisible ? "F_Hide" : "F_Show");
            return;
        }
        grid.Children[0].Visibility = passwordVisible ? Visibility.Collapsed : Visibility.Visible;
        grid.Children[1].Visibility = passwordVisible ? Visibility.Visible : Visibility.Collapsed;
    }
    private void ResetPasswordVisibility(PasswordBox pb, TextBox tb, Button eye)
    {
        tb.Visibility = Visibility.Collapsed; pb.Visibility = Visibility.Visible; SetEyeState(eye, false);
    }
    private void TogglePasswordVisibility(PasswordBox pb, TextBox tb, Button eye)
    {
        if (tb.Visibility == Visibility.Visible)
        {
            pb.Password = tb.Text;
            tb.Visibility = Visibility.Collapsed; pb.Visibility = Visibility.Visible;
            SetEyeState(eye, false); pb.Focus();
        }
        else
        {
            tb.Text = pb.Password;
            pb.Visibility = Visibility.Collapsed; tb.Visibility = Visibility.Visible;
            SetEyeState(eye, true); tb.Focus();
        }
    }
    private void AddEyeBtn_Click(object s, RoutedEventArgs e) => TogglePasswordVisibility(AddPassword, AddPasswordVisible, AddEyeBtn);
    private void CrEyeBtn_Click(object s, RoutedEventArgs e) => TogglePasswordVisibility(CrPassword, CrPasswordVisible, CrEyeBtn);
    private void DashCrEyeBtn_Click(object s, RoutedEventArgs e) => TogglePasswordVisibility(DashCrPassword, DashCrPasswordVisible, DashCrEyeBtn);
    private void BulkEyeBtn_Click(object s, RoutedEventArgs e) => TogglePasswordVisibility(BulkPassword, BulkPasswordVisible, BulkEyeBtn);
    private void BulkGenPassBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        var pwd = BrowserService.GenerateSecurePassword();
        BulkPassword.Password = pwd; BulkPasswordVisible.Text = pwd;
        DialogService.Toast(L.T("Msg_PasswordGenerated"));
    }
    private void BulkUsername_TextChanged(object s, TextChangedEventArgs e)
    {
        if (BulkEmailPreview == null) return;
        NormalizeUsernameBox(BulkUsername);
        var u = UsernameFromFullEmail(BulkUsername.Text);
        if (string.IsNullOrEmpty(u)) { BulkEmailPreview.Text = L.T("Prev_Empty"); BulkEmailPreview.Foreground = (System.Windows.Media.Brush)FindResource("MutedBrush"); return; }
        BulkEmailPreview.Text = IsValidUsername(u) ? L.T("Prev_EmailFmt", u) : L.T("Prev_Invalid");
        BulkEmailPreview.Foreground = IsValidUsername(u)
            ? (System.Windows.Media.Brush)FindResource("GreenBrush")
            : (System.Windows.Media.Brush)FindResource("RedBrush");
    }

    // ---------- Create account (assisted, official page only) ----------
    // The username is a PLAIN name only — no country suffix, no ".usa".
    // The country selector drives ONLY the first/last name suggestions.
    // Full email is always username + "@outlook.com".
    private static readonly Dictionary<string, (string[] First, string[] Last)> CountryNames = new()
    {
        ["USA"] = (new[] { "James", "Mary", "John", "Patricia", "Robert", "Jennifer", "Michael", "Linda", "William", "Elizabeth", "David", "Barbara", "Richard", "Susan", "Joseph", "Jessica" },
                   new[] { "Smith", "Johnson", "Williams", "Brown", "Jones", "Garcia", "Miller", "Davis", "Rodriguez", "Martinez", "Hernandez", "Lopez", "Gonzalez", "Wilson", "Anderson", "Thomas" }),
        // v0.44 (Item 8): full-name keys — the combos now offer the full
        // names Microsoft's form shows. The "USA"/"UK" keys stay for
        // stored values (settings.json / old BulkEntry.Country).
        ["United States"] = (new[] { "James", "Mary", "John", "Patricia", "Robert", "Jennifer", "Michael", "Linda", "William", "Elizabeth", "David", "Barbara", "Richard", "Susan", "Joseph", "Jessica" },
                   new[] { "Smith", "Johnson", "Williams", "Brown", "Jones", "Garcia", "Miller", "Davis", "Rodriguez", "Martinez", "Hernandez", "Lopez", "Gonzalez", "Wilson", "Anderson", "Thomas" }),
        ["UK"] = (new[] { "Oliver", "Amelia", "George", "Isla", "Harry", "Ava", "Jack", "Grace", "Charlie", "Freya", "Thomas", "Ivy", "William", "Ella", "James", "Mia" },
                  new[] { "Smith", "Jones", "Taylor", "Brown", "Williams", "Wilson", "Johnson", "Davies", "Robinson", "Wright", "Thompson", "White", "Walker", "Harris", "Martin", "Clarke" }),
        ["United Kingdom"] = (new[] { "Oliver", "Amelia", "George", "Isla", "Harry", "Ava", "Jack", "Grace", "Charlie", "Freya", "Thomas", "Ivy", "William", "Ella", "James", "Mia" },
                  new[] { "Smith", "Jones", "Taylor", "Brown", "Williams", "Wilson", "Johnson", "Davies", "Robinson", "Wright", "Thompson", "White", "Walker", "Harris", "Martin", "Clarke" }),
        ["Canada"] = (new[] { "Liam", "Emma", "Noah", "Olivia", "Lucas", "Ava", "Ethan", "Sophia", "Mason", "Isabella", "Logan", "Mia", "James", "Charlotte", "Benjamin", "Amelia" },
                    new[] { "Smith", "Brown", "Tremblay", "Martin", "Roy", "Wilson", "MacDonald", "Gagnon", "Taylor", "Johnson", "White", "Anderson", "Thompson", "Clark", "Harris", "Lewis" }),
        ["Australia"] = (new[] { "Oliver", "Charlotte", "Jack", "Amelia", "William", "Olivia", "James", "Isla", "Henry", "Mia", "Thomas", "Grace", "Leo", "Ruby", "George", "Evie" },
                       new[] { "Smith", "Jones", "Williams", "Brown", "Wilson", "Taylor", "Johnson", "White", "Martin", "Anderson", "Thomas", "Walker", "Harris", "Lee", "Clark", "Hall" }),
        ["Ireland"] = (new[] { "Jack", "Emily", "James", "Sophie", "Daniel", "Grace", "Conor", "Aoife", "Sean", "Ella", "Liam", "Chloe", "Ryan", "Lucy", "Adam", "Katie" },
                     new[] { "Murphy", "Kelly", "Byrne", "Ryan", "O'Brien", "Walsh", "O'Connor", "Doyle", "McCarthy", "O'Sullivan", "Kennedy", "Lynch", "Murray", "Quinn", "Moore", "Fitzgerald" }),
        ["New Zealand"] = (new[] { "Oliver", "Charlotte", "James", "Olivia", "William", "Amelia", "George", "Isla", "Henry", "Ava", "Leo", "Mia", "Jack", "Sophia", "Thomas", "Grace" },
                          new[] { "Smith", "Jones", "Williams", "Brown", "Taylor", "Wilson", "Johnson", "White", "Martin", "Anderson", "Thompson", "Nguyen", "Clark", "Harris", "Walker", "Lee" }),
    };

    private static bool IsValidUsername(string u)
    {
        if (u.Length < 1 || u.Length > 64) return false;
        if (u.StartsWith(".") || u.EndsWith(".") || u.Contains("..")) return false;
        return u.All(c => char.IsLetterOrDigit(c) || c == '.' || c == '_' || c == '-');
    }

    // v0.07 username format: firstname+lastname (letters/digits only —
    // NO separator between the names, no dot/dash/underscore) + random
    // 2 digits, e.g. emmawilson05. Outlook rules: starts with a letter,
    // max 64 chars. Manual entry may still contain dots (validation
    // above stays permissive) — generation never produces them.
    private static string SanitizeNamePart(string? s) =>
        new string((s ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    private static string BuildUsername(string first, string last)
    {
        var baseName = SanitizeNamePart(first) + SanitizeNamePart(last);
        if (string.IsNullOrEmpty(baseName) || !char.IsLetter(baseName[0])) baseName = "user" + baseName;
        if (baseName.Length > 62) baseName = baseName[..62];
        // v0.09 (Task 6): the number suffix is 2-4 digits, NEVER 5+
        // (random length each time — e.g. 05, 454, 264).
        return baseName + Random.Shared.Next(0, 3) switch
        {
            0 => Random.Shared.Next(0, 100).ToString("D2"),
            1 => Random.Shared.Next(100, 1000).ToString(),
            _ => Random.Shared.Next(1000, 10000).ToString()
        };
    }

    // Queue uniqueness (v0.07, Task 6): a username that is already queued
    // gets fresh random digits until it is unique (max 10 tries) instead
    // of blocking the add with an error. `exclude` is the entry being
    // regenerated (its own old username must not count as a collision).
    private string MakeUniqueQueueUsername(string username, BulkEntry? exclude = null)
    {
        var candidate = username;
        for (int i = 0; i < 10; i++)
        {
            if (!_bulkQueue.Any(b => !ReferenceEquals(b, exclude) &&
                b.Username.Equals(candidate, StringComparison.OrdinalIgnoreCase)))
                return candidate;
            var stem = candidate.TrimEnd("0123456789".ToCharArray());
            if (string.IsNullOrEmpty(stem) || !char.IsLetter(stem[0])) stem = "user";
            if (stem.Length > 62) stem = stem[..62];
            candidate = stem + Random.Shared.Next(0, 100).ToString("D2");
        }
        // v0.09 (Task 6): the fallback used to APPEND 3 digits to a
        // candidate that already ended in 2 digits — 5 trailing digits
        // (the jenniferjohnson87532 bug). Strip first, then append.
        var fallbackStem = candidate.TrimEnd("0123456789".ToCharArray());
        if (string.IsNullOrEmpty(fallbackStem) || !char.IsLetter(fallbackStem[0])) fallbackStem = "user";
        if (fallbackStem.Length > 61) fallbackStem = fallbackStem[..61];
        return fallbackStem + Random.Shared.Next(100, 1000).ToString();
    }

    // Full-email fields (v0.05): the Create / Bulk / Dashboard forms hold
    // the FULL address (username + "@outlook.com"); the username part is
    // stripped only where the signup page / record needs it.
    private static string UsernameFromFullEmail(string? v) => (v ?? "").Trim().Split('@')[0].Trim();
    private static string FullEmailFromUsername(string u) => u.Trim() + "@outlook.com";

    // Live full-email normalization (v0.09, Task 3): as soon as the
    // username part is valid, the box shows the FULL address
    // (username@outlook.com) with the caret kept at the end of the
    // username part, so typing continues before "@outlook.com".
    // Empty/invalid text is left alone; the guard stops the TextChanged
    // loop when Text is set here. LostFocus normalization still runs
    // as a backstop.
    private bool _usernameNormalizing;
    private void NormalizeUsernameBox(TextBox box)
    {
        if (box == null || _usernameNormalizing) return;
        var u = UsernameFromFullEmail(box.Text);
        if (string.IsNullOrEmpty(u) || !IsValidUsername(u)) return;
        var full = FullEmailFromUsername(u);
        if (box.Text == full) return;
        _usernameNormalizing = true;
        try { box.Text = full; box.CaretIndex = Math.Min(u.Length, box.Text.Length); }
        finally { _usernameNormalizing = false; }
    }

    // LostFocus: a bare username gets "@outlook.com" appended, so the field
    // always holds the full address (v0.05).
    private void CrUsername_LostFocus(object s, RoutedEventArgs e)
    {
        var u = UsernameFromFullEmail(CrUsername.Text);
        if (!string.IsNullOrEmpty(u) && IsValidUsername(u)) CrUsername.Text = FullEmailFromUsername(u);
    }
    private void BulkUsername_LostFocus(object s, RoutedEventArgs e)
    {
        var u = UsernameFromFullEmail(BulkUsername.Text);
        if (!string.IsNullOrEmpty(u) && IsValidUsername(u)) BulkUsername.Text = FullEmailFromUsername(u);
    }
    private void DashCrUsername_LostFocus(object s, RoutedEventArgs e)
    {
        var u = UsernameFromFullEmail(DashCrUsername.Text);
        if (!string.IsNullOrEmpty(u) && IsValidUsername(u)) DashCrUsername.Text = FullEmailFromUsername(u);
    }

    // Random valid 18+ date of birth (v0.05): age 18-45, a real calendar
    // date (built from a day offset, so Feb 30 can never happen).
    // v0.36 (his order, 2026-11-30): the YEAR must be 2004 or earlier
    // ("2005 se neeche") — the range is now age 22-45 (1981-2004),
    // still 18+ as required. ONE generation site: single Create,
    // bulk, dashboard Quick Create, name picker and regen buttons all
    // call this function, so the range applies everywhere (parity).
    private static DateTime RandomDob18Plus()
    {
        var today = DateTime.Today;
        var min = today.AddYears(-45);
        var max = today.AddYears(-22);
        return min.AddDays(Random.Shared.Next((max - min).Days + 1));
    }
    private void CrDobRegenBtn_Click(object s, RoutedEventArgs e) => CrDob.SelectedDate = RandomDob18Plus();
    private void BulkDobRegenBtn_Click(object s, RoutedEventArgs e) => BulkDob.SelectedDate = RandomDob18Plus();
    private void DashCrDobRegenBtn_Click(object s, RoutedEventArgs e) => DashCrDob.SelectedDate = RandomDob18Plus();

    private void UpdateCrEmailPreview()
    {
        if (CrUsername == null || CrEmailPreview == null) return;
        var u = UsernameFromFullEmail(CrUsername.Text);
        if (string.IsNullOrEmpty(u))
        {
            CrEmailPreview.Text = L.T("Prev_Empty");
            CrEmailPreview.Foreground = (System.Windows.Media.Brush)FindResource("MutedBrush");
            return;
        }
        if (!IsValidUsername(u))
        {
            CrEmailPreview.Text = L.T("Prev_Invalid");
            CrEmailPreview.Foreground = (System.Windows.Media.Brush)FindResource("RedBrush");
            return;
        }
        CrEmailPreview.Text = L.T("Prev_EmailFmt", u);
        CrEmailPreview.Foreground = (System.Windows.Media.Brush)FindResource("GreenBrush");
    }

    private void CrUsername_TextChanged(object s, TextChangedEventArgs e)
    {
        NormalizeUsernameBox(CrUsername);
        UpdateCrEmailPreview();
    }

    private void CrCountryCombo_Changed(object s, SelectionChangedEventArgs e)
    {
        if (!_initialized) return;
        CrCountryHint.Text = ComboText(CrCountryCombo) switch
        {
            "UK" => L.T("Hint_UK"),
            "United Kingdom" => L.T("Hint_UK"),
            "Canada" => L.T("Hint_Canada"),
            "Australia" => L.T("Hint_Australia"),
            "Ireland" => L.T("Hint_Ireland"),
            "New Zealand" => L.T("Hint_NZ"),
            _ => L.T("Hint_USA")
        };
        SuggestNames(force: false);
    }

    private void CrSuggestNamesBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        SuggestNames(force: true);
    }

    private void SuggestNames(bool force)
    {
        var country = ComboText(CrCountryCombo);
        if (string.IsNullOrEmpty(country)) country = "United States";
        if (!CountryNames.TryGetValue(country, out var names)) names = CountryNames["United States"];
        var rnd = Random.Shared;
        if (force || string.IsNullOrWhiteSpace(CrFirstName.Text)) CrFirstName.Text = names.First[rnd.Next(names.First.Length)];
        if (force || string.IsNullOrWhiteSpace(CrLastName.Text)) CrLastName.Text = names.Last[rnd.Next(names.Last.Length)];
        // v0.07 (Task 6 parity): an explicit Generate always regenerates
        // the username too — never leave a stale email behind when the
        // names changed. Country change (force:false) only fills empties.
        if (force || string.IsNullOrWhiteSpace(CrUsername.Text))
            CrUsername.Text = FullEmailFromUsername(BuildUsername(CrFirstName.Text, CrLastName.Text));
        if (force) CrDob.SelectedDate = RandomDob18Plus();
        UpdateCrEmailPreview();
    }

    private void CrGenerateBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        var pwd = BrowserService.GenerateSecurePassword();
        SetCrPassword(pwd);
        DialogService.Toast(L.T("Msg_PasswordGenerated"));
    }

    // Generates a fresh username from first+last (v0.07 format:
    // firstname+lastname + random 2 digits, no separator) — always a
    // NEW username, never the stale one.
    private void CrGenUserBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        if (string.IsNullOrWhiteSpace(CrFirstName.Text) || string.IsNullOrWhiteSpace(CrLastName.Text))
        { DialogService.Show(L.T("Msg_MissingName"), L.T("Title_MissingName"), MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        CrUsername.Text = FullEmailFromUsername(BuildUsername(CrFirstName.Text, CrLastName.Text));
        UpdateCrEmailPreview();
    }

    // Opens the official signup page for one account (single or bulk).
    // In the Built-in browser the fields are auto-filled; in an external
    // browser the page just opens and the user types. NOTE: this does NOT
    // set WaitingCaptcha — the fill engine raises FillChallenge only when
    // it REALLY sees a challenge (the old code set it immediately, which
    // was wrong). FillFinished / FillUsernameAccepted are hooked below.
    // isBulk (v0.14): bulk rows save themselves via StartBulkEntry's own
    // FillFinished handler (SaveBulkEntry) - the shared handler here must
    // NOT also auto-save, or the account would be inserted twice (the
    // duplicate guard would swallow the second insert, but the status
    // text / toast would still be wrong). Single creates auto-save here.
    private async Task<(BrowserWindow? Window, CdpBrowserService? Cdp)> StartSignupAsync(BrowserFillData fill, string displayName, string browser, string? ipModeOverride = null, ResolvedProxy? resolvedProxy = null, bool proxyResolved = false, bool warnOnFreeFailure = true, bool isBulk = false, BulkEntry? bulkEntry = null, bool freshProfile = false)
    {
        var email = UsernameFromFullEmail(fill.Username) + "@outlook.com";
        fill.Email = email;
        // Effective email for the auto-save: a taken username retried with
        // a free variant (FillUsernameAccepted) changes the real account.
        var effectiveEmail = email;
        var temp = new Account { Email = email, BrowserProfile = "Signup", Browser = browser, AccountName = displayName };
        var (window, cdp) = await OpenAccountAsync(temp, BrowserService.MicrosoftSignupUrl, fill, ipModeOverride, false, resolvedProxy, proxyResolved, warnOnFreeFailure, freshProfile: freshProfile);
        if (window != null)
        {
            // The fill engine reports a REAL challenge only (never set
            // immediately — that was the 0.03 bug). Kind mapping is
            // VerificationService.StateForKind (v0.16 Task 3, F3):
            // "recovery"/"presshold"/"taken" are their own states now,
            // not all "CAPTCHA". Tracked per email (F7), so a second
            // window's pause does not erase this one.
            window.FillChallenge += (_, ev) =>
            {
                RequireVerification(VerificationService.StateForKind(ev.Kind), ev.Email);
                // v0.43 (Item 10): DOB Next stuck after 3 tries — log
                // the pause with the account's email (the pill shows
                // the guidance via Verify_DobNext).
                if (ev.Kind == "dobnext") _logs.Log("Error Occurred", L.T("Log_DobNextFmt", ev.Email));
                // v0.50 (Item 9): the notice is showing but its OK
                // button could not be found — the pill shows the
                // guidance via Verify_Notice; the diag is logged by
                // the NoticeNoButton handler below.
                else if (ev.Kind == "notice") _logs.Log("Error Occurred", $"Notice par OK button nahi mila ({ev.Email}) — notice ka OK khud click karein.");
                // v0.51 (Item 3): every OTHER pause kind gets a log
                // line too — a silent OTP / phone / captcha pause used
                // to leave the Logs dead for minutes (v0.50 live).
                else LogPauseOnce("Account Creation Paused", ev.Email, ev.Kind);
            };
            // A taken username was retried with a free variant: update the
            // record / queue entry / form from the accepted variant.
            window.FillUsernameAccepted += (_, ev) =>
            {
                effectiveEmail = ev.Username + "@outlook.com";
                ApplyAcceptedUsername(ev.OriginalEmail, ev.Username);
                // v0.44 (Item 10): the window's reporting email follows
                // the rename — its 2FA events must carry the effective
                // email, or the key / recovery code are saved under the
                // launch email and the export reads empty columns.
                window.UpdateEmail(effectiveEmail);
            };
            // Microsoft refused this signup (v0.08): record the outcome
            // (created / blocked + page error) — never a bypass. The
            // flow is dead, so its pause leaves with it (v0.16 Task 3,
            // F2 — the old handler left the pill Paused forever).
            // v0.16 (Task 8): a built-in block ALSO falls back to
            // installed Edge (single creates only — bulk rows have
            // their own fallback in StartBulkEntry, so this must not
            // run for isBulk or the entry would fall back twice).
            // v0.18 (Item 2, reworded v0.50 — MANUAL DOB): the DOB
            // page has a problem (country would not fill / DOB page
            // stuck) — log the engine's reason like the extension's
            // dobFailed marker (PollDobFailed). NOT terminal: the user
            // types the DOB on the page and the flow resumes by itself.
            window.FillDobFailed += (_, ev) =>
            {
                _logs.Log("Error Occurred", $"DOB page par masla hai ({ev.Email}): {ev.Reason} — DOB page par khud bhar dein, fill uske baad khud resume hoga.");
                // v0.36: the DOB step's trail (month/day/year picked,
                // verify, re-drive) — shows in Logs where it stopped.
                if (!string.IsNullOrEmpty(ev.DobLog)) _logs.Log("Info", $"DOB: {ev.DobLog}");
            };
            // v0.50 (Item 10 — MANUAL DOB): the user typed the DOB on
            // the page — the record (queue row + in-flight fill data)
            // takes the typed DOB, never a silent random one.
            window.FillDobTyped += (_, ev) => ApplyTypedDob(ev.Email, ev.Dob, fill);
            // v0.50 (Item 9): the notice is showing but its OK button
            // could not be found — log what the engine saw (loud) so
            // the next live report names the exact page shape.
            window.NoticeNoButton += (_, ev) => _logs.Log("Error Occurred", $"Notice par OK button nahi mila ({ev.Email}) — engine ne ye dekha: {ev.Diag}");
            // v0.51 (Item 1): the notice was seen and its button clicked —
            // log it, so a working click is visible in the Logs at last.
            window.FillNoticeClicked += (_, ev) => _logs.Log("Account Creation", $"Post-creation step '{ev.Step}' ({ev.Email}) — button click kar diya, aage barh rahe hain." + (string.IsNullOrEmpty(ev.Diag) ? "" : $" — engine ne ye dekha: {ev.Diag}"));
            // v0.51 (Item 3): still paused on one kind after 90 s — a
            // reminder, not an error.
            window.FillStillWaiting += (_, ev) => _logs.Log("Account Creation Paused", $"Abhi bhi '{ev.Kind}' ka intezaar hai ({ev.Email}, page: {ev.Step}) — browser window mein poora karein, engine khud resume karega.");
            // v0.29 (Item 7): a main text field would not fill in 3
            // verify+retry attempts — log the engine's writeFailure
            // reason (NOT terminal: the user types the field on the
            // page and the flow resumes by itself). Passwords never
            // appear in the reason (writeFailureText withholds them).
            window.FillWriteFailed += (_, ev) =>
            {
                _logs.Log("Error Occurred", $"Auto-fill failed for {ev.Email}: {ev.Reason} — field page par khud bhar dein, fill uske baad khud resume hoga.");
            };
            // v0.18 (Item 7): the built-in browser's proxy failed at
            // runtime and the window fell back to System IP — log the
            // proxy + the WebView2 error + the failed URL (the
            // in-window label alone was transient and silent).
            window.FillProxyFailed += (_, ev) =>
            {
                _logs.Log("Proxy Failed", $"Built-in browser proxy failed for {ev.Email}: {ev.ProxyArg} — {ev.Reason} ({ev.Url}) — fell back to System IP.");
            };
            window.FillBlocked += (_, ev) =>
            {
                CreateStatusText.Text = L.T("Bw_BlockedFmt", ev.Text);
                _logs.Log("Account Creation Blocked", "Microsoft blocked account creation for " + ev.Email + ": " + ev.Text + BlockedContext(browser, ipModeOverride));
                // v0.27 (Item 3 extension): a single create has no
                // bulk row, but the block still goes in the ledger —
                // the next creation on this proxy warns instead of
                // silently blocking again.
                try { ProxyService.RecordProxyBlock(BlockLedgerTargetFor(ipModeOverride, resolvedProxy)); } catch { }
                // v0.27 (Item 5): block pop-up — but NOT when the
                // built-in -> Edge fallback is about to run (the
                // retry may still succeed; the fallback dialog
                // already reports the block). A bulk entry never pops
                // here — its own StartBulkEntry handler pops once.
                // If the Edge retry blocks too, ITS handler pops.
                if (!isBulk && !(string.Equals(browser, "BuiltIn", StringComparison.OrdinalIgnoreCase) && IsEdgeInstalled()))
                    ShowBlockedVpnPopup(ipModeOverride);
                ClearVerificationFor(ev.Email);
                if (!isBulk) _ = FallbackBuiltInBlockToEdgeSingleAsync(window, ev, fill, displayName, browser, ipModeOverride, resolvedProxy, proxyResolved, warnOnFreeFailure);
            };
            // v0.14 (Task 4): the recovery step was skipped — show it on
            // the Create page status text (the BrowserWindow status shows
            // it too). FillFinished / auto-save still follow normally.
            window.FillRecoverySkipped += (_, _) =>
            {
                CreateStatusText.Text = L.T("Bw_RecoverySkipped");
            };
            // v0.21 (Item 2): the browser's own startup-setup screen
            // (Edge welcome / Chrome first-run / Firefox welcome tab)
            // — the engine clicked its Continue/Skip itself; the
            // signup page fills as soon as it appears. Stuck: the
            // page is still there after 3 clicks — the user clicks
            // it by hand. NOT a Microsoft verification step.
            window.FillSetupHandled += (_, _) =>
            {
                _logs.Log("Browser Setup", "Browser setup screen (welcome/profile) Continue ho gayi — signup page aate hi auto-fill shuru hoga.");
            };
            // v0.43 (Item 10): Microsoft Loading interstitial — log
            // the patient wait once per episode (no clicks, no reload).
            window.FillLoading += (_, ev) =>
            {
                _logs.Log("Account Creation Started", L.T("Log_LoadingWaitFmt", ev.Email));
            };
            window.FillSetupStuck += (_, _) =>
            {
                _logs.Log("Browser Setup", "Browser setup screen par 3 dafa Continue dabaya, page aage nahi barha — browser mein khud Continue dabayein.");
            };
            // v0.14: single built-in auto-save. Before this the handler
            // only set the status text - a completed signup was NEVER
            // saved unless the user pressed "Save Created" by hand (the
            // reported bug). Bulk is excluded: StartBulkEntry's own
            // FillFinished handler saves that row (SaveBulkEntry).
            window.FillFinished += (_, _) =>
            {
                CreateStatusText.Text = L.T("Bw_StepDone");
                // v0.16 (Task 3, F1): the verification is OVER — the
                // pill must go Ready, not keep demanding a CAPTCHA the
                // user already finished. Both emails: the original and
                // the effective one (a taken retry may have renamed it).
                ClearVerificationFor(email);
                ClearVerificationFor(effectiveEmail);
                // v0.41 (Item G): the profile dir this window ACTUALLY
                // ran on (fresh-retry dir) — the auto-save below reads
                // it from this map, so the sign-in is found again on
                // the dashboard reopen.
                try { _effectiveProfileDirByEmail[effectiveEmail] = window.EffectiveProfileDir ?? ""; } catch { }
                if (isBulk) return;
                AutoSaveSingleCreated(effectiveEmail, displayName, browser, ipModeOverride,
                    fill.FirstName ?? "", fill.LastName ?? "", fill.RecoveryEmail ?? "", fill.Password);
                // v0.16 (Task 5): creation done — queue the two-step-
                // verification setup (built-in browser, one at a time).
                // v0.25 (Item 10): the target carries THIS window, so
                // the wizard runs in the creation session (same
                // cookies), not a new unsigned-in window.
                MaybeQueueTwoFactorAfterCreation(new TwoFactorTarget(effectiveEmail, TwoFactorKind.BuiltIn, window: window), fill.SetupTwoFactor);
            };
        }
        else if (cdp != null)
        {
            // v0.14 (Task 2): CDP session — same events as a built-in
            // window, so the same auto-save path runs (FillFinished ->
            // AutoSaveSingleCreated for a single create; bulk rows are
            // saved by StartBulkEntry's own handler). No pending-
            // external record: the session reports completion itself.
            cdp.FillChallenge += (_, ev) =>
            {
                RequireVerification(VerificationService.StateForKind(ev.Kind), ev.Email);
                // v0.43 (Item 10): DOB Next stuck after 3 tries — log
                // the pause with the account's email (the pill shows
                // the guidance via Verify_DobNext).
                if (ev.Kind == "dobnext") _logs.Log("Error Occurred", L.T("Log_DobNextFmt", ev.Email));
                // v0.50 (Item 9): the notice is showing but its OK
                // button could not be found — the pill shows the
                // guidance via Verify_Notice; the diag is logged by
                // the NoticeNoButton handler below.
                else if (ev.Kind == "notice") _logs.Log("Error Occurred", $"Notice par OK button nahi mila ({ev.Email}) — notice ka OK khud click karein.");
                // v0.51 (Item 3): every OTHER pause kind gets a log
                // line too — a silent OTP / phone / captcha pause used
                // to leave the Logs dead for minutes (v0.50 live).
                else LogPauseOnce("Account Creation Paused", ev.Email, ev.Kind);
            };
            cdp.FillUsernameAccepted += (_, ev) =>
            {
                effectiveEmail = ev.Username + "@outlook.com";
                ApplyAcceptedUsername(ev.OriginalEmail, ev.Username);
                // v0.44 (Item 10): the session's reporting email follows
                // the rename — its 2FA events must carry the effective
                // email, or the key / recovery code are saved under the
                // launch email and the export reads empty columns.
                cdp.UpdateEmail(effectiveEmail);
            };
            // v0.18 (Item 2, reworded v0.50 — MANUAL DOB): the DOB
            // page has a problem (country would not fill / DOB page
            // stuck) — log the engine's reason like the extension's
            // dobFailed marker (PollDobFailed). NOT terminal: the user
            // types the DOB on the page and the flow resumes by itself.
            cdp.FillDobFailed += (_, ev) =>
            {
                _logs.Log("Error Occurred", $"DOB page par masla hai ({ev.Email}): {ev.Reason} — DOB page par khud bhar dein, fill uske baad khud resume hoga.");
                // v0.36: the DOB step's trail (month/day/year picked,
                // verify, re-drive) — shows in Logs where it stopped.
                if (!string.IsNullOrEmpty(ev.DobLog)) _logs.Log("Info", $"DOB: {ev.DobLog}");
            };
            // v0.50 (Item 10 — MANUAL DOB): the user typed the DOB on
            // the page — the record (queue row + in-flight fill data)
            // takes the typed DOB, never a silent random one.
            cdp.FillDobTyped += (_, ev) => ApplyTypedDob(ev.Email, ev.Dob, fill);
            // v0.50 (Item 9): the notice is showing but its OK button
            // could not be found — log what the engine saw (loud) so
            // the next live report names the exact page shape.
            cdp.NoticeNoButton += (_, ev) => _logs.Log("Error Occurred", $"Notice par OK button nahi mila ({ev.Email}) — engine ne ye dekha: {ev.Diag}");
            // v0.51 (Item 1): the notice was seen and its button clicked —
            // log it, so a working click is visible in the Logs at last.
            cdp.FillNoticeClicked += (_, ev) => _logs.Log("Account Creation", $"Post-creation step '{ev.Step}' ({ev.Email}) — button click kar diya, aage barh rahe hain." + (string.IsNullOrEmpty(ev.Diag) ? "" : $" — engine ne ye dekha: {ev.Diag}"));
            // v0.51 (Item 3): still paused on one kind after 90 s — a
            // reminder, not an error.
            cdp.FillStillWaiting += (_, ev) => _logs.Log("Account Creation Paused", $"Abhi bhi '{ev.Kind}' ka intezaar hai ({ev.Email}, page: {ev.Step}) — browser window mein poora karein, engine khud resume karega.");
            // v0.29 (Item 7): a main text field would not fill in 3
            // verify+retry attempts — log the engine's writeFailure
            // reason (NOT terminal: the user types the field on the
            // page and the flow resumes by itself). Passwords never
            // appear in the reason (writeFailureText withholds them).
            cdp.FillWriteFailed += (_, ev) =>
            {
                _logs.Log("Error Occurred", $"Auto-fill failed for {ev.Email}: {ev.Reason} — field page par khud bhar dein, fill uske baad khud resume hoga.");
            };
            cdp.FillBlocked += (_, ev) =>
            {
                CreateStatusText.Text = L.T("Bw_BlockedFmt", ev.Text);
                _logs.Log("Account Creation Blocked", "Microsoft blocked account creation for " + ev.Email + ": " + ev.Text + BlockedContext(browser, ipModeOverride));
                // v0.27 (Item 3 extension): ledger, same as the
                // built-in handler above (no bulk row on a single).
                try { ProxyService.RecordProxyBlock(BlockLedgerTargetFor(ipModeOverride, resolvedProxy)); } catch { }
                // v0.27 (Item 5): block pop-up on a terminal single
                // block (bulk entries pop from their own handler).
                if (!isBulk) ShowBlockedVpnPopup(ipModeOverride);
                ClearVerificationFor(ev.Email);
            };
            cdp.FillRecoverySkipped += (_, _) =>
            {
                CreateStatusText.Text = L.T("Bw_RecoverySkipped");
            };
            // v0.21 (Item 2): the browser's own startup-setup screen
            // (Edge welcome / Chrome first-run / Firefox welcome tab)
            // — the engine clicked its Continue/Skip itself; the
            // signup page fills as soon as it appears. Stuck: the
            // page is still there after 3 clicks — the user clicks
            // it by hand. NOT a Microsoft verification step.
            cdp.FillSetupHandled += (_, _) =>
            {
                _logs.Log("Browser Setup", "Browser setup screen (welcome/profile) Continue ho gayi — signup page aate hi auto-fill shuru hoga.");
            };
            // v0.43 (Item 10): Microsoft Loading interstitial — log
            // the patient wait once per episode (no clicks, no reload).
            cdp.FillLoading += (_, ev) =>
            {
                _logs.Log("Account Creation Started", L.T("Log_LoadingWaitFmt", ev.Email));
            };
            cdp.FillSetupStuck += (_, _) =>
            {
                _logs.Log("Browser Setup", "Browser setup screen par 3 dafa Continue dabaya, page aage nahi barha — browser mein khud Continue dabayein.");
            };
            cdp.FillFinished += (_, _) =>
            {
                CreateStatusText.Text = L.T("Bw_StepDone");
                // v0.16 (Task 3, F1): same as the built-in window above.
                ClearVerificationFor(email);
                ClearVerificationFor(effectiveEmail);
                // v0.41 (Item G): the profile dir this session ACTUALLY
                // ran on (fresh-retry / suffixed dir) — the auto-save
                // below reads it from this map, so the sign-in is found
                // again on the dashboard reopen.
                try { _effectiveProfileDirByEmail[effectiveEmail] = cdp.EffectiveProfileDir ?? ""; } catch { }
                if (isBulk) return;
                AutoSaveSingleCreated(effectiveEmail, displayName, browser, ipModeOverride,
                    fill.FirstName ?? "", fill.LastName ?? "", fill.RecoveryEmail ?? "", fill.Password);
                // v0.16 (Task 5): creation done — queue the two-step-
                // verification setup (built-in browser, one at a time).
                // v0.25 (Item 10): the target carries THIS CDP session,
                // so the wizard runs in the creation session (same
                // cookies) — the 0.24 live failure was a new
                // unsigned-in window here.
                MaybeQueueTwoFactorAfterCreation(new TwoFactorTarget(effectiveEmail, TwoFactorKind.Cdp, cdp: cdp), fill.SetupTwoFactor);
            };
        }
        else
        {
            // v0.14: external browser - no BrowserWindow, so no
            // FillFinished event exists at all. Remember what was started
            // so the completed-creation marker poll can auto-save it.
            _pendingExternalCreations[email] = new PendingExternalCreation
            {
                Entry = bulkEntry, Email = email, DisplayName = displayName,
                Browser = browser, IpMode = ipModeOverride ?? "",
                Password = fill.Password ?? "", RecoveryEmail = fill.RecoveryEmail ?? "",
                FirstName = fill.FirstName ?? "", LastName = fill.LastName ?? "",
                SetupTwoFactor = fill.SetupTwoFactor
            };
        }
        CreateStatusText.Text = L.T("Cr_StatusFmt", email, browser == "BuiltIn" ? L.T("Cr_OpenedAuto") : cdp != null ? L.T("Cr_OpenedCdp") : L.T("Cr_OpenedManual"));
        _logs.Log("Account Creation Started", "Account creation started on the official Microsoft signup page for " + email + ".");
        // v0.43 (Item 13): DuckDuckGo can never load the extension —
        // the fill method is forced to CDP for it (OpenAccountAsync),
        // so say so plainly at creation start instead of letting the
        // watchdog discover it 45 s later.
        if (BrowserService.IsAliasLaunchedBrowser(browser) && !string.Equals(_settings.Current.ExternalFillMethod, CdpBrowserService.FillMethodCdp, StringComparison.OrdinalIgnoreCase))
            _logs.Log("Account Creation Started", "DuckDuckGo cannot load the extension — fill method forced to CDP for " + email + " (same browser, method only).");
        return (window, cdp);
    }

    // v0.16 (Task 8): BUILT-IN BLOCKED -> INSTALLED EDGE FALLBACK
    // (single creates). His experience: installed Edge creates fine,
    // built-in got blocked twice. So when the built-in window reports
    // a Microsoft block, the SAME creation (same fill data, same IP
    // mode — re-resolved fresh from the mode, so a Free-IP attempt
    // gets a fresh working proxy) runs again in installed Edge (CDP
    // or Extension, whichever the fill-method setting picks — the
    // normal OpenAccountAsync path, nothing special). The user is
    // told plainly with the exact block text, and the dead built-in
    // window closes once the Edge attempt is running. ONE fallback
    // per blocked window: FillBlocked fires once per window
    // (BrowserWindow._blockedReported), and the Edge attempt has no
    // built-in window, so this cannot loop. No Edge installed = no
    // fallback, just the block report (logged). Never a bypass — the
    // Edge window still fills the same official signup page, and the
    // user still does any CAPTCHA/phone/OTP by hand.
    private async Task FallbackBuiltInBlockToEdgeSingleAsync(BrowserWindow blockedWindow, FillBlockedEventArgs ev,
        BrowserFillData fill, string displayName, string browser, string? ipModeOverride,
        ResolvedProxy? resolvedProxy, bool proxyResolved, bool warnOnFreeFailure)
    {
        try
        {
            if (!string.Equals(browser, "BuiltIn", StringComparison.OrdinalIgnoreCase)) return;
            if (!IsEdgeInstalled())
            {
                _logs.Log("Account Creation Blocked", "Built-in browser blocked " + ev.Email + " but no installed Edge was found, so there is no fallback — the creation stays blocked.");
                return;
            }
            _logs.Log("Account Creation Blocked", "Built-in browser blocked " + ev.Email + " (" + ev.Text + ") — falling back to installed Edge.");
            CreateStatusText.Text = L.T("Msg_BuiltinBlockFallbackFmt", ev.Text);
            // v0.51 (Item 6): NON-MODAL — the old modal dialog gated the
            // fallback on the user clicking OK, so "falling back" waited
            // indefinitely when he was away. A toast + the log + the
            // status text carry the block and the remedy (this is
            // Microsoft-side, usually IP velocity after several accounts
            // from one IP — pacing / a different IP is the remedy, not
            // code); the Edge attempt starts at once, same fill data
            // (the blocked session's partial progress is discarded — a
            // new browser means a new session — but the username,
            // password, name, DOB, country and recovery mail are all
            // reused, so nothing the user entered is lost).
            DialogService.Toast(L.T("Msg_BuiltinBlockFallbackFmt", ev.Text), L.T("Title_BuiltinBlockFallback"));
            _logs.Log("Account Creation Blocked", L.T("Msg_BuiltinBlockFallbackGuidance"));
            await StartSignupAsync(fill, displayName, "Edge", ipModeOverride, resolvedProxy, proxyResolved, warnOnFreeFailure);
            try { blockedWindow.Close(); } catch { }
        }
        catch (Exception ex)
        {
            _logs.Log("Error Occurred", "Built-in to Edge fallback failed for " + ev.Email + ": " + ex.Message);
        }
    }

    // v0.14: auto-save for a completed SINGLE signup (built-in
    // FillFinished, or the external completed-creation marker poll).
    // Same Account shape as SaveCreatedBtn_Click / SaveBulkEntry:
    // PendingVerification + password in Credential Manager only.
    // Duplicate guard: if the email is already in the Manager (e.g. the
    // user pressed "Save Created" before the fill finished), the insert
    // is skipped - never a UNIQUE-constraint error dialog.
    private void AutoSaveSingleCreated(string email, string displayName, string browser, string? ipMode,
        string firstName, string lastName, string recoveryEmail, string? password)
    {
        if (string.IsNullOrWhiteSpace(email)) return;
        try
        {
            if (_db.EmailExists(email))
            {
                _logs.Log("Account Creation Completed", "Account " + email + " is already in Account Manager - auto-save skipped (duplicate).");
                CreateStatusText.Text = L.T("Cr_AutoSavedFmt", email);
                return;
            }
            var a = new Account
            {
                ClientName = string.IsNullOrWhiteSpace(displayName) ? firstName + " " + lastName : displayName,
                AccountName = string.IsNullOrWhiteSpace(displayName) ? firstName + " " + lastName : displayName,
                Email = email, RecoveryEmail = recoveryEmail, BrowserProfile = "Default",
                Browser = browser, IpMode = IpModeForSave(ipMode),
                // v0.41 (Item G): the profile dir the creation session
                // actually ran on (stashed at FillFinished) — the
                // sign-in lives there, so the dashboard reopen uses it.
                EffectiveProfileDir = _effectiveProfileDirByEmail.TryGetValue(email, out var dir) ? dir : "",
                Status = LoginStatus.PendingVerification, CreatedAt = DateTime.Now
            };
            a.Id = _db.AddAccount(a);
            // v0.41 (Item H): creation finished — a hand close of this
            // session (no 2FA queued) means the account is Active.
            _creationFinishedEmails.Add(email);
            if (!string.IsNullOrEmpty(password)) { CredentialService.Save(email, password); a.HasStoredPassword = true; _db.UpdateAccount(a); }
            _logs.Log("Account Creation Completed", "Account creation completed for " + email + " (auto-saved to Account Manager).");
            LoadAccounts();
            CreateStatusText.Text = L.T("Cr_AutoSavedFmt", email);
            DialogService.Toast(L.T("Msg_SavedCreated"));
        }
        catch (Exception ex)
        {
            _logs.Log("Error Occurred", "Auto-save failed for " + email + ": " + ex.Message);
            DialogService.Show(L.T("Msg_SaveFailed", ex.Message), L.T("Title_DatabaseError"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // ---------- Two-step verification setup (v0.16, Task 5) ----------
    // After a creation finishes, the 2FA wizard opens IN THE SESSION
    // THAT CREATED THE ACCOUNT (v0.25, Item 10): the built-in window
    // that filled it, the CDP session that filled it, or the external
    // browser via the extension. Entry is EnableTfa (direct setup),
    // fallback the Additional security manage page. Setups run ONE AT
    // A TIME through this queue — a bulk batch that saved 5 accounts
    // must not open 5 wizard windows at once; each account's wizard
    // pauses for ITS identity step while the others wait their turn.
    // v0.25 (Item 10): the 2FA queue carries the SESSION, not just
    // the email. The old queue stored only the email and
    // StartTwoFactorSetupAsync opened a NEW unsigned-in built-in
    // window — so an external/CDP creation's wizard waited on a
    // sign-in page forever (the 0.24 live failure: the account was
    // created, the browser sat on the account home page, no wizard
    // ever started). Now the wizard runs in the session that created
    // the account: the built-in window that filled it, the CDP
    // session that filled it, or the external browser via the
    // extension (its own session, driven through the native host).
    // v0.25 (Item 10, Updates 1-2): the wizard starts at EnableTfa
    // (DIRECT setup, primary); the Additional security manage page
    // is the fallback when EnableTfa redirects away or never opens
    // the setup (30 s, no wizard step — see the drivers).
    private const string TwoFactorEnableUrl = "https://account.live.com/proofs/EnableTfa";
    private const string TwoFactorAdditionalUrl = "https://account.live.com/proofs/manage/additional";

    private enum TwoFactorKind { BuiltIn, Cdp, External }

    private sealed class TwoFactorTarget
    {
        public string Email { get; }
        public TwoFactorKind Kind { get; }
        public BrowserWindow? Window { get; }
        public CdpBrowserService? Cdp { get; }
        public string? Browser { get; }
        public string? ProfileDir { get; }
        public TwoFactorTarget(string email, TwoFactorKind kind, BrowserWindow? window = null,
            CdpBrowserService? cdp = null, string? browser = null, string? profileDir = null)
        {
            Email = email; Kind = kind; Window = window; Cdp = cdp; Browser = browser; ProfileDir = profileDir;
        }
    }

    // The queue advances when a wizard completes OR its window closes
    // (a closed window is a skipped setup, never a stuck queue).
    // v0.25 (Item 10): the running TARGET is kept so OnTwoFactorCompleted
    // can restart the SAME session on the Additional security page
    // when the wizard ends with no recovery code (Update 6 step 4).
    private readonly Queue<TwoFactorTarget> _twoFactorQueue = new();
    // v0.54 (Item 2): sessions already wired for 2FA, keyed by
    // session identity + email — wiring the same session twice for
    // the same email would log every 2FA event twice (the v0.53
    // pause-dedupe fix covered the pause path only).
    private readonly HashSet<string> _twoFactorWiredSessions = new(StringComparer.Ordinal);
    private bool _twoFactorRunning;
    // Which email's wizard owns the running slot — a window closing
    // must only free the slot when IT is the running one (an already
    // completed wizard's window closing later must not free the next
    // wizard's slot and let two wizards run at once).
    private string _twoFactorRunningEmail = "";
    private TwoFactorTarget? _twoFactorRunningTarget;
    // v0.25 (Item 10, Update 6 step 3): emails whose recovery code was
    // saved (the code arrives separately from completion now) — used
    // by OnTwoFactorCompleted to decide the recovery-code fallback.
    private readonly HashSet<string> _twoFactorRecoverySavedEmails = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _twoFactorRecoveryFallbackTried = new(StringComparer.OrdinalIgnoreCase);
    // v0.41 (Items F + H): the Finish → Outlook → Close chain.
    // _twoFactorPendingCompletion: emails whose 2FA wizard finished
    // (Finish clicked) but whose status must NOT change yet — the
    // user verifies in Outlook first, then the finish-confirm dialog
    // (or a hand close of the window) applies Active + 2FA. The
    // status change happens ONLY at that point, never mid-wizard.
    // _creationFinishedEmails: emails whose signup FillFinished fired
    // (no 2FA queued) — a hand close of that session means the
    // account is signed in and ready, so the status becomes Active.
    // _effectiveProfileDirByEmail: the profile dir each creation
    // session actually ran on (fresh-retry / suffixed dir), so the
    // auto-save can persist it (Item G) — the account row is created
    // AFTER the session starts, so the dir is stashed here first.
    private readonly HashSet<string> _twoFactorPendingCompletion = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _creationFinishedEmails = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _effectiveProfileDirByEmail = new(StringComparer.OrdinalIgnoreCase);
    // v0.41 (Item F): finish-confirm dialogs, one at a time — a bulk
    // batch that finishes several wizards must never stack modals.
    private readonly Queue<string> _finishConfirmQueue = new();
    private bool _finishConfirmShowing;
    // v0.25 (Item 10): when the extension 2FA request was written per
    // email (External kind) — the marker poll falls back to a fresh
    // built-in window if the extension never reports back (see
    // PollTwoFactorMarkers).
    private readonly Dictionary<string, DateTime> _twoFactorRequestAt = new(StringComparer.OrdinalIgnoreCase);
    // v0.25 (Item 10, extension path): last marker activity per email
    // (key / recovery code / done / code request / code written) —
    // the 120 s no-activity fallback below only fires when the
    // extension has gone quiet, never while it is working.
    private readonly Dictionary<string, DateTime> _twoFactorLastActivityAt = new(StringComparer.OrdinalIgnoreCase);
    // v0.25 (Item 10, extension path): emails whose extension wizard
    // already fell back to a fresh built-in window — further extension
    // code requests for them are ignored, so two wizards never drive
    // the same account.
    private readonly HashSet<string> _twoFactorFallbackStarted = new(StringComparer.OrdinalIgnoreCase);

    // v0.55 (Item 1): the ONE gate every AUTOMATIC post-creation 2FA
    // queue goes through (single + bulk + extension paths — parity).
    // setupRequested=false (the form checkbox is off) keeps the old
    // skipped log. Mode=Manual never queues the wizard: the account
    // is already saved + Active, the badge stays off, and the Logs
    // say plainly that he completes 2FA himself. The explicit
    // "Set up 2FA" button does NOT come through here — it always
    // works, in both modes.
    private void MaybeQueueTwoFactorAfterCreation(TwoFactorTarget target, bool setupRequested)
    {
        if (!setupRequested) { LogTwoFactorSkipped(target.Email); return; }
        if (string.Equals(_settings.Current.TwoFactorMode, "Manual", StringComparison.OrdinalIgnoreCase))
        {
            _logs.Log("2FA Setup", L.T("Log_TwoFactorManualFmt", target.Email));
            return;
        }
        QueueTwoFactorSetup(target);
    }

    private void MaybeQueueTwoFactorAfterCreation(string email, bool setupRequested)
        => MaybeQueueTwoFactorAfterCreation(new TwoFactorTarget(email, TwoFactorKind.External), setupRequested);

    private void QueueTwoFactorSetup(string email)
    {
        // Manual entry (Add/Edit form "Set up 2FA", or a creation
        // whose session is already gone): no live session to reuse —
        // the wizard opens a fresh built-in window at EnableTfa and
        // the user signs in there if asked.
        QueueTwoFactorSetup(new TwoFactorTarget(email, TwoFactorKind.External));
    }

    private void QueueTwoFactorSetup(TwoFactorTarget target)
    {
        if (string.IsNullOrWhiteSpace(target.Email)) return;
        if (_twoFactorQueue.Any(t => string.Equals(t.Email, target.Email, StringComparison.OrdinalIgnoreCase))) return;
        // v0.54 (Item 2): never queue an email whose wizard is already
        // running — the queue dedupe above only covers queued targets.
        if (string.Equals(target.Email, _twoFactorRunningEmail, StringComparison.OrdinalIgnoreCase)) return;
        _twoFactorQueue.Enqueue(target);
        // v0.51 (Item 2): the queue is a single slot — say so when a
        // target waits behind a running wizard, or the wait is silent
        // (v0.50 live: 66 never started, no log said it was queued).
        if (_twoFactorRunning)
            _logs.Log("2FA Setup", "2FA queue: " + target.Email + " " + _twoFactorRunningEmail + " ke wizard ka intezaar kar raha hai — pehla wizard khatm hote hi shuru hoga.");
        PumpTwoFactorQueue();
    }

    private void PumpTwoFactorQueue()
    {
        if (_twoFactorRunning) return;
        if (!_twoFactorQueue.TryDequeue(out var target)) return;
        _twoFactorRunning = true;
        _twoFactorRunningEmail = target.Email;
        _twoFactorRunningTarget = target;
        _ = StartTwoFactorSetupAsync(target);
    }

    // v0.25 (Item 10): a creation finished with 2FA setup OFF — say so
    // plainly in the Logs (the user asked for a clear message, not
    // silence): the account is fine, 2FA can be set up later from the
    // Accounts page. Called at every completion site that does NOT
    // queue a setup.
    private void LogTwoFactorSkipped(string email)
    {
        _logs.Log("2FA Setup", "2FA setup is OFF for " + email + " — Accounts page se 'Set up 2FA' dabayein, ya Settings mein 'Set up two-step verification after creation' ON karein.");
    }

    // v0.25 (Item 10): the wizard runs IN THE SESSION THAT CREATED
    // THE ACCOUNT — never a new unsigned-in window. BuiltIn: the
    // creation window itself switches mode (BeginTwoFactorSetup).
    // Cdp: the creation session navigates to EnableTfa
    // (BeginTwoFactorSetupAsync). External / manual: no live session
    // to reuse — the extension drives the original browser through
    // the native host (WriteTwoFactorRequest); a fresh built-in
    // window is only the fallback when the extension never reports
    // back (see PollTwoFactorMarkers).
    private async Task StartTwoFactorSetupAsync(TwoFactorTarget target)
    {
        var email = target.Email;
        try
        {
            switch (target.Kind)
            {
                case TwoFactorKind.BuiltIn:
                {
                    var win = target.Window;
                    if (win == null)
                    {
                        _logs.Log("Error Occurred", "2FA setup window missing for " + email + ".");
                        FreeTwoFactorSlot(email);
                        return;
                    }
                    _logs.Log("2FA Setup", "Two-step verification setup starting in the creation browser for " + email + " (same session, EnableTfa).");
                    WireTwoFactorWindow(win, email);
                    win.BeginTwoFactorSetup(TwoFactorEnableUrl, TwoFactorAdditionalUrl);
                    break;
                }
                case TwoFactorKind.Cdp:
                {
                    var cdp = target.Cdp;
                    if (cdp == null)
                    {
                        _logs.Log("Error Occurred", "2FA setup session missing for " + email + ".");
                        FreeTwoFactorSlot(email);
                        return;
                    }
                    _logs.Log("2FA Setup", "Two-step verification setup starting in the creation browser session for " + email + " (same session, EnableTfa).");
                    WireTwoFactorCdp(cdp, email);
                    await cdp.BeginTwoFactorSetupAsync(TwoFactorEnableUrl, TwoFactorAdditionalUrl);
                    break;
                }
                default:
                {
                    // External browser (or manual "Set up 2FA"): drive
                    // the ORIGINAL browser through the extension — it
                    // holds the creation session. The native host
                    // serves the request; the marker poll watches for
                    // the key / recovery code / done markers and falls
                    // back to a fresh built-in window if the extension
                    // never reports back.
                    _logs.Log("2FA Setup", "Two-step verification setup starting in the creation browser for " + email + " (extension, EnableTfa).");
                    _twoFactorRequestAt[email] = DateTime.UtcNow;
                    try { NativeHostBridge.WriteTwoFactorRequest(email, TwoFactorEnableUrl); } catch (Exception ex) { _logs.Log("Error Occurred", "Could not write the 2FA request for " + email + ": " + ex.Message); }
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            _logs.Log("Error Occurred", "2FA setup failed to start for " + email + ": " + ex.Message);
            FreeTwoFactorSlot(email);
        }
    }

    // Hooks a built-in window's 2FA events (key / recovery code /
    // done + challenge pause + close). Shared by the session-reuse
    // path and the fresh-window fallback.
    // v0.52 (Item 4): the same FillChallenge event can reach the Logs
    // twice — the bulk creation wiring AND the 2FA wiring both
    // subscribe to one session, so one pause logged two identical
    // lines at the same second (live 2026-12-03). Log a (category,
    // email, kind) pause at most once per 2 s; the driver's own
    // once-per-episode dedupe (PauseForChallenge) is the first line
    // of defence, this is the second.
    private string _lastPauseLogKey = "";
    private DateTime _lastPauseLogUtc = DateTime.MinValue;
    private void LogPauseOnce(string category, string email, string kind)
    {
        // v0.53 (Item 5): the key used to include the category — and
        // the creation wiring ("Account Creation Paused") AND the 2FA
        // wiring ("2FA Setup") both subscribe to the SAME session's
        // FillChallenge event, so one PauseForChallenge logged TWICE
        // with two different keys (live 2026-12-04: 15:02:28 x2).
        // The key is email + kind only now: the first handler wins
        // the category (creation wiring subscribed first, so a 2FA
        // pause still logs under "Account Creation Paused" — cosmetic,
        // invisible in the screenshots).
        var key = email + "|" + kind;
        var now = DateTime.UtcNow;
        if (key == _lastPauseLogKey && (now - _lastPauseLogUtc).TotalSeconds < 2) return;
        _lastPauseLogKey = key;
        _lastPauseLogUtc = now;
        _logs.Log(category, L.T("Log_WaitingForFmt", email, kind));
    }

    // v0.54 (Item 5): identical consecutive diag lines still reached
    // the Logs twice (live 2026-12-06: 13:54:31 + 13:54:33, same
    // hash) — the engine now sends a diag once, but this handler is
    // the last line of defence: the same diag value within 10 s logs
    // once, whatever path raised it (the window + CDP wirings share
    // this helper, so a win/CDP double raise is caught too).
    private string _lastDiagLogValue = "";
    private DateTime _lastDiagLogUtc = DateTime.MinValue;
    private void LogTwoFactorDiagOnce(string diag)
    {
        var now = DateTime.UtcNow;
        if (diag == _lastDiagLogValue && (now - _lastDiagLogUtc).TotalSeconds < 10) return;
        _lastDiagLogValue = diag;
        _lastDiagLogUtc = now;
        _logs.Log("2FA Setup", L.T("Log_TwoFactorDiagFmt", diag));
    }

    private void WireTwoFactorWindow(BrowserWindow win, string email)
    {
        // v0.54 (Item 2): never wire the same session twice for the
        // same email (see _twoFactorWiredSessions).
        if (!_twoFactorWiredSessions.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(win) + "|" + email)) return;
        // v0.44 (Item 10): the wizard's target email is authoritative
        // — re-key the window's reporting email to it before any 2FA
        // event fires, so the key / recovery code are saved under the
        // email the account + export use (a taken rename before this
        // point would otherwise leave them under the launch email).
        win.UpdateEmail(email);
        // The wizard's identity-verify step pauses for the user
        // (recovery email / phone code) — the pill shows it via
        // StateForKind("twofactor-identity" / "twofactor-help").
        win.FillChallenge += (_, ev) =>
        {
            RequireVerification(VerificationService.StateForKind(ev.Kind), ev.Email);
            // v0.51 (Item 3): log the 2FA pause too — a silent
            // twofactor pause used to leave the Logs dead.
            LogPauseOnce("2FA Setup", ev.Email, ev.Kind);
        };
        win.TwoFactorKeyFound += (_, ev) => OnTwoFactorKeyFound(ev.Email, ev.Key);
        win.TwoFactorRecoveryCodeFound += (_, ev) => OnTwoFactorRecoveryCodeFound(ev.Email, ev.RecoveryCode);
        // v0.41 (Item E): recovery-code page shows but the code cannot
        // be read — log it loud (once per session, from the window).
        win.TwoFactorRecoveryUnreadable += (_, _) => _logs.Log("2FA Setup", "Recovery code page par code parha nahi ja raha (" + email + ") — code khud copy karke save kar lein, phir Next dabayein; wizard aage badhega.");
        // v0.50 (Item 11): key page shows but the secret key cannot be
        // read — log the reason (loud) instead of stalling silently.
        win.TwoFactorKeyUnreadable += (_, ev) => _logs.Log("2FA Setup", "2FA key parhi nahi ja rahi (" + email + ") — wajah: " + ev.Diag + " — key khud copy karke save kar lein, phir code generate karein.");
        // v0.52 (Items 3-4): no Next/Finish button on a recovery /
        // finishing page + the stuck-tick diagnosis — both loud.
        win.TwoFactorNoAdvanceButton += (_, ev) => _logs.Log("2FA Setup", L.T("Log_TwoFactorNoButtonFmt", ev.Step, ev.Email));
        win.TwoFactorDiag += (_, ev) => LogTwoFactorDiagOnce(ev.Diag);
        // v0.54 (Item 1): the wizard hit Microsoft's sign-in page and
        // the driver signed back in with the account's own password.
        win.TwoFactorReauth += (_, ev) => _logs.Log("2FA Setup", "Sign-in page par dobara sign-in kar rahe hain (" + ev.Email + ") taake 2FA setup aage badhe — account ka apna password use ho raha hai.");
        // v0.51 (Item 1): the 2FA driver clicked a post-creation notice.
        win.FillNoticeClicked += (_, ev) => _logs.Log("2FA Setup", $"Post-creation step '{ev.Step}' ({ev.Email}) — button click kar diya, wizard aage badhega." + (string.IsNullOrEmpty(ev.Diag) ? "" : $" — engine ne ye dekha: {ev.Diag}"));
        // v0.51 (Item 2): the TOTP code put outcome, per attempt.
        win.TwoFactorCodePut += (_, ev) =>
        {
            if (ev.Ok) _logs.Log("2FA Setup", $"TOTP code dala gaya ({ev.Email}) — attempt {ev.Attempt}.");
            else _logs.Log("Error Occurred", $"TOTP code box mein code NAHI dala gaya ({ev.Email}) — attempt {ev.Attempt} fail.");
        };
        // v0.51 (Item 2): the wizard sat on an unknown page for 90 s.
        win.TwoFactorStalled += (_, ev) => _logs.Log("Error Occurred", $"2FA wizard atka hua hai ({ev.Email}) — 90s se page samajh nahi aa rahi: {ev.Url}");
        win.TwoFactorCompleted += (_, ev) => OnTwoFactorCompleted(ev.Email, ev.RecoveryCode);
        win.Closed += (_, _) =>
        {
            // Window closed (done, skipped, or abandoned) — the
            // pause leaves with it and the next queued setup opens.
            // Ownership-guarded: a completed wizard's close frees
            // nothing once the next wizard owns the slot.
            // v0.41 (Items F + H): a hand close settles the status —
            // a pending 2FA completion applies (Active + 2FA), and a
            // finished creation with no 2FA becomes Active.
            ClearVerificationFor(email);
            SettleAccountStatusOnSessionClose(email);
            FreeTwoFactorSlot(email);
        };
    }

    // Hooks a CDP session's 2FA events — same outcomes as the
    // built-in window, so the same completion path runs.
    private void WireTwoFactorCdp(CdpBrowserService cdp, string email)
    {
        // v0.54 (Item 2): never wire the same session twice for the
        // same email (see _twoFactorWiredSessions).
        if (!_twoFactorWiredSessions.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(cdp) + "|" + email)) return;
        // v0.44 (Item 10): same re-key as WireTwoFactorWindow — the
        // wizard's target email is authoritative; the key / recovery
        // code must be saved under it, never under the launch email.
        cdp.UpdateEmail(email);
        cdp.FillChallenge += (_, ev) =>
        {
            RequireVerification(VerificationService.StateForKind(ev.Kind), ev.Email);
            // v0.51 (Item 3): log the 2FA pause too — a silent
            // twofactor pause used to leave the Logs dead.
            LogPauseOnce("2FA Setup", ev.Email, ev.Kind);
        };
        cdp.TwoFactorKeyFound += (_, ev) => OnTwoFactorKeyFound(ev.Email, ev.Key);
        cdp.TwoFactorRecoveryCodeFound += (_, ev) => OnTwoFactorRecoveryCodeFound(ev.Email, ev.RecoveryCode);
        // v0.41 (Item E): recovery-code page shows but the code cannot
        // be read — log it loud (once per session, from the session).
        cdp.TwoFactorRecoveryUnreadable += (_, _) => _logs.Log("2FA Setup", "Recovery code page par code parha nahi ja raha (" + email + ") — code khud copy karke save kar lein, phir Next dabayein; wizard aage badhega.");
        // v0.50 (Item 11): key page shows but the secret key cannot be
        // read — log the reason (loud) instead of stalling silently.
        cdp.TwoFactorKeyUnreadable += (_, ev) => _logs.Log("2FA Setup", "2FA key parhi nahi ja rahi (" + email + ") — wajah: " + ev.Diag + " — key khud copy karke save kar lein, phir code generate karein.");
        // v0.52 (Items 3-4): no Next/Finish button on a recovery /
        // finishing page + the stuck-tick diagnosis — both loud.
        cdp.TwoFactorNoAdvanceButton += (_, ev) => _logs.Log("2FA Setup", L.T("Log_TwoFactorNoButtonFmt", ev.Step, ev.Email));
        cdp.TwoFactorDiag += (_, ev) => LogTwoFactorDiagOnce(ev.Diag);
        // v0.54 (Item 1): the wizard hit Microsoft's sign-in page and
        // the driver signed back in with the account's own password.
        cdp.TwoFactorReauth += (_, ev) => _logs.Log("2FA Setup", "Sign-in page par dobara sign-in kar rahe hain (" + ev.Email + ") taake 2FA setup aage badhe — account ka apna password use ho raha hai.");
        // v0.51 (Item 1): the 2FA driver clicked a post-creation notice.
        cdp.FillNoticeClicked += (_, ev) => _logs.Log("2FA Setup", $"Post-creation step '{ev.Step}' ({ev.Email}) — button click kar diya, wizard aage badhega." + (string.IsNullOrEmpty(ev.Diag) ? "" : $" — engine ne ye dekha: {ev.Diag}"));
        // v0.51 (Item 2): the TOTP code put outcome, per attempt.
        cdp.TwoFactorCodePut += (_, ev) =>
        {
            if (ev.Ok) _logs.Log("2FA Setup", $"TOTP code dala gaya ({ev.Email}) — attempt {ev.Attempt}.");
            else _logs.Log("Error Occurred", $"TOTP code box mein code NAHI dala gaya ({ev.Email}) — attempt {ev.Attempt} fail.");
        };
        // v0.51 (Item 2): the wizard sat on an unknown page for 90 s.
        cdp.TwoFactorStalled += (_, ev) => _logs.Log("Error Occurred", $"2FA wizard atka hua hai ({ev.Email}) — 90s se page samajh nahi aa rahi: {ev.Url}");
        cdp.TwoFactorCompleted += (_, ev) => OnTwoFactorCompleted(ev.Email, ev.RecoveryCode);
        cdp.Exited += (_, _) =>
        {
            // Browser closed (done, skipped, or abandoned) — same as
            // a window close: the pause leaves, the slot frees.
            // v0.41 (Items F + H): a hand close settles the status —
            // a pending 2FA completion applies (Active + 2FA), and a
            // finished creation with no 2FA becomes Active.
            ClearVerificationFor(email);
            SettleAccountStatusOnSessionClose(email);
            FreeTwoFactorSlot(email);
        };
    }

    // Fresh built-in window fallback — used ONLY when there is no
    // live session to reuse (manual "Set up 2FA", or the extension
    // never reported back for an external creation). The user signs
    // in here if Microsoft asks — the creation session is gone.
    private async Task<bool> OpenTwoFactorFallbackWindowAsync(string email)
    {
        var existing = _accounts.FirstOrDefault(x =>
            string.Equals(x.Email, email, StringComparison.OrdinalIgnoreCase));
        var temp = new Account
        {
            Email = email, BrowserProfile = "Default", Browser = "BuiltIn",
            AccountName = existing?.AccountName ?? email,
            ClientName = existing?.ClientName ?? email,
            IpMode = existing?.IpMode ?? ""
        };
        _logs.Log("2FA Setup", "Two-step verification setup opening for " + email + " (built-in browser, EnableTfa — no creation session to reuse).");
        var (win, _) = await OpenAccountAsync(temp, TwoFactorEnableUrl,
            new BrowserFillData { Email = email, SetupTwoFactor = true },
            suppressAutoFill: true, twoFactorSetup: true);
        if (win == null)
        {
            _logs.Log("Error Occurred", "2FA setup window did not open for " + email + ".");
            return false;
        }
        WireTwoFactorWindow(win, email);
        return true;
    }

    // Frees the running slot ONLY when this email owns it, then pumps
    // the next queued setup. A stale close (an already-completed
    // wizard's window closing after the next one started) frees
    // nothing — otherwise two wizards could run at once.
    private void FreeTwoFactorSlot(string email)
    {
        if (!string.Equals(_twoFactorRunningEmail, email, StringComparison.OrdinalIgnoreCase)) return;
        _twoFactorRunning = false;
        _twoFactorRunningEmail = "";
        // v0.51 (Item 2): say the slot freed, so the next wizard's
        // start line has a cause in the Logs.
        _logs.Log("2FA Setup", "2FA slot khula (" + email + " khatm) — agla queued wizard shuru hoga.");
        PumpTwoFactorQueue();
        // v0.54 (Item 2): the batch ends here too — the FillFinished
        // handlers only see creations drain; a slot freeing with no
        // creations left AND no 2FA pending is the batch's true end.
        if (_bulkRunning && ActiveBulkCount() == 0 && !BulkTwoFactorPending()) FinishBulk();
    }

    // The wizard showed the manual secret KEY — save it NOW (it is
    // shown once only; Microsoft never shows it again). The key VALUE
    // never reaches a log line — only the fact that it was saved.
    private void OnTwoFactorKeyFound(string email, string key)
    {
        if (!TotpService.LooksLikeSecret(key))
        {
            _logs.Log("2FA Setup", "2FA key for " + email + " did not look like a TOTP secret — not saved (wizard may have shown a partial value).");
            return;
        }
        try
        {
            CredentialService.SaveTwoFactorKey(email, key);
            // v0.51 (Item 2): read the value back — a save the export
            // cannot read (wrong target / store failure) must be loud
            // NOW, not an empty column later (v0.50 live: 75's
            // recovery code was "saved" but the export read empty).
            try
            {
                var back = CredentialService.ReadTwoFactorKey(email);
                if (!string.Equals(back, key, StringComparison.Ordinal))
                    _logs.Log("Error Occurred", "2FA key save verification FAILED for " + email + " — dobara parha gaya value match nahi karta, export mein khaali dikhega.");
            }
            catch (Exception ex) { _logs.Log("Error Occurred", "2FA key save verification failed for " + email + ": " + ex.Message); }
            _logs.Log("2FA Setup", "2FA authenticator key saved for " + email + " (Windows Credential Manager).");
            RefreshAddTwoFactor(email);
        }
        catch (Exception ex)
        {
            _logs.Log("Error Occurred", "Could not save 2FA key for " + email + ": " + ex.Message);
            DialogService.Show(L.T("Msg_TwoFactorKeySaveFailed", ex.Message), L.T("Title_TwoFactor"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // v0.25 (Item 10, Update 6 step 3): the wizard showed its recovery
    // code — save it NOW (it is a DIFFERENT secret from the TOTP key,
    // saved under its own Credential Manager target, never mixed with
    // the key). NOT terminal: the wizard still has Next, Next, Finish
    // to go, so nothing is marked and the slot is NOT freed.
    private void OnTwoFactorRecoveryCodeFound(string email, string recoveryCode)
    {
        if (string.IsNullOrEmpty(recoveryCode)) return;
        try
        {
            CredentialService.SaveRecoveryCode(email, recoveryCode);
            // v0.51 (Item 2): read the value back (same reason as the
            // key above — an empty export column must be caught here).
            try
            {
                var back = CredentialService.ReadRecoveryCode(email);
                if (!string.Equals(back, recoveryCode, StringComparison.Ordinal))
                    _logs.Log("Error Occurred", "Recovery code save verification FAILED for " + email + " — dobara parha gaya value match nahi karta, export mein khaali dikhega.");
            }
            catch (Exception ex) { _logs.Log("Error Occurred", "Recovery code save verification failed for " + email + ": " + ex.Message); }
            _twoFactorRecoverySavedEmails.Add(email);
            _logs.Log("2FA Setup", "Recovery code saved for " + email + " (Windows Credential Manager).");
        }
        catch (Exception ex)
        {
            _logs.Log("Error Occurred", "Could not save recovery code for " + email + ": " + ex.Message);
        }
    }

    // Two-step verification is ON.
    private void OnTwoFactorCompleted(string email, string? recoveryCode)
    {
        // The drivers pass null here now (the code arrives separately
        // via OnTwoFactorRecoveryCodeFound) — but save it if one ever
        // arrives on this path, so no code is ever dropped.
        if (!string.IsNullOrEmpty(recoveryCode))
        {
            try
            {
                CredentialService.SaveRecoveryCode(email, recoveryCode);
                // v0.51 (Item 2): read the value back (same reason as
                // OnTwoFactorRecoveryCodeFound — an empty export column
                // must be caught here).
                try
                {
                    var back = CredentialService.ReadRecoveryCode(email);
                    if (!string.Equals(back, recoveryCode, StringComparison.Ordinal))
                        _logs.Log("Error Occurred", "Recovery code save verification FAILED for " + email + " — dobara parha gaya value match nahi karta, export mein khaali dikhega.");
                }
                catch (Exception ex) { _logs.Log("Error Occurred", "Recovery code save verification failed for " + email + ": " + ex.Message); }
                _twoFactorRecoverySavedEmails.Add(email);
                _logs.Log("2FA Setup", "Recovery code saved for " + email + " (Windows Credential Manager).");
            }
            catch (Exception ex)
            {
                _logs.Log("Error Occurred", "Could not save recovery code for " + email + ": " + ex.Message);
            }
        }
        // v0.25 (Item 10, Update 6 step 4): the wizard ended with NO
        // recovery code shown — do NOT complete yet. Restart the SAME
        // session on the Additional security manage page and generate
        // one there ("Generate a new code"). Once per email: if the
        // fallback also shows no code, the wizard completes with the
        // honest "(no recovery code shown)" note. No HasTwoFactor, no
        // toast, no slot free, no auto-close on this path.
        var target = _twoFactorRunningTarget;
        if (!_twoFactorRecoverySavedEmails.Contains(email) && !_twoFactorRecoveryFallbackTried.Contains(email)
            && target != null && string.Equals(target.Email, email, StringComparison.OrdinalIgnoreCase))
        {
            _twoFactorRecoveryFallbackTried.Add(email);
            _logs.Log("2FA Setup", "No recovery code shown for " + email + " — opening the Additional security page to generate one.");
            try
            {
                switch (target.Kind)
                {
                    case TwoFactorKind.BuiltIn:
                        target.Window?.BeginTwoFactorSetup(TwoFactorAdditionalUrl, null);
                        return;
                    case TwoFactorKind.Cdp:
                        if (target.Cdp != null)
                        {
                            _ = target.Cdp.BeginTwoFactorSetupAsync(TwoFactorAdditionalUrl, null)
                                .ContinueWith(t =>
                                {
                                    if (t.IsFaulted) _logs.Log("Error Occurred", "2FA recovery-code fallback failed for " + email + ": " + (t.Exception?.GetBaseException().Message ?? "?"));
                                }, TaskScheduler.Default);
                            return;
                        }
                        break;
                    default:
                        _twoFactorRequestAt[email] = DateTime.UtcNow;
                        try { NativeHostBridge.WriteTwoFactorRequest(email, TwoFactorAdditionalUrl); } catch (Exception ex) { _logs.Log("Error Occurred", "Could not write the 2FA recovery-code fallback request for " + email + ": " + ex.Message); }
                        return;
                }
            }
            catch (Exception ex)
            {
                _logs.Log("Error Occurred", "2FA recovery-code fallback failed for " + email + ": " + ex.Message);
            }
            // Fallback could not start — fall through and complete
            // with the honest note below.
        }
        // v0.41 (Items F + H): the wizard is DONE, but the status
        // must NOT change yet. His rule: Finish -> Outlook opens
        // (user verifies) -> close-confirm dialog (15 s) -> user
        // clicks Close -> ONLY THEN Active + 2FA flag, dashboard
        // included. The v0.25 silent auto-close is GONE (banned by
        // his order): no Window.Close / StopAsync here at all.
        ClearVerificationFor(email);
        RefreshAddTwoFactor(email);
        var codeSaved = _twoFactorRecoverySavedEmails.Contains(email);
        _logs.Log("2FA Setup", "Two-step verification is ON for " + email + (codeSaved ? " (recovery code saved)." : " (no recovery code shown)."));
        DialogService.Toast(L.T("TwoFa_DoneFmt", email));
        // Open Outlook in the SAME session (signed-in) so he can
        // verify everything before the close question.
        NavigateTwoFactorSessionToOutlook(target);
        // Record the pending completion, then ask the close question
        // (one dialog at a time — bulk completions queue behind it).
        _twoFactorPendingCompletion.Add(email);
        QueueFinishConfirm(email);
    }

    // v0.41 (Items F + H): opens Outlook in the wizard's own session.
    // External: the extension navigates its tab on done (content.js);
    // nothing to do here.
    private void NavigateTwoFactorSessionToOutlook(TwoFactorTarget? target)
    {
        if (target == null) return;
        try
        {
            switch (target.Kind)
            {
                case TwoFactorKind.BuiltIn:
                    target.Window?.NavigateTo(BrowserService.OutlookLoginUrl);
                    break;
                case TwoFactorKind.Cdp:
                    if (target.Cdp != null) _ = target.Cdp.NavigateToAsync(BrowserService.OutlookLoginUrl);
                    break;
                default:
                    break;
            }
        }
        catch (Exception ex) { _logs.Log("Error Occurred", "Could not open Outlook after 2FA setup for " + (target.Email ?? "?") + ": " + ex.Message); }
    }

    // v0.41 (Item F): one finish-confirm dialog at a time — a bulk
    // batch that finishes several wizards must never stack modals.
    // The dialog runs on the UI thread (ShowFinishConfirm marshals
    // there); this pump only waits for the answer off-thread.
    private void QueueFinishConfirm(string email)
    {
        if (string.IsNullOrWhiteSpace(email)) return;
        if (_finishConfirmQueue.Contains(email, StringComparer.OrdinalIgnoreCase)) return;
        _finishConfirmQueue.Enqueue(email);
        PumpFinishConfirm();
    }

    private void PumpFinishConfirm()
    {
        if (_finishConfirmShowing) return;
        if (!_finishConfirmQueue.TryDequeue(out var email)) return;
        _finishConfirmShowing = true;
        _ = Task.Run(() =>
        {
            var close = false;
            try { close = DialogService.ShowFinishConfirm(email); } catch { }
            Dispatcher.Invoke(() =>
            {
                _finishConfirmShowing = false;
                if (close) ApplyTwoFactorCompletion(email, closeSession: true);
                // Stay / expiry: the browser stays open, the completion
                // stays pending — the window/session close (or the next
                // dashboard Open) applies it.
                PumpFinishConfirm();
            });
        });
    }

    // v0.41 (Items F + H): THE status change — Active + 2FA flag,
    // saved, Accounts + dashboard refreshed, bulk row Active, slot
    // freed, and (only when the user clicked Close) the session
    // closed gracefully so its cookies flush. Called ONLY from the
    // finish-confirm [Close], from a hand close of the session
    // (ApplyPendingTwoFactorCompletion), or from the next dashboard
    // Open of that account. Never mid-wizard.
    private void ApplyTwoFactorCompletion(string email, bool closeSession)
    {
        if (string.IsNullOrWhiteSpace(email)) return;
        _twoFactorPendingCompletion.Remove(email);
        // Capture the session FIRST — FreeTwoFactorSlot pumps the queue
        // and the next wizard overwrites _twoFactorRunningTarget, so a
        // read after the free could close the NEXT wizard's session.
        var target = _twoFactorRunningTarget;
        var a = _accounts.FirstOrDefault(x =>
            string.Equals(x.Email, email, StringComparison.OrdinalIgnoreCase));
        if (a != null)
        {
            a.HasTwoFactor = true;
            a.Status = LoginStatus.Active;
            try { _db.UpdateAccount(a); } catch (Exception ex) { _logs.Log("Error Occurred", "Could not mark 2FA enabled for " + email + ": " + ex.Message); }
            LoadAccounts();
            RefreshDashboard();
        }
        MarkBulkEntryActive(email);
        FreeTwoFactorSlot(email);
        if (!closeSession) return;
        // Close the session the wizard ran in (graceful — StopAsync
        // closes cleanly first, so the sign-in cookies flush).
        if (target == null || !string.Equals(target.Email, email, StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            switch (target.Kind)
            {
                case TwoFactorKind.BuiltIn:
                    target.Window?.Close();
                    break;
                case TwoFactorKind.Cdp:
                    if (target.Cdp != null) _ = target.Cdp.StopAsync();
                    break;
                default:
                    // External browser: the app cannot close the user's
                    // tab — the extension closes it on the close-tab
                    // request (see background.js). Nothing to do here.
                    try { NativeHostBridge.WriteTwoFactorCloseTab(email); } catch (Exception ex) { _logs.Log("Error Occurred", "Could not write the 2FA close-tab request for " + email + ": " + ex.Message); }
                    break;
            }
        }
        catch { /* a close that fails changes nothing — setup is done */ }
    }

    // v0.41 (Items F + H): applies a pending 2FA completion when the
    // user closes the session by hand (or reopens the account from
    // the dashboard). Returns true when a completion was applied.
    private bool ApplyPendingTwoFactorCompletion(string email)
    {
        if (string.IsNullOrWhiteSpace(email)) return false;
        if (!_twoFactorPendingCompletion.Contains(email)) return false;
        ApplyTwoFactorCompletion(email, closeSession: false);
        return true;
    }

    // v0.41 (Item H): settles an account's status when its browser
    // session closes. 2FA pending -> apply it (Active + 2FA flag).
    // Creation finished with no 2FA queued -> the account is signed
    // in, so a user-closed browser means it is ready (Active).
    // Anything else (abandoned signup, still PendingVerification
    // for another reason) is left alone.
    private void SettleAccountStatusOnSessionClose(string email)
    {
        if (string.IsNullOrWhiteSpace(email)) return;
        if (ApplyPendingTwoFactorCompletion(email)) return;
        if (!_creationFinishedEmails.Contains(email)) return;
        var a = _accounts.FirstOrDefault(x =>
            string.Equals(x.Email, email, StringComparison.OrdinalIgnoreCase));
        if (a == null || a.Status != LoginStatus.PendingVerification) return;
        a.Status = LoginStatus.Active;
        try { _db.UpdateAccount(a); } catch (Exception ex) { _logs.Log("Error Occurred", "Could not mark " + email + " Active on session close: " + ex.Message); }
        LoadAccounts();
        RefreshDashboard();
        _logs.Log("Account Creation Completed", email + " is Active (creation finished, browser closed).");
    }

    // v0.25 (Item 11): a bulk row whose account finished 2FA setup
    // becomes "Active" (terminal success — never retried, never
    // Failed). Only a Done row moves; any other status is left alone.
    private void MarkBulkEntryActive(string email)
    {
        var entry = _bulkQueue.FirstOrDefault(b =>
            string.Equals(b.Email, email, StringComparison.OrdinalIgnoreCase));
        if (entry == null || entry.Status != "Done") return;
        entry.Status = "Active";
        UpdateBulkProgress();
        if (ActiveBulkCount() == 0 && !BulkTwoFactorPending()) FinishBulk();
    }

    // Effective proxy for the updater download. overrideMode: per-account value
    // ("Global"/"" = global setting; "System"/"Custom"/"Free" = override).
    // Returns a ResolvedProxy: Arg is the CLEAN "http://host:port" (never
    // with credentials — .NET ignores URI userinfo for proxy auth, see
    // UpdateService.CreateDownloadClient), User/Pass travel separately and
    // are sent only via WebProxy.Credentials. Free mode without a fetched
    // working proxy falls back to System IP (null Arg).
    // SYNC version — used ONLY by the updater download. Browser opens use
    // the async version below, which tests the proxy first.
    private ResolvedProxy ResolveProxyArg(string? overrideMode)
    {
        var mode = string.IsNullOrEmpty(overrideMode) || overrideMode == ProxyModes.Global
            ? _settings.Current.IpMode : overrideMode;
        if (mode == ProxyModes.Custom)
        {
            var host = (_settings.Current.ProxyHost ?? "").Trim();
            var port = _settings.Current.ProxyPort;
            var target = string.IsNullOrEmpty(host) ? "" : host + ":" + port;
            if (string.IsNullOrEmpty(host) || port <= 0) return new ResolvedProxy(null, null, null, null, ProxyModes.Custom, ProxyFailReasons.NotConfigured, target);
            // v0.25 (Item 12): the SYNC resolver feeds the updater /
            // license HttpClient, which cannot speak SOCKS — a SOCKS5
            // proxy goes direct here (the caller logs the reason),
            // while the browsers still use it via --proxy-server /
            // Firefox user.js.
            if (string.Equals(_settings.Current.ProxyType, ProxyTypes.Socks5, StringComparison.OrdinalIgnoreCase))
                return new ResolvedProxy(null, null, null, null, ProxyModes.Custom, ProxyFailReasons.UnsupportedType, target);
            var arg = ProxyService.NormalizeProxyArg(host + ":" + port);
            if (arg == null) return new ResolvedProxy(null, null, null, null, ProxyModes.Custom, ProxyFailReasons.BadFormat, target);
            var user = (_settings.Current.ProxyUsername ?? "").Trim();
            string? pass = null;
            if (!string.IsNullOrEmpty(user))
            {
                try { pass = CredentialService.Read("Proxy:" + host + ":" + user); } catch { }
            }
            return new ResolvedProxy(arg, string.IsNullOrEmpty(user) ? null : user, pass, null, null);
        }
        if (mode == ProxyModes.Free)
        {
            var last = (_settings.Current.LastFreeProxy ?? "").Trim();
            if (string.IsNullOrEmpty(last)) return new ResolvedProxy(null, null, null, null, null);
            // A poisoned cache (bad format from an old version) is cleared
            // instead of being passed on. The normalized "http://host:port"
            // is a valid WebProxy URI as-is (Free proxies have no login).
            var normalized = ProxyService.NormalizeProxyArg(last);
            if (normalized == null)
            {
                _settings.Current.LastFreeProxy = "";
                try { _settings.Save(); } catch { }
                return new ResolvedProxy(null, null, null, null, null);
            }
            return new ResolvedProxy(normalized, null, null, null, null);
        }
        return new ResolvedProxy(null, null, null, null, null);
    }

    // Async proxy resolution (v0.05, hardened v0.09): Free mode TESTS the
    // cached proxy first (free proxies die within hours — a stale cache was
    // the real "proxy not working" bug), then fetches a fresh working one.
    // v0.09: (a) EVERY value is validated + normalized before use
    // (NormalizeProxyArg — a bad format can never reach the browser, so
    // ERR_NO_SUPPORTED_PROXIES from a malformed --proxy-server cannot
    // happen again); (b) Custom proxies are CONNECTIVITY-TESTED too
    // (before v0.09 only Free was tested — a dead/wrong Custom proxy went
    // straight to the browser); (c) credentials are NEVER embedded in the
    // flag (Chrome 156+ fails every page with ERR_NO_SUPPORTED_PROXIES) —
    // they travel separately for the browser's proxy-auth prompt;
    // (d) a poisoned cached value is cleared, never retried.
    // v0.18 (Item 7): the fallback is NEVER silent any more. Every
    // failure returns FailedMode + FailedReason + FailedTarget, the
    // reason is LOGGED here (per resolution — single + bulk per entry),
    // and the caller warns with the proxy + the reason. Before 0.18 the
    // not-configured / catch-all paths returned FailedMode=null, so the
    // app went to System IP with no dialog and no log at all.
    // Returns a ResolvedProxy. Never throws.
    private async Task<ResolvedProxy> ResolveProxyArgAsync(string? overrideMode)
    {
        // Hoisted so the catch-all can name the mode that failed.
        var mode = string.IsNullOrEmpty(overrideMode) || overrideMode == ProxyModes.Global
            ? _settings.Current.IpMode : overrideMode;
        try
        {
            if (mode == ProxyModes.Custom)
            {
                var host = (_settings.Current.ProxyHost ?? "").Trim();
                var port = _settings.Current.ProxyPort;
                var target = string.IsNullOrEmpty(host) ? "" : host + ":" + port;
                if (string.IsNullOrEmpty(host) || port <= 0)
                {
                    _logs.Log("Proxy Failed", "Custom proxy is not configured (no host/port saved) — opening with System IP.");
                    return new ResolvedProxy(null, null, null, null, ProxyModes.Custom, ProxyFailReasons.NotConfigured, target);
                }
                var proxyType = (_settings.Current.ProxyType ?? "").Trim();
                if (string.IsNullOrEmpty(proxyType)) proxyType = ProxyTypes.Http;
                var arg = ProxyService.NormalizeProxyArg(ProxyService.BuildProxyArg(host, port, proxyType));
                if (arg == null)
                {
                    _logs.Log("Proxy Failed", $"Custom proxy {target} has a bad format — opening with System IP.");
                    return new ResolvedProxy(null, null, null, null, ProxyModes.Custom, ProxyFailReasons.BadFormat, target);
                }
                var user = (_settings.Current.ProxyUsername ?? "").Trim();
                string? pass = null;
                if (!string.IsNullOrEmpty(user))
                {
                    try { pass = CredentialService.Read("Proxy:" + host + ":" + user); } catch { }
                }
                // Connectivity test BEFORE the browser env is created —
                // a dead proxy is never applied (same rule as Free mode).
                // v0.18 (Item 7): the probe is the ACTUAL signup host
                // (signup.live.com), not only ipify — a proxy that
                // reaches ipify may still be blocked for Microsoft.
                var alive = await ProxyService.TestProxyAsync(new ProxyEndpoint(host, port, ""), user, pass, probeUrl: "https://signup.live.com/", proxyType: proxyType);
                if (!alive)
                {
                    _logs.Log("Proxy Failed", $"Custom proxy {target} failed the connection test (signup.live.com did not answer through it) — opening with System IP.");
                    return new ResolvedProxy(null, null, null, null, ProxyModes.Custom, ProxyFailReasons.ConnectionTestFailed, target);
                }
                // v0.25 (Item 12): SOCKS5 + username — Chromium
                // (Edge/Chrome/built-in) cannot log in to a SOCKS5
                // proxy, so a creation there will fail auth; Firefox
                // can (it asks once and remembers). The proxy itself
                // tested alive — this is guidance, not a failure.
                if (proxyType == ProxyTypes.Socks5 && !string.IsNullOrEmpty(user))
                    _logs.Log("Application Started", "SOCKS5 proxy " + target + " has a username: use Firefox for this proxy (Chromium browsers cannot authenticate SOCKS5).");
                // v0.27 (Item 3 extension): this proxy is in the block
                // ledger — Microsoft blocked at least one signup on it
                // (Shoaib's own test: this proxy blocks, a VPN IP
                // works — a datacenter/shared IP has a bad reputation).
                // The proxy is alive, so it still applies — but the
                // user is warned in the log every time and once per
                // session in a dialog: creation ke liye System IP ya
                // VPN behtar hai. The setting is NOT changed (his
                // choice stays his); the warning is the nudge.
                if (ProxyService.IsProxyFlagged(target))
                {
                    var blocks = ProxyService.ProxyBlockCount(target);
                    _logs.Log("Proxy Failed", "Proxy " + target + " se pehle " + blocks + " dafa block aaya hai — ye proxy Microsoft ko flagged lagti hai. Creation ke liye System IP ya VPN use karo, ye proxy block kar sakti hai.");
                    if (!_proxyFlaggedWarned)
                    {
                        _proxyFlaggedWarned = true;
                        DialogService.Show(L.T("Msg_ProxyFlagged", target, blocks), L.T("Title_BrowserOptions"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                }
                return new ResolvedProxy(arg, string.IsNullOrEmpty(user) ? null : user, pass, null, null);
            }
            if (mode == ProxyModes.Free)
            {
                var last = (_settings.Current.LastFreeProxy ?? "").Trim();
                if (!string.IsNullOrEmpty(last))
                {
                    var cached = ProxyService.NormalizeProxyArg(last);
                    if (cached == null)
                    {
                        // Poisoned cache: clear it, then fetch fresh below.
                        _settings.Current.LastFreeProxy = "";
                        try { _settings.Save(); } catch { }
                    }
                    else
                    {
                        var hostPort = cached[(cached.IndexOf("://", StringComparison.Ordinal) + 3)..];
                        var colon = hostPort.LastIndexOf(':');
                        if (colon > 0 && int.TryParse(hostPort[(colon + 1)..], out var p))
                        {
                            var alive = await ProxyService.TestProxyAsync(new ProxyEndpoint(hostPort[..colon].Trim('[', ']'), p, ""), null, null);
                            if (alive) return new ResolvedProxy(cached, null, null, _settings.Current.LastFreeProxyCountry, null);
                        }
                    }
                }
                var country = string.IsNullOrEmpty(_settings.Current.ProxyCountry) ? "Random" : _settings.Current.ProxyCountry;
                var found = await ProxyService.GetWorkingFreeProxyAsync(country);
                if (found == null)
                {
                    _logs.Log("Proxy Failed", "No working free proxy found — opening with System IP.");
                    return new ResolvedProxy(null, null, null, null, ProxyModes.Free, ProxyFailReasons.NoWorkingFreeProxy, null);
                }
                _settings.Current.LastFreeProxy = found.Host + ":" + found.Port;
                _settings.Current.LastFreeProxyCountry = found.Country;
                try { _settings.Save(); } catch { }
                var fresh = ProxyService.NormalizeProxyArg(_settings.Current.LastFreeProxy);
                if (fresh == null)
                {
                    _logs.Log("Proxy Failed", "No working free proxy found — opening with System IP.");
                    return new ResolvedProxy(null, null, null, null, ProxyModes.Free, ProxyFailReasons.NoWorkingFreeProxy, null);
                }
                return new ResolvedProxy(fresh, null, null, found.Country, null);
            }
            return new ResolvedProxy(null, null, null, null, null);
        }
        catch
        {
            // v0.18 (Item 7): a resolution crash is a reason, not a
            // silent System IP — the caller warns with it. System
            // mode never wanted a proxy, so it reports no failure.
            var failedMode = mode == ProxyModes.Custom ? ProxyModes.Custom : mode == ProxyModes.Free ? ProxyModes.Free : null;
            if (failedMode != null)
                _logs.Log("Proxy Failed", "Proxy check failed with an error — opening with System IP.");
            return new ResolvedProxy(null, null, null, null, failedMode, failedMode == null ? null : ProxyFailReasons.ResolutionError, null);
        }
    }

    // v0.18 (Item 7): the proxy-failure warning names the proxy +
    // the reason (localized), never a generic "proxy not working".
    private string ProxyFailReasonText(string? reason) => reason switch
    {
        ProxyFailReasons.NotConfigured => L.T("Ip_ProxyReasonNotConfigured"),
        ProxyFailReasons.BadFormat => L.T("Ip_ProxyReasonBadFormat"),
        ProxyFailReasons.ConnectionTestFailed => L.T("Ip_ProxyReasonTestFailed"),
        ProxyFailReasons.UnsupportedType => L.T("Ip_ProxyReasonUnsupportedType"),
        ProxyFailReasons.ResolutionError => L.T("Ip_ProxyReasonError"),
        _ => L.T("Ip_ProxyReasonError"),
    };

    private string ProxyFailDialogText(ResolvedProxy proxy)
    {
        if (proxy.FailedMode == ProxyModes.Free) return L.T("Ip_FreeFailedOpen");
        var reason = ProxyFailReasonText(proxy.FailedReason);
        return string.IsNullOrEmpty(proxy.FailedTarget)
            ? L.T("Ip_CustomFailedNoTargetFmt", reason)
            : L.T("Ip_CustomFailedFmt", proxy.FailedTarget, reason);
    }

    // Effective IP mode for one bulk entry ("Global" = the global setting).
    private string EffectiveIpMode(BulkEntry e) =>
        string.IsNullOrEmpty(e.IpMode) || e.IpMode == ProxyModes.Global ? _settings.Current.IpMode : e.IpMode;

    // "Global" (use the global setting) is stored as "" on the account.
    private static string IpModeForSave(string? mode) =>
        string.IsNullOrEmpty(mode) || mode == ProxyModes.Global ? "" : mode;

    private async void OpenSignupBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        var username = UsernameFromFullEmail(CrUsername.Text);
        if (!IsValidUsername(username)) { DialogService.Show(L.T("Msg_InvalidUsername"), L.T("Title_InvalidUsername"), MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        if (string.IsNullOrWhiteSpace(CrFirstName.Text) || string.IsNullOrWhiteSpace(CrLastName.Text)) { DialogService.Show(L.T("Msg_MissingName"), L.T("Title_MissingName"), MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        CaptureDefaultRecoveryEmail(CrRecovery.Text.Trim()); // v0.19 (Item 3): first typed address becomes the saved default
        var fill = new BrowserFillData
        {
            Username = username,
            FirstName = CrFirstName.Text.Trim(),
            LastName = CrLastName.Text.Trim(),
            Dob = CrDob.SelectedDate,
            Country = ComboText(CrCountryCombo),
            RecoveryEmail = CrRecovery.Text.Trim(),
            SkipRecoveryEmail = CrSkipRecovery.IsChecked == true,
            SetupTwoFactor = CrSetupTwoFactor.IsChecked == true,
            Password = GetCrPassword()
        };
        await StartSignupAsync(fill, CrFirstName.Text.Trim() + " " + CrLastName.Text.Trim(), ComboText(CrBrowserCombo), ComboText(CrIpModeCombo));
    }

    private void SaveCreatedBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        var username = UsernameFromFullEmail(CrUsername.Text);
        if (!IsValidUsername(username)) { DialogService.Show(L.T("Msg_InvalidUsernameCreated"), L.T("Title_InvalidUsername"), MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        var email = username + "@outlook.com";
        // v0.14: auto-save may already have saved this account when the
        // fill finished - a second insert would throw on the UNIQUE
        // email column. Treat it as already saved, not an error.
        if (_db.EmailExists(email)) { DialogService.Toast(L.T("Msg_SavedCreated")); return; }
        var a = new Account
        {
            ClientName = CrFirstName.Text.Trim() + " " + CrLastName.Text.Trim(),
            AccountName = CrFirstName.Text.Trim() + " " + CrLastName.Text.Trim(),
            Email = email, RecoveryEmail = CrRecovery.Text.Trim(), BrowserProfile = "Default",
            Browser = ComboText(CrBrowserCombo), IpMode = IpModeForSave(ComboText(CrIpModeCombo)),
            Status = LoginStatus.PendingVerification, CreatedAt = DateTime.Now
        };
        try
        {
            a.Id = _db.AddAccount(a);
            var pwd = GetCrPassword();
            if (!string.IsNullOrEmpty(pwd)) { CredentialService.Save(email, pwd); a.HasStoredPassword = true; _db.UpdateAccount(a); }
            _logs.Log("Account Creation Completed", $"Account creation completed for {email}");
            LoadAccounts();
            DialogService.Toast(L.T("Msg_SavedCreated"));
        }
        catch (Exception ex) { DialogService.Show(L.T("Msg_SaveFailed", ex.Message), L.T("Title_DatabaseError"), MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    // ---------- Bulk creation (up to 5 accounts, BATCH model, v0.04) ----------
    // Batch model (Shoaib's correction, 2026-11-27): "Ek saath kitne accounts"
    // is the size of ONE batch. Start opens the first N Pending entries ALL AT
    // ONCE, each in its own browser window/profile, and they all create in
    // parallel. When one finishes, NO next entry starts — the rest stay Pending
    // and run only on the next Start press. (The earlier "refill" idea — keep N
    // active, start the next on finish — is explicitly NOT wanted.)
    private sealed class BulkEntry : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        public string FirstName { get; set; } = "";
        public string LastName { get; set; } = "";
        public string Country { get; set; } = "United States";
        private string _username = "";
        public string Username
        {
            get => _username;
            set
            {
                if (_username == value) return;
                _username = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Username)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Email)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Display)));
            }
        }
        public string DisplayName { get; set; } = "";
        // Dob is a full property (v0.06): the queue row shows DobDisplay,
        // and changing Dob must refresh it (regen button / DobDisplay setter).
        private DateTime? _dob;
        public DateTime? Dob
        {
            get => _dob;
            set
            {
                if (_dob == value) return;
                _dob = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Dob)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DobDisplay)));
            }
        }
        public string RecoveryEmail { get; set; } = "";
        // Per-entry recovery-step skip (0.14, Task 4): set from the bulk
        // form's checkbox when the entry is added (single-create parity).
        // No per-row edit UI exists for bulk entries, so the flag is
        // fixed at add time; the form default follows Settings.
        public bool SkipRecoveryEmail { get; set; } = true;
        // Per-entry 2FA setup (0.16, Task 5): same pattern — set from
        // the bulk form's checkbox at add time; the form default
        // follows Settings. After the entry is saved, its 2FA setup is
        // queued (one window at a time, see QueueTwoFactorSetup).
        public bool SetupTwoFactor { get; set; } = true;
        public string Password { get; set; } = "";
        // Full property (v0.16, Task 8): the Edge fallback changes an
        // entry's browser mid-queue (BuiltIn -> Edge) and the row must
        // show it at once — an auto-property raises no change, so the
        // row would keep showing "Built-in Browser" for an Edge retry.
        private string _browser = "BuiltIn";
        public string Browser
        {
            get => _browser;
            set
            {
                if (_browser == value) return;
                _browser = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Browser)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(BrowserDisplay)));
            }
        }
        // Per-entry IP mode override (0.04): "Global" = use the global IP Mode.
        public string IpMode { get; set; } = "Global";
        public string IpModeDisplay
        {
            get => IpMode switch
            {
                "System" => " • " + L.T("Ip_System"),
                "Custom" => " • " + L.T("Ip_Custom"),
                "Free" => " • " + L.T("Ip_Free"),
                _ => "",
            };
            // Setter exists so a TwoWay binding can never throw on this
            // display property (v0.06 crash fix): maps the shown text back.
            set
            {
                string v = (value ?? "").Replace("•", "").Trim();
                string next = v == L.T("Ip_System") ? "System"
                    : v == L.T("Ip_Custom") ? "Custom"
                    : v == L.T("Ip_Free") ? "Free" : IpMode;
                if (next == IpMode) return;
                IpMode = next;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IpModeDisplay)));
            }
        }
        public string Email
        {
            get => Username.Trim() + "@outlook.com";
            // Setter exists so a TwoWay binding can never throw on this
            // display property (v0.06 crash fix): strips the domain back
            // to the username the record is keyed on.
            set
            {
                string v = (value ?? "").Trim();
                if (v.EndsWith("@outlook.com", StringComparison.OrdinalIgnoreCase))
                    v = v[..^"@outlook.com".Length];
                Username = v.Trim();
            }
        }
        public string DobDisplay
        {
            get => Dob.HasValue ? L.T("Bulk_DobFmt", Dob.Value.ToString("yyyy-MM-dd")) : "";
            // Setter exists so a TwoWay binding can never throw on this
            // display property (v0.06 crash fix — the 0.05 crash was a
            // <Run Text="{Binding DobDisplay}"/> in the queue template:
            // Run.Text binds TwoWay by default in WPF, and a getter-only
            // property throws XamlParseException at template load).
            // Parses "DOB: yyyy-MM-dd" (or any parseable date) back into Dob.
            set
            {
                if (string.IsNullOrWhiteSpace(value)) { Dob = null; return; }
                string v = value.Trim();
                var m = System.Text.RegularExpressions.Regex.Match(v, @"\d{4}-\d{2}-\d{2}");
                if (m.Success && DateTime.TryParseExact(m.Value, "yyyy-MM-dd",
                        System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out var d))
                {
                    Dob = d;
                    return;
                }
                if (DateTime.TryParse(v, out var d2)) Dob = d2;
            }
        }
        public string BrowserDisplay
        {
            get => Browser switch
            {
                "BuiltIn" => "Built-in Browser",
                "Edge" => "Edge — Extension",
                "Chrome" => "Chrome — Extension",
                "Firefox" => "Firefox",
                _ => Browser,
            };
            // Setter exists so a TwoWay binding can never throw on this
            // display property (v0.06 crash fix): maps the shown text back.
            set
            {
                string v = (value ?? "").Trim();
                string next = v switch
                {
                    "Built-in Browser" => "BuiltIn",
                    "Edge — Extension" => "Edge",
                    "Chrome — Extension" => "Chrome",
                    "Firefox" => "Firefox",
                    "BuiltIn" or "Edge" or "Chrome" => v,
                    _ => Browser
                };
                if (next == Browser) return;
                Browser = next;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(BrowserDisplay)));
            }
        }
        // Queue row selection (v0.06: select-to-delete in the bulk queue).
        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }
        private string _status = "Pending";
        public string Status
        {
            get => _status;
            set
            {
                if (_status == value) return;
                _status = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Status)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Display)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsFailed)));
            }
        }
        // v0.16 (Task 6): why this entry failed (FillBlocked page
        // error, browser window closed, save error, skipped by the
        // user...). It is NOT shown in the queue row — it is the audit
        // trail: the log line written at failure time keeps it, and
        // Retry logs it again before clearing it. Status clears on
        // retry, history does not.
        private string _failureReason = "";
        public string FailureReason
        {
            get => _failureReason;
            set
            {
                if (_failureReason == value) return;
                _failureReason = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FailureReason)));
            }
        }
        // v0.27 (Item 3e): the proxy this entry actually ran on
        // ("host:port", from the resolved proxy — never credentials),
        // recorded at StartBulkEntry time. A block is recorded
        // against THIS target in the proxy ledger, and a blocked
        // retry never reuses it. Empty when the entry ran on
        // System IP (nothing to record, nothing to rotate away from).
        public string LastProxyTarget { get; set; } = "";
        // v0.27 (Item 3e): retry this entry in a FRESH browser
        // profile (set by a blocked retry, consumed once by
        // StartBulkEntry). BuiltIn + CDP only — the extension path
        // keeps the persistent profile (the extension lives in it).
        public bool UseFreshProfile { get; set; }
        // v0.27 (Item 3e): the IP mode a queued BLOCKED retry must
        // use (set by RetryBulkEntryAsync, consumed once by the next
        // Start — "System" when the block was on a Custom proxy).
        // "" = no override, the entry's own IP mode applies.
        public string RetryIpMode { get; set; } = "";
        // v0.37 (Item 2): taken-username retries used by the last
        // attempt of this row (captured from the driver on close).
        // A row retry seeds the new session from this — a fresh BARE
        // variant, never the known-taken username FULL again.
        public int TakenAttempts { get; set; }
        // Retry is a Failed-rows-only action (the XAML button is
        // visible only on Failed rows; the code-behind guard uses
        // this too). A live or finished entry can never be retried.
        public bool IsFailed => Status == "Failed";
        // v0.27 (Item 3e): a Blocked row retries too — with a
        // rotated IP + fresh profile (RetryBulkEntryAsync), never
        // the same proxy/profile the block was seen on.
        public bool IsRetriable => Status is "Failed" or "Blocked";
        public string Display => $"{Email} — {FirstName} {LastName} ({Country}) — {Status}";
    }
    private readonly ObservableCollection<BulkEntry> _bulkQueue = new();
    private bool _bulkRunning;
    // v0.27 (Item 3a): batch pacing — the next batch may not start
    // before this time (CreationGapSeconds after the last batch
    // finished; doubled when the last batch saw a Microsoft block).
    // A block is Microsoft-side rate pressure, not a reason to fire
    // the next batch instantly. Set in FinishBulk, waited out in
    // BulkStartBtn_Click with a countdown status line.
    private DateTime _bulkNextStartAt = DateTime.MinValue;
    private bool _bulkHadBlock;

    // v0.14: external-browser creations in flight. StartSignupAsync opens
    // an external browser with NO BrowserWindow, so there is no
    // FillFinished event to hook — the completion marker file
    // (completed-creation.json, polled above) is matched against this
    // record instead. Keyed by the ORIGINAL email; ApplyAcceptedUsername
    // re-keys it when a taken username is retried with a free variant.
    // BulkEntry is set for bulk rows (the queue entry is authoritative
    // there); null for a single create, where the stored form values are
    // used. Removed on completion / block — never persisted to disk.
    private sealed class PendingExternalCreation
    {
        public BulkEntry? Entry { get; set; }
        public string Email { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string Browser { get; set; } = "";
        public string IpMode { get; set; } = "";
        public string Password { get; set; } = "";
        public string RecoveryEmail { get; set; } = "";
        public string FirstName { get; set; } = "";
        public string LastName { get; set; } = "";
        // v0.16 (Task 5): 2FA setup after creation (from the fill data —
        // single form checkbox, bulk per-entry flag, or dashboard box).
        public bool SetupTwoFactor { get; set; } = true;
        // v0.40 (routing watchdog): when this Extension-method launch
        // started, and whether the watchdog already fired for it.
        public DateTime StartedAtUtc { get; set; } = DateTime.UtcNow;
        public bool WatchdogShown { get; set; }
    }
    private readonly Dictionary<string, PendingExternalCreation> _pendingExternalCreations = new(StringComparer.OrdinalIgnoreCase);

    // v0.40 (routing watchdog): last extension activity per email
    // (any marker — fill-status heartbeat, completed, challenge,
    // dob-failed, accepted-username, blocked, 2FA). A pending
    // Extension-method creation with NO activity at all 45 s after
    // launch means the extension is not installed in that browser
    // profile — fail LOUDLY instead of stalling silently.
    private readonly Dictionary<string, DateTime> _extensionLastActivityAt = new(StringComparer.OrdinalIgnoreCase);

    private string GetBulkPassword() => BulkPasswordVisible.Visibility == Visibility.Visible ? BulkPasswordVisible.Text : BulkPassword.Password;

    private void UpdateBulkCount()
    {
        if (BulkCountText != null) BulkCountText.Text = L.T("Bulk_CountFmt", _bulkQueue.Count);
        UpdateBulkSelectedText();
    }

    // v0.06: bulk queue selection count + Select All state.
    private void UpdateBulkSelectedText()
    {
        if (BulkSelectedText == null || !_initialized) return;
        int selected = _bulkQueue.Count(e => e.IsSelected);
        BulkSelectedText.Text = L.T("Mgr_SelectedFmt", selected);
        if (BulkSelectAllCheck != null)
            BulkSelectAllCheck.IsChecked = _bulkQueue.Count > 0 && selected == _bulkQueue.Count;
    }

    private void BulkRowCheck_Changed(object s, RoutedEventArgs e) => UpdateBulkSelectedText();

    private void BulkSelectAllCheck_Click(object s, RoutedEventArgs e)
    {
        bool check = BulkSelectAllCheck.IsChecked == true;
        foreach (var entry in _bulkQueue) entry.IsSelected = check;
        BulkQueueList.Items.Refresh();
        UpdateBulkSelectedText();
    }

    private void BulkDeleteSelectedBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        var selected = _bulkQueue.Where(x => x.IsSelected).ToList();
        if (selected.Count == 0)
        {
            DialogService.Show(L.T("Bulk_SelectFirst"), L.T("Bulk_DeleteTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        // Only Pending / Failed rows may be deleted. A row that is
        // Creating or Waiting verification has a live browser window —
        // deleting it mid-flight would orphan the window, so it is kept.
        // Done rows are kept too (the account is already saved; use Clear
        // to empty the whole queue).
        var deletable = selected.Where(x => x.Status is "Pending" or "Failed").ToList();
        int skipped = selected.Count - deletable.Count;
        if (deletable.Count == 0)
        {
            DialogService.Show(L.T("Bulk_DeleteNone"), L.T("Bulk_DeleteTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (DialogService.Show(L.T("Bulk_DeleteConfirm", deletable.Count), L.T("Bulk_DeleteTitle"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        foreach (var entry in deletable) { _bulkQueue.Remove(entry); ClearVerificationFor(entry.Email); }
        UpdateBulkCount();
        BulkStatusText.Text = L.T("Bulk_DeletedFmt", deletable.Count)
            + (skipped > 0 ? " " + L.T("Bulk_DeleteSkippedFmt", skipped) : "");
        _logs.Log("Application Started", $"Removed {deletable.Count} entr(ies) from the bulk queue." + (skipped > 0 ? $" {skipped} skipped (still creating)." : ""));
    }

    private void UpdateBulkLowResNote()
    {
        if (BulkLowResNote == null) return;
        BulkLowResNote.Visibility = _settings.Current.LowResourceMode ? Visibility.Visible : Visibility.Collapsed;
        // v0.42: Low Resource Mode caps the batch at 2 — the 3/4/5 seg
        // cells go disabled too, and a saved 3-5 clamps back to 2.
        if (_settings.Current.LowResourceMode && _bulkConcurrency > 2) _bulkConcurrency = 2;
        if (BulkSeg2 != null)
        {
            foreach (var b in BulkSegButtons)
            {
                if (b == null) continue;
                bool over = int.TryParse(b.Tag?.ToString(), out int n) && n > 2;
                b.IsEnabled = !_settings.Current.LowResourceMode || !over;
            }
            SetBulkSegVisuals();
        }
    }

    // Batch size from the "Ek saath kitne accounts" selector (2-5, default 2).
    // Low Resource Mode caps it at 2 — more parallel windows need more RAM.
    // v0.42: the combo is gone — 4 .seg buttons (BulkSeg2..5, Tag 2-5).
    private int _bulkConcurrency = 2;
    private Button[] BulkSegButtons => new[] { BulkSeg2, BulkSeg3, BulkSeg4, BulkSeg5 };
    private void BulkSeg_Click(object s, RoutedEventArgs e)
    {
        if (s is Button b && int.TryParse(b.Tag?.ToString(), out int n))
        {
            _bulkConcurrency = Math.Clamp(n, 1, 5);
            SetBulkSegVisuals();
            UpdateBulkLowResNote();
        }
    }
    private void SetBulkSegVisuals()
    {
        if (BulkSeg2 == null) return;
        foreach (var b in BulkSegButtons)
        {
            if (b == null) continue;
            bool active = int.TryParse(b.Tag?.ToString(), out int n) && n == _bulkConcurrency;
            if (active)
            {
                b.Background = new SolidColorBrush(Color.FromRgb(0xF5, 0xA6, 0x23));
                b.Foreground = (Brush)FindResource("SidebarBrush");
            }
            else
            {
                b.ClearValue(Button.BackgroundProperty);
                b.ClearValue(Button.ForegroundProperty);
            }
        }
    }
    private int EffectiveBulkConcurrency()
    {
        var n = _bulkConcurrency;
        if (n < 1) n = 1;
        if (n > 5) n = 5;
        if (_settings.Current.LowResourceMode && n > 2) n = 2;
        return n;
    }

    private int ActiveBulkCount() => _bulkQueue.Count(b => b.Status == "Creating" || b.Status == "Waiting verification");

    // v0.54 (Item 2): a bulk batch is NOT complete while any bulk
    // account's 2FA wizard is still running or queued — the batch used
    // to be declared finished the moment the last creation row left
    // "Creating", while 2FA wizards were still pending (live
    // 2026-12-06: account 2 treated as done when account 1 finished).
    // Every FinishBulk call site checks this first.
    private bool BulkTwoFactorPending()
    {
        if (!string.IsNullOrEmpty(_twoFactorRunningEmail)
            && _bulkQueue.Any(b => string.Equals(b.Email, _twoFactorRunningEmail, StringComparison.OrdinalIgnoreCase)))
            return true;
        return _twoFactorQueue.Any(t => _bulkQueue.Any(b => string.Equals(b.Email, t.Email, StringComparison.OrdinalIgnoreCase)));
    }

    // v0.25 (Item 11): a finished row — Done, 2FA-done Active, or
    // user-closed Account ready. The progress + completion counts
    // include all three; "Done" alone undercounted the batch (an
    // Active row looked unfinished forever).
    private static bool IsBulkDone(BulkEntry b) => b.Status is "Done" or "Active" or "Account ready";

    private BulkEntry? OldestActiveBulkEntry() => _bulkQueue.FirstOrDefault(b => b.Status == "Creating" || b.Status == "Waiting verification");

    private void UpdateBulkProgress()
    {
        if (BulkStatusText == null) return;
        var done = _bulkQueue.Count(IsBulkDone);
        BulkStatusText.Text = L.T("Bulk_ProgressFmt", ActiveBulkCount(), done, _bulkQueue.Count);
    }

    // Bulk "Generate names": country-based first/last names + a FRESH
    // username + email + DOB every time (v0.07, Task 6). The old code only
    // regenerated the username when the field was empty — after adding one
    // account to the queue, Generate changed the names but left the old
    // email behind, so the next Add hit "already taken username".
    private void BulkSuggestNamesBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        var country = ComboText(BulkCountryCombo);
        if (string.IsNullOrEmpty(country)) country = "United States";
        if (!CountryNames.TryGetValue(country, out var names)) names = CountryNames["United States"];
        var rnd = Random.Shared;
        BulkFirstName.Text = names.First[rnd.Next(names.First.Length)];
        BulkLastName.Text = names.Last[rnd.Next(names.Last.Length)];
        BulkUsername.Text = FullEmailFromUsername(BuildUsername(BulkFirstName.Text, BulkLastName.Text));
        BulkDob.SelectedDate = RandomDob18Plus();
    }

    // Per-row regen (queue ↻): new names + new 18+ DOB + a fresh username
    // for that entry (unique inside the queue).
    private void BulkRegenRowBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        if ((s as Button)?.Tag is not BulkEntry entry) return;
        var country = string.IsNullOrEmpty(entry.Country) ? "United States" : entry.Country;
        if (!CountryNames.TryGetValue(country, out var names)) names = CountryNames["United States"];
        var rnd = Random.Shared;
        entry.FirstName = names.First[rnd.Next(names.First.Length)];
        entry.LastName = names.Last[rnd.Next(names.Last.Length)];
        entry.Username = MakeUniqueQueueUsername(BuildUsername(entry.FirstName, entry.LastName), entry);
        entry.Dob = RandomDob18Plus();
        entry.DisplayName = entry.FirstName + " " + entry.LastName;
        BulkQueueList.Items.Refresh();
    }

    private void BulkAddBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        if (_bulkQueue.Count >= 5) { DialogService.Show(L.T("Msg_QueueFull"), L.T("Title_QueueFull"), MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        // Names auto-fill from the country picker when empty (v0.05):
        // the user can change them afterwards.
        var first = BulkFirstName.Text.Trim();
        var last = BulkLastName.Text.Trim();
        if (string.IsNullOrWhiteSpace(first) || string.IsNullOrWhiteSpace(last))
        {
            var country = string.IsNullOrEmpty(ComboText(BulkCountryCombo)) ? "United States" : ComboText(BulkCountryCombo);
            if (!CountryNames.TryGetValue(country, out var cn)) cn = CountryNames["United States"];
            var rnd = Random.Shared;
            if (string.IsNullOrWhiteSpace(first)) { first = cn.First[rnd.Next(cn.First.Length)]; BulkFirstName.Text = first; }
            if (string.IsNullOrWhiteSpace(last)) { last = cn.Last[rnd.Next(cn.Last.Length)]; BulkLastName.Text = last; }
        }
        var username = UsernameFromFullEmail(BulkUsername.Text);
        if (string.IsNullOrEmpty(username))
        {
            username = BuildUsername(first, last);
            BulkUsername.Text = FullEmailFromUsername(username);
        }
        if (!IsValidUsername(username)) { DialogService.Show(L.T("Msg_InvalidUsername"), L.T("Title_InvalidUsername"), MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        // v0.07 (Task 6): a username that is already queued is no longer
        // a blocking error — fresh random digits are appended until it is
        // unique, and the form shows the new email.
        if (_bulkQueue.Any(b => b.Username.Equals(username, StringComparison.OrdinalIgnoreCase)))
        {
            username = MakeUniqueQueueUsername(username);
            BulkUsername.Text = FullEmailFromUsername(username);
            _logs.Log("Account Creation Started", L.T("Bulk_UsernameAutoFmt", username + "@outlook.com"));
        }
        var pwd = GetBulkPassword();
        if (string.IsNullOrEmpty(pwd))
        {
            pwd = BrowserService.GenerateSecurePassword();
            BulkPassword.Password = pwd; BulkPasswordVisible.Text = pwd;
        }
        var browser = ComboText(BulkBrowserCombo);
        if (string.IsNullOrEmpty(browser)) browser = "BuiltIn";
        var ipMode = ComboText(BulkIpModeCombo);
        if (string.IsNullOrEmpty(ipMode)) ipMode = "Global";
        // v0.50 (Item 10 — MANUAL DOB): no auto-pick — an empty DOB
        // stays empty (the user types it on the page); the dice button
        // regenerates a random 18+ date on demand.
        CaptureDefaultRecoveryEmail(BulkRecovery.Text.Trim()); // v0.19 (Item 3): first typed address becomes the saved default
        _bulkQueue.Add(new BulkEntry
        {
            FirstName = first, LastName = last,
            Country = string.IsNullOrEmpty(ComboText(BulkCountryCombo)) ? "United States" : ComboText(BulkCountryCombo),
            Username = username, DisplayName = first + " " + last,
            Dob = BulkDob.SelectedDate, RecoveryEmail = BulkRecovery.Text.Trim(),
            SkipRecoveryEmail = BulkSkipRecovery.IsChecked == true,
            SetupTwoFactor = BulkSetupTwoFactor.IsChecked == true,
            Password = pwd, Browser = browser, IpMode = ipMode
        });
        UpdateBulkCount();
        BulkStatusText.Text = L.T("Bulk_AddedFmt", username + "@outlook.com", _bulkQueue.Count);
        _logs.Log("Account Creation Started", $"Bulk queue: added {username}@outlook.com ({_bulkQueue.Count}/5).");
    }

    // v0.17 (Task 1): the extension NO LONGER shares one pending-fill
    // file — each entry is enqueued as its own file
    // (NativeHostBridge.WritePendingFill -> pending-fills\queue\) and
    // the native host ATOMICALLY CLAIMS the oldest unclaimed fill per
    // browser (FIFO claim queue, ReclaimFill by claimId). The old 4s
    // launch stagger existed only because two windows launched at the
    // same instant would both fetch the LAST written fill; with the
    // queue a slow browser still gets ITS OWN entry's fill, so the
    // stagger is gone and the batch really does open all at once.
    // Built-in windows never used the file (each carries its own
    // fill data). One honest limit stays: two windows in the SAME
    // running browser instance share one extension worker + storage,
    // so they share one claim — the queue is per browser process,
    // not per tab. (Bulk order Firefox -> Edge -> Chrome -> BuiltIn
    // is separate browsers, so the batch model is unaffected.)
    private async void BulkStartBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        if (_bulkRunning) return;
        var pending = _bulkQueue.Where(b => b.Status == "Pending").ToList();
        if (pending.Count == 0)
        {
            var msg = _bulkQueue.Count == 0 ? L.T("Msg_QueueEmpty") : L.T("Bulk_NoPending");
            var title = _bulkQueue.Count == 0 ? L.T("Title_EmptyQueue") : L.T("Title_Queue");
            DialogService.Show(msg, title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        // Batch: take the first N Pending entries and open them ALL AT ONCE.
        // No refill — whatever is still Pending waits for the next Start press.
        // v0.27 (Item 3a): batch pacing — after the previous batch (and
        // twice as long after a Microsoft block) the next batch waits
        // out the gap instead of firing at once. The countdown shows
        // in the status line; the wait is skipped on the very first
        // batch of the session (_bulkNextStartAt is MinValue then).
        if (DateTime.Now < _bulkNextStartAt)
        {
            while (DateTime.Now < _bulkNextStartAt)
            {
                var remain = (int)Math.Ceiling((_bulkNextStartAt - DateTime.Now).TotalSeconds);
                BulkStatusText.Text = L.T("Bulk_NextBatchWaitFmt", remain);
                await Task.Delay(1000);
            }
        }
        _bulkHadBlock = false;
        var batchSize = Math.Min(EffectiveBulkConcurrency(), pending.Count);
        _bulkRunning = true;
        _bulkFinishShown = false; // v0.40 (Item 8): a new batch gets its own completion dialog
        BulkStartBtn.IsEnabled = false; BulkNextBtn.IsEnabled = true; BulkSkipBtn.IsEnabled = true; BulkClearBtn.IsEnabled = false;
        BulkStatusText.Text = L.T("Bulk_BatchFmt", batchSize);
        _logs.Log("Account Creation Started", $"Bulk batch started: {batchSize} account(s) at the same time ({pending.Count} pending in queue).");
        var batch = pending.Take(batchSize).ToList();
        // Pre-resolve proxies before opening anything: Free mode needs a
        // live test/fetch (slow), and each Free entry gets its OWN distinct
        // working proxy. One warning at most if some entry got none.
        var proxies = new Dictionary<BulkEntry, ResolvedProxy>();
        var failedModes = new HashSet<string>();
        // v0.18 (Item 7): the first Custom proxy failure, kept so the
        // ONE summary dialog at the end can name the proxy + reason
        // (failedModes alone only says which mode failed).
        ResolvedProxy? firstCustomFailure = null;
        var freeEntries = batch.Where(e => EffectiveIpMode(e) == ProxyModes.Free).ToList();
        if (freeEntries.Count > 0)
        {
            var country = string.IsNullOrEmpty(_settings.Current.ProxyCountry) ? "Random" : _settings.Current.ProxyCountry;
            var found = await ProxyService.GetWorkingFreeProxiesAsync(country, freeEntries.Count);
            for (var i = 0; i < freeEntries.Count; i++)
            {
                if (i < found.Count)
                {
                    // Already connectivity-tested by the fetch; normalize
                    // the bare "host:port" to the browser form.
                    var normalized = ProxyService.NormalizeProxyArg(found[i].Host + ":" + found[i].Port);
                    proxies[freeEntries[i]] = normalized == null
                        ? new ResolvedProxy(null, null, null, null, ProxyModes.Free, ProxyFailReasons.NoWorkingFreeProxy, null)
                        : new ResolvedProxy(normalized, null, null, found[i].Country, null);
                }
                else
                {
                    proxies[freeEntries[i]] = new ResolvedProxy(null, null, null, null, ProxyModes.Free, ProxyFailReasons.NoWorkingFreeProxy, null);
                }
            }
            if (found.Count < freeEntries.Count)
            {
                failedModes.Add(ProxyModes.Free);
                _logs.Log("Proxy Failed", $"No working free proxy found for {freeEntries.Count - found.Count} of {freeEntries.Count} Free entries — those open with System IP.");
            }
            if (found.Count > 0)
            {
                _settings.Current.LastFreeProxy = found[0].Host + ":" + found[0].Port;
                _settings.Current.LastFreeProxyCountry = found[0].Country;
                try { _settings.Save(); } catch { }
            }
        }
        // Creation tiling (v0.08): snapshot the windows that already
        // exist, so only THIS batch gets tiled afterwards — the user's
        // other windows are never re-arranged. v0.16 (Task 7): the
        // snapshot takes EVERY process object present (no !HasExited
        // filter) — a pre-existing process that exits mid-batch must
        // still count as "before", or it would be mistaken for a
        // batch process below.
        var beforeProcs = _browserProcesses.ToList();
        var beforeWins = _builtInWindows.ToList();
        // v0.16 (Task 7): snapshot the browser WINDOWS that already
        // exist too (handles, not processes) — Firefox -new-window
        // into a running instance opens its window under a PID this
        // launch never owned, so the pre-batch handle set is what
        // tells a NEW batch window apart from one the user already
        // had open.
        var beforeHandles = WindowTilingService.SnapshotBrowserWindows(batch.Select(e => e.Browser).Distinct().ToList());
        foreach (var entry in batch)
        {
            if (!proxies.ContainsKey(entry))
            {
                // v0.27 (Item 3e): a queued BLOCKED retry carries its
                // rotated IP mode on the entry — resolve THAT, not
                // the mode the block was seen on.
                var modeForEntry = string.IsNullOrEmpty(entry.RetryIpMode) ? entry.IpMode : entry.RetryIpMode;
                var resolved = await ResolveProxyArgAsync(modeForEntry);
                proxies[entry] = resolved;
                if (resolved.FailedMode != null)
                {
                    failedModes.Add(resolved.FailedMode);
                    if (resolved.FailedMode == ProxyModes.Custom && firstCustomFailure == null) firstCustomFailure = resolved;
                }
            }
            await StartBulkEntry(entry, proxies[entry], true, string.IsNullOrEmpty(entry.RetryIpMode) ? null : entry.RetryIpMode);
        }
        // Tile just this batch in mini windows (same mechanism as
        // Multi-Window) — 2 → 1x2, 3 → 1x3, 4 → 2x2, 5 → 2x3.
        // v0.16 (Task 7): NO !p.HasExited filter here — Edge/Chrome/
        // Firefox launchers EXIT after handing off (their
        // MainWindowHandle is dead), but the Process object is still
        // the launch record (Id + exe name) the tiler uses to find
        // the real window. Filtering exited processes out is exactly
        // why external bulk windows were never tiled.
        var batchProcs = _browserProcesses.Where(p => !beforeProcs.Contains(p)).ToList();
        var batchWins = _builtInWindows.Except(beforeWins).ToList();
        // v0.17 (Task 2): labels parallel to batchProcs for the
        // tiling failure log ("Chrome alice@outlook.com") — the
        // external entries in launch order, the same order their
        // processes were appended in. A count mismatch just falls
        // back to process name + pid in the log, never a crash.
        var batchLabels = batch.Where(e => e.Browser != "BuiltIn").Select(e => e.Browser + " " + e.Email).ToList();
        TileCreationBatch(batchProcs, batchWins, beforeHandles, batchLabels);
        if (failedModes.Count > 0)
        {
            // Free takes precedence (as before); otherwise the ONE
            // Custom failure names its proxy + reason. Custom in
            // failedModes always has firstCustomFailure set (the
            // loop sets both together), so there is no generic
            // fallback text any more.
            var summaryText = L.T("Ip_FreeFailedOpen");
            if (!failedModes.Contains(ProxyModes.Free) && firstCustomFailure != null)
                summaryText = ProxyFailDialogText(firstCustomFailure);
            DialogService.Show(summaryText, L.T("Title_BrowserOptions"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        UpdateBulkProgress();
    }

    // v0.16 (Task 6): ONE place that marks a bulk entry Failed — it
    // records WHY (FailureReason, kept for the retry log line) as
    // well as the status. Failure sites must not set
    // Status = "Failed" directly, or the reason is lost.
    private void FailBulkEntry(BulkEntry entry, string reason)
    {
        entry.FailureReason = reason;
        entry.Status = "Failed";
    }

    // v0.27 (Item 3e + extension): ONE place that marks a bulk entry
    // Blocked — Microsoft refused THIS signup ("unusual activity"),
    // which is not a generic failure: the row shows a "Blocked" pill
    // (not "Failed"), the proxy target is recorded in the block
    // ledger (so the next creation on it warns, and this row never
    // retries on it), and the batch cooldown doubles. Block sites
    // must not call FailBulkEntry for a block, or the reason + the
    // rotation are lost. A block is terminal for the entry — its
    // pause leaves with it (callers clear verification, like the
    // Failed path does).
    private void BlockBulkEntry(BulkEntry entry, string reason)
    {
        entry.FailureReason = reason;
        entry.Status = "Blocked";
        _bulkHadBlock = true;
        try { ProxyService.RecordProxyBlock(entry.LastProxyTarget); } catch { }
    }

    // v0.27 (Item 3 extension): the ledger target for a SINGLE create
    // (no bulk row, so no LastProxyTarget): the resolved proxy when
    // this attempt resolved one, else the global Custom proxy when
    // that is the effective mode. "" when nothing was used (System
    // IP / Free without a resolved target) — nothing is recorded.
    private string BlockLedgerTargetFor(string? ipModeOverride, ResolvedProxy? resolved)
    {
        var t = ProxyService.BlockLedgerKey(resolved?.Arg);
        if (!string.IsNullOrEmpty(t)) return t;
        var effective = string.IsNullOrEmpty(ipModeOverride) || ipModeOverride == ProxyModes.Global
            ? _settings.Current.IpMode : ipModeOverride;
        if (effective == ProxyModes.Custom)
            return ProxyService.BlockLedgerKey((_settings.Current.ProxyHost ?? "").Trim() + ":" + _settings.Current.ProxyPort);
        return "";
    }

    // v0.27 (Item 5): the VPN tip — the advice Shoaib ordered for
    // every block AND once a day. One dialog, one OK button
    // ("Samajh gaya" — custom label, not the generic OK). The Edge
    // line (Shoaib 2026-11-30 01:26 CST) is appended to every tip:
    // VPN first (loudest, first line), then Microsoft Edge as the
    // best browser for creation.
    // v0.29 (Item 3): the tip is now the premium VpnTipWindow
    // (approved mockup) — NOT DialogService.Show. The message and
    // the Edge line travel separately (the window splits the message
    // into its VPN-card / note paragraphs itself); the Edge line is
    // still appended to every tip, VPN first, Edge second.
    private void ShowVpnTip(string message)
    {
        VpnTipWindow.ShowTip(this, L.T("Title_VpnTip"), message, L.T("Msg_VpnEdgeLine"), okText: L.T("Btn_VpnTipOk"));
    }

    // v0.27 (Item 5): DAILY tip (existing users) — at most once a
    // day, on the first launch of the day. The stamp is the LOCAL
    // date (LastVpnTipShownDate); a same-day relaunch sees it and
    // stays quiet. Never throws — a tip must never break startup.
    private void MaybeShowDailyVpnTip()
    {
        try
        {
            if (_settings.Current.LastVpnTipShownDate.Date == DateTime.Today) return;
            ShowVpnTip(L.T("Msg_VpnTip"));
            _settings.Current.LastVpnTipShownDate = DateTime.Today;
            try { _settings.Save(); } catch { }
        }
        catch { }
    }

    // v0.27 (Item 5): ACTIVATION tip (new users) — the moment the
    // key activates, the tip shows ONCE, and stamps today so the
    // daily rule does not repeat it on a same-day relaunch.
    private void ShowVpnTipAfterActivation()
    {
        try
        {
            ShowVpnTip(L.T("Msg_VpnTip"));
            _settings.Current.LastVpnTipShownDate = DateTime.Today;
            try { _settings.Save(); } catch { }
        }
        catch { }
    }

    // v0.55 (Item 1): ONE-TIME pop-up about the new 2FA mode setting
    // (Auto / Manual) — first launch after the update only. The
    // shown-flag is persisted the moment it has been shown (either
    // button), so it never appears again. "Settings kholo" lands on
    // Settings > General with the 2FA mode option highlighted (amber
    // flash + focus) so the choice is made right there; "Baad mein"
    // just closes — nobody is trapped. Never throws.
    private void MaybeShowTwoFactorModeTip()
    {
        try
        {
            if (_settings.Current.TwoFactorModePopupShown) return;
            var openSettings = Views.TwoFactorModeTipWindow.ShowTip(this);
            _settings.Current.TwoFactorModePopupShown = true;
            try { _settings.Save(); } catch { }
            if (!openSettings) return;
            ShowPage("Settings");
            ShowSettingsTab(0);
            HighlightTwoFactorModeOption();
        }
        catch { }
    }

    // v0.55 (Item 1): amber flash around the 2FA mode option + focus
    // on its combo, so the pop-up's Settings button lands the user
    // exactly on the choice. The flash clears itself after ~2.5 s.
    private void HighlightTwoFactorModeOption()
    {
        try
        {
            SetTwoFactorModeCard.BorderBrush = new SolidColorBrush(Color.FromRgb(0xF5, 0xA6, 0x23));
            SetTwoFactorModeCard.BringIntoView();
            SetTwoFactorMode.Focus();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                try { SetTwoFactorModeCard.BorderBrush = Brushes.Transparent; } catch { }
            };
            timer.Start();
        }
        catch { }
    }

    // v0.27 (Item 5): BLOCK pop-up — the moment Microsoft blocks a
    // creation (proxy OR System IP), this dialog says so and advises
    // a VPN (koi bhi VPN theek hai). The Edge line (Shoaib
    // 2026-11-30 01:26 CST) is appended after the VPN advice:
    // Microsoft Edge is the best browser for account creation
    // (lowest block rate). One pop-up per block event:
    // the 30-minute throttle stops a batch blocking twice, or an
    // immediate retry blocking again, from stacking dialogs — but a
    // block still pops even if the daily tip already showed today.
    // The source is named where known (Apni Proxy / Free IP /
    // System IP); the proxy host/port is NEVER shown (no identifiers
    // in dialogs). No guarantee anywhere: VPN is a suggestion, not a
    // promise that blocks stop.
    // v0.29 (Item 3): the block pop-up is now the premium
    // VpnTipWindow (approved mockup) — NOT DialogService.Show.
    // Same labels (Btn_BlockedVpnOk / Btn_BlockedVpnLater), same
    // 30-minute throttle, same source fragment in the message and
    // the same short Ip_* label in the reason pill — the proxy
    // host/port is NEVER shown anywhere.
    private void ShowBlockedVpnPopup(string? ipMode)
    {
        try
        {
            if ((DateTime.UtcNow - _blockedVpnPopupLastShownUtc).TotalMinutes < 30) return;
            _blockedVpnPopupLastShownUtc = DateTime.UtcNow;
            VpnTipWindow.ShowBlocked(this, L.T("Title_BlockedVpn"), L.T("Msg_BlockedVpnFmt", BlockSourceLabel(ipMode)), L.T("Msg_VpnEdgeLine"), okText: L.T("Btn_BlockedVpnOk"), laterText: L.T("Btn_BlockedVpnLater"), reasonLabel: L.T("VpnTip_ReasonLabel"), sourcePill: BlockSourcePill(ipMode), boldFragment: BlockSourceLabel(ipMode));
        }
        catch { }
    }

    // v0.29 (Item 3): the short label for the block reason pill
    // (Apni Proxy / Free IP / System IP) — the sentence fragment
    // (BlockSourceLabel: "your proxy" / "a free IP" / "your system
    // IP") is what goes INSIDE the message text; the pill shows the
    // short label. Never the raw host:port.
    private string BlockSourcePill(string? ipMode)
    {
        var effective = string.IsNullOrEmpty(ipMode) || ipMode == ProxyModes.Global
            ? _settings.Current.IpMode : ipMode;
        return effective switch
        {
            ProxyModes.Custom => L.T("Ip_Custom"),
            ProxyModes.Free => L.T("Ip_Free"),
            _ => L.T("Ip_System"),
        };
    }

    private string BlockSourceLabel(string? ipMode)
    {
        var effective = string.IsNullOrEmpty(ipMode) || ipMode == ProxyModes.Global
            ? _settings.Current.IpMode : ipMode;
        return effective switch
        {
            ProxyModes.Custom => L.T("VpnTip_SourceProxy"),
            ProxyModes.Free => L.T("VpnTip_SourceFree"),
            _ => L.T("VpnTip_SourceSystem"),
        };
    }

    // v0.16 (Task 6): Retry for ONE failed bulk entry — same details,
    // nothing re-typed. The entry's saved fields (name, username,
    // password, DOB, IP mode, recovery email, SkipRecoveryEmail,
    // SetupTwoFactor) flow into StartBulkEntry exactly like a fresh
    // batch entry, so the post-creation 2FA setup (Task 5) runs the
    // same way through the same flow. This is a WHOLE-ENTRY
    // re-attempt — NOT the username-taken variant retry INSIDE one
    // attempt (0.12/0.15 rules: bare username + fresh digits, then
    // dotted) — the two must never be mixed.
    private async void BulkRetryBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        if ((s as Button)?.Tag is not BulkEntry entry) return;
        await RetryBulkEntryAsync(entry);
    }

    private async Task RetryBulkEntryAsync(BulkEntry entry)
    {
        // Guard: only a Failed or Blocked row can retry. The button
        // is only visible on those rows, but a stale click must not
        // restart a live (Creating / Waiting) or finished (Done)
        // entry.
        if (!entry.IsRetriable) return;
        var wasBlocked = entry.Status == "Blocked";
        // The failure reason stays in the LOG (this line) — the
        // status clears, the history does not. Read BEFORE clearing.
        var previousFailure = string.IsNullOrEmpty(entry.FailureReason) ? "unknown reason" : entry.FailureReason;
        // v0.27 (Item 3e): a BLOCKED row NEVER retries on the same
        // IP/profile the block was seen on. Custom -> System IP for
        // this attempt (the proxy sits in the block ledger); Free ->
        // a fresh free proxy (ResolveProxyArgAsync fetches a new
        // one); System -> System IP, but a fresh browser profile.
        // The rotation is stored on the entry (RetryIpMode) so it
        // survives a queued retry (batch still running) until the
        // next Start press. A plain Failed row retries exactly as
        // before (same details, same IP, same profile).
        string? retryIpMode = null;
        if (wasBlocked)
        {
            entry.UseFreshProfile = true;
            var effective = EffectiveIpMode(entry);
            retryIpMode = effective == ProxyModes.Custom ? ProxyModes.System : effective;
            entry.RetryIpMode = retryIpMode;
            _logs.Log("Account Creation Started", "Bulk queue: retrying BLOCKED " + entry.Email + " on " + retryIpMode + " with a fresh browser profile (previous failure: " + previousFailure + ") — the blocked proxy/profile are not reused.");
        }
        else
        {
            _logs.Log("Account Creation Started", "Bulk queue: retrying " + entry.Email + " with the same details (previous failure: " + previousFailure + ").");
        }
        entry.FailureReason = "";
        entry.Status = "Pending";
        UpdateBulkProgress();
        if (_bulkRunning)
        {
            // A batch is still running — the entry waits in the queue
            // for the next Start press (batch model: no refill
            // mid-batch, the retry is just another Pending entry).
            // RetryIpMode + UseFreshProfile stay on the entry until
            // that Start consumes them.
            BulkStatusText.Text = L.T("Bulk_RetryQueuedFmt", entry.Email);
            return;
        }
        // No batch running — retry right now, in its own window,
        // through the SAME StartBulkEntry flow as a fresh batch entry
        // (proxy resolved fresh from the entry's own IP mode, like
        // BulkStartBtn_Click does per entry). No separate creation
        // path exists for retry.
        _bulkRunning = true;
        _bulkFinishShown = false; // v0.40 (Item 8): a new batch gets its own completion dialog
        BulkStartBtn.IsEnabled = false; BulkNextBtn.IsEnabled = true; BulkSkipBtn.IsEnabled = true; BulkClearBtn.IsEnabled = false;
        BulkStatusText.Text = L.T("Bulk_RetryingFmt", entry.Email);
        var resolved = await ResolveProxyArgAsync(retryIpMode ?? entry.IpMode);
        if (resolved.FailedMode != null)
            DialogService.Show(ProxyFailDialogText(resolved), L.T("Title_BrowserOptions"), MessageBoxButton.OK, MessageBoxImage.Warning);
        await StartBulkEntry(entry, resolved, true, retryIpMode);
        UpdateBulkProgress();
    }

    private async Task StartBulkEntry(BulkEntry entry, ResolvedProxy? resolvedProxy = null, bool proxyResolved = false, string? ipModeOverride = null)
    {
        entry.Status = "Creating";
        // v0.27 (Item 3e): remember the proxy THIS attempt runs on
        // (for the block ledger — a later block is recorded against
        // this target, never guessed). Only overwrite when this call
        // actually resolved one: the built-in Edge fallback re-enters
        // with no proxy, and must not erase the first attempt's target.
        var targetNow = ProxyService.BlockLedgerKey(resolvedProxy?.Arg);
        if (!string.IsNullOrEmpty(targetNow)) entry.LastProxyTarget = targetNow;
        // v0.27 (Item 3e): a blocked retry runs on a FRESH profile —
        // consumed once here, so a later retry does not keep forcing
        // fresh dirs (and the extension path never sees it: it keeps
        // the persistent profile — see OpenAccountAsync). The rotated
        // IP mode is consumed the same way.
        var freshProfile = entry.UseFreshProfile;
        entry.UseFreshProfile = false;
        entry.RetryIpMode = "";
        var fill = new BrowserFillData { Username = entry.Username, FirstName = entry.FirstName, LastName = entry.LastName, Dob = entry.Dob, Country = entry.Country, RecoveryEmail = entry.RecoveryEmail, SkipRecoveryEmail = entry.SkipRecoveryEmail, SetupTwoFactor = entry.SetupTwoFactor, Password = entry.Password, TakenAttempts = entry.TakenAttempts };
        var (window, cdp) = await StartSignupAsync(fill, entry.DisplayName, entry.Browser, ipModeOverride ?? entry.IpMode, resolvedProxy, proxyResolved, false, isBulk: true, bulkEntry: entry, freshProfile: freshProfile);
        if (window != null)
        {
            // v0.16 (Task 8): a window closed BY the Edge fallback is
            // not a failed entry — its Edge retry is still Creating.
            window.Closed += (_, _) => { entry.TakenAttempts = Math.Max(entry.TakenAttempts, window.TakenAttempts); if (_bulkFallbackClosing.Remove(window)) return; OnBulkWindowClosed(entry, window.Outcome); };
            // The fill engine reached the mailbox for THIS entry: save it
            // as Done (per-window precision — not the oldest-active guess).
            window.FillFinished += (_, _) =>
            {
                if (entry.Status == "Done") return;
                try { SaveBulkEntry(entry); entry.Status = "Done"; }
                catch (Exception ex)
                {
                    FailBulkEntry(entry, "Bulk save failed: " + ex.Message);
                    _logs.Log("Error Occurred", "Bulk save failed for " + entry.Email + ": " + ex.Message);
                    DialogService.Show(L.T("Msg_BulkSaveFailed", entry.Email, ex.Message), L.T("Title_SaveFailed"), MessageBoxButton.OK, MessageBoxImage.Error);
                }
                // v0.16 (Task 3, F1): this entry's verification is over.
                ClearVerificationFor(entry.Email);
                UpdateBulkProgress();
                // v0.16 (Task 5): saved — queue this entry's 2FA setup
                // (one window at a time; a Failed entry never queues).
                MaybeQueueTwoFactorAfterCreation(new TwoFactorTarget(entry.Email, TwoFactorKind.BuiltIn, window: window), entry.Status == "Done" && entry.SetupTwoFactor);
                if (ActiveBulkCount() == 0 && !BulkTwoFactorPending()) FinishBulk();
            };
            // Microsoft refused this signup (v0.08): mark Failed + record
            // the page error so the user sees the real creation rate.
            // v0.16 (Task 8): EXCEPT when the built-in browser was the
            // one blocked — then this entry falls back to installed
            // Edge ONCE (same details, IP re-resolved fresh from the
            // entry's own IP mode), the row visibly becomes Edge, and
            // the dead built-in window closes. FillBlocked fires once
            // per window, and the Edge attempt has no built-in window,
            // so this cannot loop — the Edge attempt's own block (CDP
            // handler below, or the extension marker poll) marks
            // Failed normally. No Edge installed = Failed as before.
            // v0.43 (Item 11): NO pure-log subscriptions here — the
            // single-create wiring in StartSignupAsync already logs
            // FillDobFailed / FillWriteFailed / FillSetupHandled /
            // FillLoading / FillSetupStuck / FillProxyFailed for this
            // same driver (bulk entries run through StartSignupAsync),
            // and a second identical handler logged every failure
            // TWICE with the same timestamp. Only the bulk-specific
            // handlers stay: FillFinished (save this row) and
            // FillBlocked (per-entry block handling).
            window.FillBlocked += (_, ev) =>
            {
                if (entry.Status == "Done") return;
                if (entry.Browser == "BuiltIn" && IsEdgeInstalled())
                {
                    _logs.Log("Account Creation Blocked", "Built-in browser blocked " + entry.Email + " (" + ev.Text + ") — falling back to installed Edge.");
                    BulkStatusText.Text = L.T("Bulk_BlockedEdgeFallbackFmt", entry.Email);
                    // v0.51 (Item 6): NON-MODAL — same reason as the
                    // single-create fallback above: the old modal gated
                    // the Edge retry on an OK click. Toast + log +
                    // status carry the block and the remedy; the retry
                    // starts at once with the same queue entry (same
                    // username — a taken rename stays renamed).
                    DialogService.Toast(L.T("Msg_BuiltinBlockFallbackFmt", ev.Text), L.T("Title_BuiltinBlockFallback"));
                    _logs.Log("Account Creation Blocked", L.T("Msg_BuiltinBlockFallbackGuidance"));
                    entry.Browser = "Edge";
                    _bulkFallbackClosing.Add(window);
                    ClearVerificationFor(entry.Email);
                    UpdateBulkProgress();
                    _ = StartBulkEntry(entry, null, false);
                    try { window.Close(); } catch { }
                    return;
                }
                // v0.27 (Item 3e): a block is a "Blocked" row, not a
                // generic "Failed" — the pill, the ledger, and the
                // retry rotation all key off this status.
                BlockBulkEntry(entry, string.IsNullOrEmpty(ev.Text) ? "Microsoft blocked account creation" : ev.Text);
                // v0.27 (Item 5): block pop-up — VPN advice, once per
                // block event (30-min throttle inside).
                ShowBlockedVpnPopup(entry.IpMode);
                BulkStatusText.Text = L.T("Bulk_BlockedFmt", entry.Email, ev.Text);
                _logs.Log("Account Creation Blocked", "Microsoft blocked account creation for " + entry.Email + ": " + ev.Text + BlockedContext("BuiltIn", entry.IpMode));
                // v0.16 (Task 3, F2): the flow is dead, its pause goes too.
                ClearVerificationFor(entry.Email);
                UpdateBulkProgress();
                if (ActiveBulkCount() == 0 && !BulkTwoFactorPending()) FinishBulk();
            };
        }
        else if (cdp != null)
        {
            cdp.Exited += (_, _) => { entry.TakenAttempts = Math.Max(entry.TakenAttempts, cdp.TakenAttempts); OnBulkWindowClosed(entry, cdp.Outcome); };
            // CDP session (v0.14, Task 2): same per-entry precision as
            // the built-in window above — FillFinished saves THIS row.
            cdp.FillFinished += (_, _) =>
            {
                if (entry.Status == "Done") return;
                try { SaveBulkEntry(entry); entry.Status = "Done"; }
                catch (Exception ex)
                {
                    FailBulkEntry(entry, "Bulk save failed: " + ex.Message);
                    _logs.Log("Error Occurred", "Bulk save failed for " + entry.Email + ": " + ex.Message);
                    DialogService.Show(L.T("Msg_BulkSaveFailed", entry.Email, ex.Message), L.T("Title_SaveFailed"), MessageBoxButton.OK, MessageBoxImage.Error);
                }
                // v0.16 (Task 3, F1): this entry's verification is over.
                ClearVerificationFor(entry.Email);
                UpdateBulkProgress();
                // v0.16 (Task 5): saved — queue this entry's 2FA setup
                // (one window at a time; a Failed entry never queues).
                MaybeQueueTwoFactorAfterCreation(new TwoFactorTarget(entry.Email, TwoFactorKind.Cdp, cdp: cdp), entry.Status == "Done" && entry.SetupTwoFactor);
                if (ActiveBulkCount() == 0 && !BulkTwoFactorPending()) FinishBulk();
            };
            // v0.43 (Item 11): NO pure-log subscriptions here — the
            // single-create wiring in StartSignupAsync already logs
            // FillDobFailed / FillWriteFailed / FillSetupHandled /
            // FillLoading / FillSetupStuck / FillProxyFailed for this
            // same driver (bulk entries run through StartSignupAsync),
            // and a second identical handler logged every failure
            // TWICE with the same timestamp. Only the bulk-specific
            // handlers stay: FillFinished (save this row) and
            // FillBlocked (per-entry block handling).
            cdp.FillBlocked += (_, ev) =>
            {
                if (entry.Status == "Done") return;
                // v0.27 (Item 3e): a block is a "Blocked" row, not a
                // generic "Failed" — the pill, the ledger, and the
                // retry rotation all key off this status.
                BlockBulkEntry(entry, string.IsNullOrEmpty(ev.Text) ? "Microsoft blocked account creation" : ev.Text);
                // v0.27 (Item 5): block pop-up — VPN advice, once per
                // block event (30-min throttle inside).
                ShowBlockedVpnPopup(entry.IpMode);
                BulkStatusText.Text = L.T("Bulk_BlockedFmt", entry.Email, ev.Text);
                _logs.Log("Account Creation Blocked", "Microsoft blocked account creation for " + entry.Email + ": " + ev.Text + BlockedContext(entry.Browser, entry.IpMode));
                // v0.16 (Task 3, F2): the flow is dead, its pause goes too.
                ClearVerificationFor(entry.Email);
                UpdateBulkProgress();
                if (ActiveBulkCount() == 0 && !BulkTwoFactorPending()) FinishBulk();
            };
        }
        entry.Status = "Waiting verification";
        UpdateBulkProgress();
    }

    // v0.25 (Item 11): a bulk window closed — judged by what it DID
    // (the driver's Outcome), not by the fact that it closed. The old
    // code failed EVERY still-active row here, so an account that was
    // created and then closed by the user showed "Failed":
    //   TwoFactorDone -> "Active" (MarkBulkEntryActive already ran
    //     before the auto-close, so this is only a race guard)
    //   Created -> save if needed + "Account ready"
    //   Done row closed by the user -> "Account ready" (not Failed,
    //     not silently staying Done)
    //   no creation evidence (Unknown/Failed, still Creating /
    //     Waiting verification) -> "Failed" + reason (unchanged)
    // No refill in batch model — the next batch starts on the user's
    // next Start press.
    private void OnBulkWindowClosed(BulkEntry entry, CreationOutcome? outcome = null)
    {
        if (!_bulkRunning) return;
        outcome ??= CreationOutcome.Unknown();
        // Already terminal: a 2FA-completed row is Active, a finished
        // row the user closed is Account ready — never touched again.
        if (entry.Status is "Active" or "Account ready") return;
        if (outcome.Kind == CreationOutcomeKind.TwoFactorDone)
        {
            // The wizard finished; the row is Done by now (FillFinished
            // fired before 2FA started). MarkBulkEntryActive ran in
            // OnTwoFactorCompleted before the auto-close — this only
            // covers a close that raced ahead of it (and its FinishBulk
            // call, so the guard below never double-finishes).
            if (entry.Status == "Done") MarkBulkEntryActive(entry.Email);
            ClearVerificationFor(entry.Email);
            UpdateBulkProgress();
            if (ActiveBulkCount() == 0 && entry.Status != "Active" && !BulkTwoFactorPending()) FinishBulk();
            return;
        }
        if (outcome.Kind == CreationOutcomeKind.Created || entry.Status == "Done")
        {
            // The account WAS created (fill finished, or the driver saw
            // a post-creation step) — save it if the save never ran,
            // then the row is done for good.
            if (entry.Status != "Done")
            {
                try { SaveBulkEntry(entry); }
                catch (Exception ex)
                {
                    FailBulkEntry(entry, "Bulk save failed: " + ex.Message);
                    _logs.Log("Error Occurred", "Bulk save failed for " + entry.Email + ": " + ex.Message);
                    UpdateBulkProgress();
                    if (ActiveBulkCount() == 0 && !BulkTwoFactorPending()) FinishBulk();
                    return;
                }
            }
            entry.Status = "Account ready";
            _logs.Log("Account Creation Completed", "Bulk queue: browser window closed for " + entry.Email + " after the account was created — Account ready.");
            ClearVerificationFor(entry.Email);
            UpdateBulkProgress();
            if (ActiveBulkCount() == 0 && !BulkTwoFactorPending()) FinishBulk();
            return;
        }
        if (entry.Status != "Creating" && entry.Status != "Waiting verification") return;
        var reason = outcome.Kind == CreationOutcomeKind.Failed && !string.IsNullOrEmpty(outcome.Reason)
            ? outcome.Reason
            : "Browser window closed before completion";
        FailBulkEntry(entry, reason);
        _logs.Log("Account Creation Started", "Bulk queue: browser window closed before completion for " + entry.Email + " (" + reason + ").");
        // v0.16 (Task 3, F2): the window is gone, its pause goes too.
        ClearVerificationFor(entry.Email);
        UpdateBulkProgress();
        if (ActiveBulkCount() == 0 && !BulkTwoFactorPending()) FinishBulk();
    }

    private void BulkNextBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        if (!_bulkRunning) return;
        var entry = OldestActiveBulkEntry();
        if (entry == null) return;
        try { SaveBulkEntry(entry); entry.Status = "Done"; }
        catch (Exception ex)
        {
            FailBulkEntry(entry, "Bulk save failed: " + ex.Message);
            _logs.Log("Error Occurred", "Bulk save failed for " + entry.Email + ": " + ex.Message);
            DialogService.Show(L.T("Msg_BulkSaveFailed", entry.Email, ex.Message), L.T("Title_SaveFailed"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
        // v0.16 (Task 3, F1): the user marked this entry done — its
        // verification is over, whatever the window was waiting on.
        ClearVerificationFor(entry.Email);
        UpdateBulkProgress();
        if (ActiveBulkCount() == 0 && !BulkTwoFactorPending()) FinishBulk();
    }

    private void BulkSkipBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        if (!_bulkRunning) return;
        var entry = OldestActiveBulkEntry();
        if (entry == null) return;
        FailBulkEntry(entry, "Skipped by the user");
        _logs.Log("Account Creation Started", "Bulk queue: skipped " + entry.Email + ".");
        // v0.16 (Task 3, F2): a skipped entry is not verified anymore.
        ClearVerificationFor(entry.Email);
        UpdateBulkProgress();
        if (ActiveBulkCount() == 0 && !BulkTwoFactorPending()) FinishBulk();
    }

    // v0.40 (Item 8): a second completion event while the dialog is
    // open used to stack a second modal on top of it — the top one
    // can end up behind the browser window while the main window
    // sits disabled, which reads as "the tool is stuck and the
    // pop-up does not click". One dialog per batch; reset when a new
    // batch starts (BulkStartBtn_Click / bulk retry).
    private bool _bulkFinishShown;

    private void FinishBulk()
    {
        if (_bulkFinishShown) return;
        _bulkFinishShown = true;
        var done = _bulkQueue.Count(IsBulkDone);
        var pending = _bulkQueue.Count(b => b.Status == "Pending");
        _bulkRunning = false;
        // v0.27 (Item 3a): the next batch waits out the creation gap
        // (CreationGapSeconds, doubled when this batch saw a Microsoft
        // block — rate pressure, not a reason to fire again at once).
        // The flag is read here, before the next Start clears it.
        var gapSeconds = Math.Max(0, _settings.Current.CreationGapSeconds);
        if (_bulkHadBlock) gapSeconds *= 2;
        _bulkNextStartAt = gapSeconds > 0 ? DateTime.Now.AddSeconds(gapSeconds) : DateTime.MinValue;
        BulkStartBtn.IsEnabled = true; BulkNextBtn.IsEnabled = false; BulkSkipBtn.IsEnabled = false; BulkClearBtn.IsEnabled = true;
        var msg = L.T("Bulk_CompleteFmt", done, _bulkQueue.Count);
        if (pending > 0) msg += " " + L.T("Bulk_CompletePendingFmt", pending);
        BulkStatusText.Text = msg;
        // v0.16 (Task 3, F1/F7): the batch drained — every BULK pause
        // is over. Only bulk emails are cleared (a concurrent single
        // create / Test Login pause survives, it is not this batch's).
        foreach (var b in _bulkQueue.ToList()) ClearVerificationFor(b.Email);
        LoadAccounts();
        DialogService.Show(msg, L.T("Title_BulkCreation"), MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void BulkClearBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        if (_bulkRunning) { DialogService.Show(L.T("Msg_BulkRunning"), L.T("Title_BulkRunning"), MessageBoxButton.OK, MessageBoxImage.Information); return; }
        // v0.16 (Task 3, F2): the queue is gone — no queued pause survives it.
        foreach (var b in _bulkQueue.ToList()) ClearVerificationFor(b.Email);
        _bulkQueue.Clear();
        UpdateBulkCount();
        BulkStatusText.Text = L.T("Bulk_Cleared");
    }

    private void SaveBulkEntry(BulkEntry entry)
    {
        // v0.14 duplicate guard: a bulk row completed twice (built-in
        // FillFinished + external completed marker for the same entry)
        // must not throw on the UNIQUE email column.
        if (_db.EmailExists(entry.Email))
        {
            _logs.Log("Account Creation Completed", "Bulk account " + entry.Email + " is already in Account Manager - save skipped (duplicate).");
            return;
        }
        var a = new Account
        {
            ClientName = entry.FirstName + " " + entry.LastName,
            AccountName = string.IsNullOrWhiteSpace(entry.DisplayName) ? entry.Email : entry.DisplayName,
            Email = entry.Email, RecoveryEmail = entry.RecoveryEmail, BrowserProfile = "Default",
            Browser = entry.Browser, IpMode = IpModeForSave(entry.IpMode),
            // v0.41 (Item G): the profile dir the creation session
            // actually ran on (stashed at FillFinished).
            EffectiveProfileDir = _effectiveProfileDirByEmail.TryGetValue(entry.Email, out var dir) ? dir : "",
            Status = LoginStatus.PendingVerification, CreatedAt = DateTime.Now
        };
        a.Id = _db.AddAccount(a);
        // v0.41 (Item H): creation finished — a hand close of this
        // session (no 2FA queued) means the account is Active.
        _creationFinishedEmails.Add(entry.Email);
        if (!string.IsNullOrEmpty(entry.Password)) { CredentialService.Save(entry.Email, entry.Password); a.HasStoredPassword = true; _db.UpdateAccount(a); }
        _logs.Log("Account Creation Completed", $"Bulk account saved: {entry.Email}");
    }

    // ---------- Verification ----------
    // Extension accepted-username: the content script writes
    // accepted-username.json when a taken username is retried with a free
    // variant. The 2-second resource timer calls this; it applies the
    // accepted variant to the matching bulk entry or create form.
    private void PollAcceptedUsername()
    {
        var taken = NativeHostBridge.TryTakeAcceptedUsername();
        if (taken == null) return;
        NoteExtensionActivity(taken.Value.OriginalEmail);
        ApplyAcceptedUsername(taken.Value.OriginalEmail, taken.Value.Username);
    }

    // v0.08 (Task 4e): the extension reports a Microsoft creation block
    // (blocked-creation.json) for installed browsers. Record the outcome
    // (created / blocked + page error) and mark the matching bulk entry
    // Failed so the user sees the real creation rate. Reporting only.
    private void PollBlockedCreation()
    {
        var blocked = NativeHostBridge.TryTakeBlockedCreation();
        if (blocked == null) return;
        var email = blocked.Value.OriginalEmail;
        NoteExtensionActivity(email);
        // v0.16 (Task 8): the pending record knows which browser + IP
        // mode this external attempt ran on — the log names them.
        var pendingCtx = _pendingExternalCreations.TryGetValue(email, out var pending)
            ? BlockedContext(pending.Browser, pending.IpMode) : "";
        _logs.Log("Account Creation Blocked", "Microsoft blocked account creation for " + email + ": " + blocked.Value.Text + pendingCtx);
        var entry = _bulkQueue.FirstOrDefault(b => string.Equals(b.Email, email, StringComparison.OrdinalIgnoreCase));
        if (entry != null && (entry.Status == "Creating" || entry.Status == "Waiting verification"))
        {
            // v0.27 (Item 3e): the extension's block is a "Blocked"
            // row, not "Failed" — same pill/ledger/rotation as the
            // built-in + CDP block handlers above.
            BlockBulkEntry(entry, string.IsNullOrEmpty(blocked.Value.Text) ? "Microsoft blocked account creation" : blocked.Value.Text);
            // v0.27 (Item 5): block pop-up — VPN advice, once per
            // block event (30-min throttle inside).
            ShowBlockedVpnPopup(entry.IpMode);
            BulkStatusText.Text = L.T("Bulk_BlockedFmt", entry.Email, blocked.Value.Text);
            // v0.16 (Task 3, F2): blocked is terminal for this entry —
            // its pause goes even while the batch keeps running.
            ClearVerificationFor(email);
            UpdateBulkProgress();
            if (_bulkRunning && ActiveBulkCount() == 0 && !BulkTwoFactorPending()) FinishBulk();
        }
        else if (entry == null)
        {
            // v0.14: no bulk row - a SINGLE external create was blocked.
            // Before this the single path showed nothing (only the
            // built-in FillBlocked handler updated the status text).
            CreateStatusText.Text = L.T("Bw_BlockedFmt", blocked.Value.Text);
            _pendingExternalCreations.Remove(email);
            // v0.16 (Task 3, F2): the flow is dead, its pause goes too.
            ClearVerificationFor(email);
        }
    }

    // v0.14: the extension reports a completed fill in an external
    // browser (completed-creation.json). The 2-second resource timer
    // calls this; it auto-saves the matching account into the Manager
    // (external browsers have no BrowserWindow / FillFinished event).
    private void PollCompletedCreation()
    {
        var originalEmail = NativeHostBridge.TryTakeCompletedCreation();
        if (originalEmail == null) return;
        NoteExtensionActivity(originalEmail);
        ApplyCompletedCreation(originalEmail);
    }

    // v0.40 (routing watchdog): one place that records "the extension
    // just reported something for this email" — called by every
    // marker poll below, so the watchdog sees ALL extension
    // activity, not just the heartbeat.
    private void NoteExtensionActivity(string email)
    {
        if (string.IsNullOrWhiteSpace(email)) return;
        _extensionLastActivityAt[email] = DateTime.UtcNow;
    }

    // v0.40: the extension's liveness heartbeat (fill-status.json,
    // written by the native host on every fill step change). PEEK
    // only — the file stays for the next poll.
    private void PollExtensionHeartbeat()
    {
        var hs = NativeHostBridge.TryPeekFillStatus();
        if (hs == null) return;
        NoteExtensionActivity(hs.Value.OriginalEmail);
    }

    // v0.40 (routing watchdog): an Extension-method launch with NO
    // marker activity at all 45 s after launch means the extension
    // is not installed in that browser profile — the browser opened
    // with NO driver, and the app would otherwise wait forever on
    // marker polls that never arrive. Fail LOUDLY: log it, ask once
    // whether to switch to CDP (which needs no extension), and fail
    // the entry so the batch moves on. "Keep waiting" (No) silences
    // this launch only — the pending record stays, so a late
    // extension report can still complete the creation.
    private void PollExtensionWatchdog()
    {
        var now = DateTime.UtcNow;
        foreach (var pend in _pendingExternalCreations.Values.ToList())
        {
            if (pend.WatchdogShown) continue;
            if ((now - pend.StartedAtUtc).TotalSeconds < 45) continue;
            var last = _extensionLastActivityAt.TryGetValue(pend.Email, out var at) ? at : DateTime.MinValue;
            if (last >= pend.StartedAtUtc) continue; // the extension reported during this launch
            pend.WatchdogShown = true;
            _logs.Log("Error Occurred", "Extension ne 45 s mein " + pend.Email + " ke liye " + pend.Browser + " mein kuch report nahi kiya — extension is browser profile mein installed nahi lagti. CDP method par switch kar lein ya extension install karein.");
            var switchToCdp = DialogService.Confirm(
                L.T("ExtWatchdog_MsgFmt", pend.Email, pend.Browser),
                L.T("ExtWatchdog_Title"));
            if (switchToCdp)
            {
                _settings.Current.ExternalFillMethod = CdpBrowserService.FillMethodCdp;
                try { _settings.Save(); } catch { }
                LoadBrowserOptions();
                LoadSettingsIntoUi();
                UpdateFillMethodText();
                _logs.Log("Application Started", "Fill method switched to CDP (" + pend.Email + " — extension not responding in " + pend.Browser + "). Dobara Start dabayein — ab CDP se chalega.");
            }
            if (pend.Entry != null)
            {
                FailBulkEntry(pend.Entry, "Extension not responding in " + pend.Browser + " — extension is profile mein installed nahi. CDP par switch karke dobara try karein.");
                ClearVerificationFor(pend.Email);
                UpdateBulkProgress();
                if (_bulkRunning && ActiveBulkCount() == 0 && !BulkTwoFactorPending()) FinishBulk();
            }
            else
            {
                CreateStatusText.Text = "Extension " + pend.Browser + " mein jawab nahi de rahi — CDP par switch kar ke dobara Start dabayein.";
                ClearVerificationFor(pend.Email);
            }
        }
    }

    // v0.25 (Item 10, extension path): the 2FA wizard in an installed
    // browser has no BrowserWindow / CDP session, so its ONLY outcome
    // signal is the marker files the native host writes (twoFactorKey /
    // twoFactorRecoveryCode / twoFactorDone / twoFactorCodeRequest —
    // same pattern as completed-creation). Polled on the 2-second
    // resource timer, like the other extension markers. A code request
    // is answered with a fresh TOTP from the key the wizard already
    // showed (saved in Credential Manager) — the host serves it to
    // the extension on getTwoFactorCode. 120 s with no marker activity
    // at all means the extension never reported back: fall back to a
    // fresh built-in window (OpenTwoFactorFallbackWindowAsync) ONCE
    // per email, and stop answering that email's extension code
    // requests, so two wizards never drive the same account.
    private void PollTwoFactorMarkers()
    {
        var key = NativeHostBridge.TryTakeTwoFactorKey();
        if (key != null)
        {
            _twoFactorLastActivityAt[key.Value.Email] = DateTime.UtcNow;
            NoteExtensionActivity(key.Value.Email);
            OnTwoFactorKeyFound(key.Value.Email, key.Value.Key);
        }
        var recovery = NativeHostBridge.TryTakeTwoFactorRecoveryCode();
        if (recovery != null)
        {
            _twoFactorLastActivityAt[recovery.Value.Email] = DateTime.UtcNow;
            NoteExtensionActivity(recovery.Value.Email);
            OnTwoFactorRecoveryCodeFound(recovery.Value.Email, recovery.Value.Code);
        }
        var done = NativeHostBridge.TryTakeTwoFactorDone();
        if (done != null)
        {
            _twoFactorLastActivityAt[done] = DateTime.UtcNow;
            NoteExtensionActivity(done);
            OnTwoFactorCompleted(done, null);
        }
        var codeRequest = NativeHostBridge.TryTakeTwoFactorCodeRequest();
        if (codeRequest != null && !_twoFactorFallbackStarted.Contains(codeRequest))
        {
            _twoFactorLastActivityAt[codeRequest] = DateTime.UtcNow;
            NoteExtensionActivity(codeRequest);
            var savedKey = CredentialService.ReadTwoFactorKey(codeRequest);
            if (string.IsNullOrEmpty(savedKey))
            {
                // No key saved yet (the wizard has not shown it, or
                // the key save failed) — nothing to generate from.
                // The extension keeps asking; the user can also type
                // the code by hand on the page.
                _logs.Log("2FA Setup", "Extension asked for a TOTP code for " + codeRequest + " but no 2FA key is saved yet — code page par khud daal dein.");
            }
            else
            {
                try
                {
                    var code = TotpService.GenerateCode(savedKey);
                    if (string.IsNullOrEmpty(code))
                    {
                        _logs.Log("Error Occurred", "TOTP code generate nahi hua " + codeRequest + " ke liye — code page par khud daal dein.");
                    }
                    else
                    {
                        NativeHostBridge.WriteTwoFactorCode(codeRequest, code);
                        _twoFactorLastActivityAt[codeRequest] = DateTime.UtcNow;
                    }
                }
                catch (Exception ex)
                {
                    _logs.Log("Error Occurred", "Could not generate a TOTP code for " + codeRequest + ": " + ex.Message);
                }
            }
        }
        // 120 s silence fallback — only for the RUNNING external
        // wizard (the request was written for it) and only once.
        var now = DateTime.UtcNow;
        foreach (var email in _twoFactorRequestAt.Keys.ToList())
        {
            if (_twoFactorFallbackStarted.Contains(email)) continue;
            if (!string.Equals(_twoFactorRunningEmail, email, StringComparison.OrdinalIgnoreCase)) continue;
            if (_twoFactorRunningTarget?.Kind != TwoFactorKind.External) continue;
            var last = _twoFactorLastActivityAt.TryGetValue(email, out var at) ? at : _twoFactorRequestAt[email];
            if ((now - last).TotalSeconds < 120) continue;
            _twoFactorFallbackStarted.Add(email);
            _twoFactorRequestAt.Remove(email);
            _logs.Log("2FA Setup", "Extension ne 120 s mein 2FA ke liye kuch report nahi kiya (" + email + ") — built-in browser mein wizard khol rahe hain.");
            _ = OpenTwoFactorFallbackWindowAsync(email);
        }
    }

    private void ApplyCompletedCreation(string originalEmail)
    {
        // 1. Pending-external record (StartSignupAsync, window == null).
        // Keyed by original email; ApplyAcceptedUsername re-keys it on a
        // rename, so a retried username still matches.
        if (_pendingExternalCreations.TryGetValue(originalEmail, out var pend))
        {
            _pendingExternalCreations.Remove(originalEmail);
            if (pend.Entry != null) { CompleteBulkEntry(pend.Entry); return; }
            AutoSaveSingleCreated(pend.Email, pend.DisplayName, pend.Browser, pend.IpMode,
                pend.FirstName, pend.LastName, pend.RecoveryEmail, pend.Password);
            // v0.16 (Task 5): external creation done — queue 2FA setup.
            MaybeQueueTwoFactorAfterCreation(pend.Email, pend.SetupTwoFactor);
            // v0.16 (Task 3, F1): the external fill finished — its pause
            // is over (both the original and the possibly-renamed email).
            ClearVerificationFor(originalEmail);
            ClearVerificationFor(pend.Email);
            return;
        }
        // 2. Bulk row by current email (a rename was already applied to
        // the entry by ApplyAcceptedUsername).
        var entry = _bulkQueue.FirstOrDefault(b => string.Equals(b.Email, originalEmail, StringComparison.OrdinalIgnoreCase));
        if (entry != null) { CompleteBulkEntry(entry); return; }
        // 3. Single create form, main Create Account page.
        if (!string.IsNullOrEmpty(CrUsername.Text) &&
            string.Equals(CrUsername.Text.Trim(), originalEmail, StringComparison.OrdinalIgnoreCase))
        {
            AutoSaveSingleCreated(originalEmail, CrFirstName.Text.Trim() + " " + CrLastName.Text.Trim(),
                ComboText(CrBrowserCombo), ComboText(CrIpModeCombo),
                CrFirstName.Text.Trim(), CrLastName.Text.Trim(), CrRecovery.Text.Trim(), GetCrPassword());
            // v0.16 (Task 5): external creation done — queue 2FA setup.
            MaybeQueueTwoFactorAfterCreation(originalEmail, CrSetupTwoFactor.IsChecked == true);
            // v0.16 (Task 3, F1): external fill finished — pause over.
            ClearVerificationFor(originalEmail);
            return;
        }
        // 4. Single create form, dashboard quick-create.
        if (!string.IsNullOrEmpty(DashCrUsername.Text) &&
            string.Equals(DashCrUsername.Text.Trim(), originalEmail, StringComparison.OrdinalIgnoreCase))
        {
            AutoSaveSingleCreated(originalEmail, DashCrDisplayText(),
                _settings.Current.DefaultBrowser, null,
                "", "", DashCrRecovery.Text.Trim(), GetDashCrPassword());
            // v0.16 (Task 5): external creation done — queue 2FA setup.
            MaybeQueueTwoFactorAfterCreation(originalEmail, DashCrSetupTwoFactor.IsChecked == true);
            // v0.16 (Task 3, F1): external fill finished — pause over.
            ClearVerificationFor(originalEmail);
            return;
        }
        // No match (app restarted since the signup started, or the form /
        // queue was cleared): nothing to save from. The account itself is
        // unaffected - the user can still press "Save Created".
        _logs.Log("Account Creation Completed", "External browser reported completion for " + originalEmail + " but no matching create form or queue entry was found - account was NOT auto-saved.");
    }

    // v0.14: shared finish for a bulk row completed via the EXTERNAL
    // marker poll. Mirrors the built-in FillFinished handler in
    // StartBulkEntry (left untouched) - same save, same Done/Failed
    // outcome, same progress + FinishBulk when the batch is drained.
    private void CompleteBulkEntry(BulkEntry entry)
    {
        if (entry.Status != "Creating" && entry.Status != "Waiting verification") return;
        try { SaveBulkEntry(entry); entry.Status = "Done"; }
        catch (Exception ex)
        {
            FailBulkEntry(entry, "Bulk save failed: " + ex.Message);
            _logs.Log("Error Occurred", "Bulk save failed for " + entry.Email + ": " + ex.Message);
            DialogService.Show(L.T("Msg_BulkSaveFailed", entry.Email, ex.Message), L.T("Title_SaveFailed"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
        // v0.16 (Task 3, F1): this entry's external fill finished.
        ClearVerificationFor(entry.Email);
        UpdateBulkProgress();
        // v0.16 (Task 5): saved — queue this entry's 2FA setup.
        MaybeQueueTwoFactorAfterCreation(entry.Email, entry.Status == "Done" && entry.SetupTwoFactor);
        if (_bulkRunning && ActiveBulkCount() == 0 && !BulkTwoFactorPending()) FinishBulk();
    }

    // v0.50 (Item 10 — MANUAL DOB): the DOB the user typed on the
    // page ("yyyy-MM-dd") — set the in-flight fill data + the matching
    // bulk queue row to it, so the record agrees with the page and
    // never holds a silent random DOB. The Account model / DB carry no
    // DOB column, so there is no DB row to update (no schema change in
    // this version). No match (taken-retry rename on the extension
    // path) = log only — the DOB is still on the page, which is what
    // the account itself is created with.
    private void ApplyTypedDob(string email, string dob, BrowserFillData? fill = null)
    {
        if (!DateTime.TryParseExact(dob, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)) return;
        if (fill != null) fill.Dob = parsed;
        var entry = _bulkQueue.FirstOrDefault(e =>
            string.Equals(e.Email, email, StringComparison.OrdinalIgnoreCase));
        if (entry != null) entry.Dob = parsed;
        _logs.Log("Info", $"DOB typed on the page for {email}: {parsed:yyyy-MM-dd} — record updated (queue row + fill data).");
    }

    private void ApplyAcceptedUsername(string originalEmail, string username)
    {
        // v0.16 (Task 3, F7): a taken retry renamed the account — the
        // pause follows the new email, or a later ClearFor(new email)
        // would miss the pause still keyed on the old one.
        _verification.RekeyEmail(originalEmail, username + "@outlook.com");
        // v0.14: keep the pending-external record keyed on the real
        // email, so the completed-creation marker still matches after
        // a taken username was retried with a free variant.
        if (_pendingExternalCreations.TryGetValue(originalEmail, out var pend))
        {
            _pendingExternalCreations.Remove(originalEmail);
            pend.Email = username + "@outlook.com";
            _pendingExternalCreations[pend.Email] = pend;
            // v0.40 (routing watchdog): the activity record follows
            // the rename too, or the watchdog would fire on a live
            // extension that reported under the old email.
            if (_extensionLastActivityAt.TryGetValue(originalEmail, out var lastAct))
            {
                _extensionLastActivityAt.Remove(originalEmail);
                _extensionLastActivityAt[pend.Email] = lastAct;
            }
        }
        var entry = _bulkQueue.FirstOrDefault(e =>
            string.Equals(e.Email, originalEmail, StringComparison.OrdinalIgnoreCase));
        if (entry != null)
        {
            entry.Username = username;
            _logs.Log("Account Creation Completed", L.T("Msg_UsernameAccepted", entry.Email));
            return;
        }
        if (!string.IsNullOrEmpty(CrUsername.Text) &&
            string.Equals(CrUsername.Text.Trim(), originalEmail, StringComparison.OrdinalIgnoreCase))
        {
            CrUsername.Text = FullEmailFromUsername(username);
            UpdateCrEmailPreview();
            _logs.Log("Account Creation Completed", L.T("Msg_UsernameAccepted", username + "@outlook.com"));
            return;
        }
        if (!string.IsNullOrEmpty(DashCrUsername.Text) &&
            string.Equals(DashCrUsername.Text.Trim(), originalEmail, StringComparison.OrdinalIgnoreCase))
        {
            DashCrUsername.Text = FullEmailFromUsername(username);
            DashCrUsername_TextChanged(this, new TextChangedEventArgs(TextBox.TextChangedEvent, UndoAction.None));
            _logs.Log("Account Creation Completed", L.T("Msg_UsernameAccepted", username + "@outlook.com"));
        }
    }

    private void UpdateVerificationUi()
    {
        VerifyStatusText.Text = _verification.StatusText;
        VerifyAccountText.Text = string.IsNullOrEmpty(_verification.AccountEmail)
            ? L.T("Verify_NoAccount") : L.T("Verify_AccountFmt", _verification.AccountEmail);
        ResumeBtn.IsEnabled = _verification.IsPaused;
        StatusPill.Text = _verification.IsPaused ? L.T("Pill_Paused") : L.T("Pill_Ready");
        // v0.16 Task 1 — header pill dot is a drawn Path (GeoDot); its Fill
        // follows the state (Ready green / Paused amber), like the HTML pill.
        if (StatusPillDot != null)
            StatusPillDot.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(
                _verification.IsPaused ? "#E67E00" : "#16A34A"));
        // v0.16 Task 2 — Paused is visibly different from Ready AND the
        // pill stops jumping width: the text is just "Paused" now (the
        // detail lives in the banner + this tooltip), and the Paused
        // background is translucent amber instead of translucent white.
        if (StatusPillBorder != null)
        {
            StatusPillBorder.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(
                _verification.IsPaused ? "#33FEF3E2" : "#33FFFFFF"));
            StatusPillBorder.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(
                _verification.IsPaused ? "#66F5D48B" : "#66FFFFFF"));
            StatusPillBorder.ToolTip = _verification.IsPaused
                ? L.T("Verify_AccountFmt", _verification.AccountEmail) + " — " + _verification.StatusText
                : null;
        }
        VerifyBanner.Visibility = _verification.IsPaused ? Visibility.Visible : Visibility.Collapsed;
    }

    // v0.16 (Task 3): the two choke points for the verification pill.
    // RequireVerification records the pause per email (F7) and repaints;
    // ClearVerificationFor clears ONE email's pause and repaints (F1/F2).
    // A Test Login (security-confirmation) pause is NEVER cleared by an
    // exit path — AskTestLoginResult owns it (Yes/No/dismiss) — unless
    // the caller passes force (account deleted: nothing to ask about).
    private void RequireVerification(VerificationState state, string email)
    {
        _verification.Require(state, email);
        UpdateVerificationUi();
    }

    private void ClearVerificationFor(string email, bool force = false)
    {
        if (string.IsNullOrEmpty(email)) return;
        if (!force && _verification.IsPausedFor(email)
            && _verification.State == VerificationState.WaitingSecurityConfirmation
            && string.Equals(_verification.AccountEmail, email, StringComparison.OrdinalIgnoreCase))
            return;
        if (!_verification.IsPausedFor(email)) return;
        _verification.ClearFor(email);
        UpdateVerificationUi();
    }

    // v0.16 (Task 3, F5): the extension's challenge marker, polled on
    // the 2-second resource timer like the accepted/completed/blocked
    // markers. A paused Extension-method signup finally shows Paused.
    private void PollChallenge()
    {
        var challenge = NativeHostBridge.TryTakeChallenge();
        if (challenge == null) return;
        NoteExtensionActivity(challenge.Value.OriginalEmail);
        RequireVerification(VerificationService.StateForKind(challenge.Value.Kind), challenge.Value.OriginalEmail);
        _logs.Log("Verification Required", $"Extension paused for {challenge.Value.Kind} for {challenge.Value.OriginalEmail}");
    }

    // v0.17 (Task 1, reworded v0.50 — MANUAL DOB): the extension's
    // DOB-page-problem marker, polled on the 2-second resource timer
    // like the challenge marker. The reason is the engine's dobFailure
    // text (field + why) — logged so the user sees WHY the DOB page
    // has a problem. NOT terminal: the user fills the DOB by hand on
    // the page and the flow resumes by itself, so no bulk entry is
    // failed and no status is changed.
    private void PollDobFailed()
    {
        var failed = NativeHostBridge.TryTakeDobFailed();
        if (failed == null) return;
        NoteExtensionActivity(failed.Value.OriginalEmail);
        _logs.Log("Error Occurred", $"DOB page par masla hai ({failed.Value.OriginalEmail}): {failed.Value.Reason} — DOB page par khud bhar dein, fill uske baad khud resume hoga.");
    }

    // v0.50 (Item 10 — MANUAL DOB): the extension's typed-DOB marker,
    // polled on the 2-second resource timer like the dob-failed marker.
    // The user typed the DOB on the page in an installed browser — the
    // queue row takes the typed DOB, so the record agrees with the page.
    private void PollDobTyped()
    {
        var typed = NativeHostBridge.TryTakeDobTyped();
        if (typed == null) return;
        NoteExtensionActivity(typed.Value.OriginalEmail);
        ApplyTypedDob(typed.Value.OriginalEmail, typed.Value.Dob);
    }

    // v0.18 (Item 2): the LIVE extension version, polled on the
    // 2-second resource timer like the dob-failed marker. The
    // marker is written by the native host on the extension's
    // "hello" — it shows the version actually running in the
    // browser, not just the version shipped next to the exe (a
    // manually installed .xpi never auto-updates). Stale = log
    // once per live version, so the user knows the new engine
    // fixes never reached his browser.
    private string _lastLiveExtVersion = "";
    private void PollExtensionVersion()
    {
        var live = NativeHostBridge.TryPeekExtensionVersion();
        if (live == null)
        {
            ExtLiveVersionText.Text = L.T("Br_ExtLiveVersionUnknown");
            ExtLiveVersionText.Foreground = PillBrushes.OrangeFg;
            return;
        }
        var expected = AppVersion.Current + ".0";
        if (live.Value.Version == expected)
        {
            ExtLiveVersionText.Text = L.T("Br_ExtLiveVersionOkFmt", live.Value.Version, live.Value.Browser);
            ExtLiveVersionText.Foreground = PillBrushes.GreenFg;
            _lastLiveExtVersion = "";
        }
        else
        {
            ExtLiveVersionText.Text = L.T("Br_ExtLiveVersionStaleFmt", live.Value.Version, live.Value.Browser, expected);
            ExtLiveVersionText.Foreground = PillBrushes.OrangeFg;
            if (live.Value.Version != _lastLiveExtVersion)
            {
                _lastLiveExtVersion = live.Value.Version;
                _logs.Log("Error Occurred", $"Browser mein extension purani hai: {live.Value.Version} ({live.Value.Browser}) — app {expected} hai. Extension ko nayi .xpi/CRX se update karein, warna naye fixes (jaise DOB auto-fill) us browser mein nahi chalenge.");
            }
        }
    }

    // v0.16 (Task 2, R5): the multi-window badge shows the live waiting
    // count (0 = hidden-ish, still rendered with "0 waiting").
    private void UpdateMultiBadge(int waiting)
    {
        MultiBadge.Text = L.T("Multi_BadgeFmt", waiting);
    }
    private void ResumeBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        // Test Login waiting for the user's verdict: ask it now (external
        // browsers have no window-close event to hook).
        if (_verification.State == VerificationState.WaitingSecurityConfirmation
            && !string.IsNullOrEmpty(_verification.AccountEmail))
        {
            var a = _accounts.FirstOrDefault(x =>
                string.Equals(x.Email, _verification.AccountEmail, StringComparison.OrdinalIgnoreCase));
            if (a != null) { AskTestLoginResult(a); return; }
        }
        // Resume the latest visible built-in window's fill flow, if any.
        var latest = _builtInWindows.LastOrDefault(w => w.IsVisible);
        latest?.ResumeAutoFill();
        // v0.16 (Task 3, F8): log BEFORE Resume() — the old code logged
        // after it, so the log always said "Verification completed."
        // and the kind that was actually resumed was lost. Resume()
        // clears only the DISPLAYED pause (F7); another window's pause
        // takes over the pill instead of everything going Ready.
        var resumedText = _verification.StatusText;
        _verification.Resume();
        UpdateVerificationUi();
        _logs.Log("Verification Required", "Verification resumed by user: " + resumedText);
        DialogService.Toast(L.T("Msg_Resumed"));
    }

    // ---------- Export ----------
    private void BrowseExportBtn_Click(object s, RoutedEventArgs e)
    {
        var dlg = new System.Windows.Forms.FolderBrowserDialog { SelectedPath = ExportFolderBox.Text };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) ExportFolderBox.Text = dlg.SelectedPath;
    }
    private void ExportSelectedBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        var sel = SelectedAccounts();
        if (sel.Count == 0) { DialogService.Show(L.T("Msg_SelectOneOrMore"), L.T("Title_NothingSelected"), MessageBoxButton.OK, MessageBoxImage.Information); return; }
        DoExport(sel);
    }
    private void DoExportBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        // Scope by index (items are translated): 0=All, 1=Selected,
        // 2=Active Only, 3=Newly Created — Today.
        var accounts = ExportScopeCombo.SelectedIndex switch
        {
            1 => SelectedAccounts(),
            2 => _accounts.Where(a => a.Status == LoginStatus.Active).ToList(),
            3 => _accounts.Where(a => a.CreatedAt.Date == DateTime.Today).ToList(),
            _ => _accounts.ToList()
        };
        if (accounts.Count == 0) { DialogService.Show(L.T("Msg_ExportNoAccounts"), L.T("Title_NothingToExport"), MessageBoxButton.OK, MessageBoxImage.Information); return; }
        DoExport(accounts);
    }
    private void DoExport(List<Account> accounts) => DoExport(accounts, ExportFormatText.IsChecked == true, ExportFolderBox.Text.Trim(), ExportIncludePasswordsCheck.IsChecked == true, ExportIncludeTwoFactorCheck.IsChecked == true);
    private void DoExport(List<Account> accounts, bool exportText, string folderOverride, bool includePasswords, bool includeTwoFactor = false)
    {
        var folder = string.IsNullOrWhiteSpace(folderOverride) ? ExportService.DefaultFolder : folderOverride;
        var free = ResourceMonitorService.FreeDiskMb(folder);
        if (free >= 0 && free < 50)
        { DialogService.Show(L.T("Msg_DiskSpace"), L.T("Title_InsufficientDiskSpace"), MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        var name = string.IsNullOrWhiteSpace(ExportFileName.Text) ? "Outlook Accounts" : ExportFileName.Text.Trim();
        // "Add date to file name" (index 0 = Yes) appends yyyy-MM-dd.
        if (ExportDateCombo.SelectedIndex == 0) name += " " + DateTime.Now.ToString("yyyy-MM-dd");
        // v0.16 (Task 4 + Task 5): plain-text secrets need a fresh Yes
        // every time — one confirm here covers all three entry points
        // (Export page / Dashboard / Account Manager). The confirm text
        // names every secret the file will hold (password + 2FA key +
        // recovery code). No = no file.
        if ((includePasswords || includeTwoFactor) && DialogService.Show(L.T("Msg_ExportPlainPasswordConfirm"), L.T("Title_PlainPasswordExport"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        try
        {
            // v0.16 (Task 4): passwords are read ONCE here, at export
            // time, from Windows Credential Manager — never from the
            // DB (no password column exists there). The .enc flow
            // needs them too, so read whenever either flow wants them
            // and reuse the same list (no second read). A missing
            // password is an empty cell/line, never a skipped row and
            // never an invented value; the count (never the value) is
            // reported in the status text + log.
            var encRequested = ExportEncryptedCheck.IsChecked == true || _settings.Current.AlwaysEncryptedExport;
            var rows = new List<ExportService.ExportRow>(accounts.Count);
            var missingCount = 0;
            var missingTwoFactorCount = 0;
            foreach (var a in accounts)
            {
                string? pwd = null;
                if (includePasswords || encRequested)
                {
                    try { pwd = CredentialService.Read(a.Email); }
                    catch { pwd = null; }
                    if (includePasswords && string.IsNullOrEmpty(pwd)) missingCount++;
                }
                // v0.16 (Task 5): the 2FA KEY (TOTP secret) and the
                // RECOVERY CODE are read at export time from their own
                // Credential Manager targets — never from the DB (no
                // such columns exist there). A missing key / code is an
                // empty cell/line, never a skipped row and never an
                // invented value; the count (never the value) is
                // reported in the status text + log. The 6-digit TOTP
                // code is never exported (it expires in 30 seconds).
                string? twoFa = null;
                string? recCode = null;
                if (includeTwoFactor)
                {
                    try { twoFa = CredentialService.ReadTwoFactorKey(a.Email); }
                    catch { twoFa = null; }
                    try { recCode = CredentialService.ReadRecoveryCode(a.Email); }
                    catch { recCode = null; }
                    if (string.IsNullOrEmpty(twoFa)) missingTwoFactorCount++;
                    // v0.55 (Items 2+5): a genuinely missing key / code
                    // must SAY so in the cell — a silent empty cell reads
                    // as "export forgot it" (live 2026-12-15: Excel 2FA
                    // column empty, no way to tell why). The wording is
                    // unmistakably not a key (parenthesised prose), so it
                    // can never be pasted into an authenticator by mistake.
                    if (string.IsNullOrEmpty(twoFa)) twoFa = L.T("Exp_TwoFactorKeyMissing");
                    if (string.IsNullOrEmpty(recCode)) recCode = L.T("Exp_RecoveryCodeMissing");
                }
                rows.Add(new ExportService.ExportRow { Account = a, Password = pwd, TwoFactorKey = twoFa, RecoveryCode = recCode });
            }
            var missingNote = missingCount > 0 ? L.T("Exp_MissingPasswordsFmt", missingCount) : "";
            var missingTwoFactorNote = missingTwoFactorCount > 0 ? L.T("Exp_MissingTwoFactorFmt", missingTwoFactorCount) : "";
            string path = exportText
                ? ExportService.ExportTxt(rows, folder, name, includePasswords, includeTwoFactor)
                : ExportService.ExportXlsx(rows, folder, name, includePasswords, includeTwoFactor);
            var extra = "";
            // The "include passwords" checkbox maps to the encrypted .enc
            // flow ONLY — plain-text passwords come from the NEW
            // ExportIncludePasswordsCheck / DashIncludePasswordsCheck
            // (includePasswords parameter), never from this checkbox.
            if (encRequested)
            {
                if (DialogService.Show(L.T("Msg_ExportEncryptedConfirm"), L.T("Title_EncryptedCredentialExport"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                {
                    var creds = rows.Where(r => !string.IsNullOrEmpty(r.Password)).Select(r => (r.Account.Email, r.Password!)).ToList();
                    extra = L.T("Exp_EncryptedFmt", ExportService.ExportEncryptedCredentials(creds, folder, name + " - Credentials"));
                }
            }
            _lastExportAt = DateTime.Now;
            ExportBadge.Text = L.T("Exp_BadgeFmt", _lastExportAt.Value.ToString("HH:mm"));
            ExportStatusText.Text = L.T("Exp_DoneFmt", accounts.Count, path, extra) + missingNote + missingTwoFactorNote;
            _logs.Log("Export Completed", $"Exported {accounts.Count} account(s) to {path}" + (missingCount > 0 ? $" ({missingCount} without a saved password)" : "") + (missingTwoFactorCount > 0 ? $" ({missingTwoFactorCount} without a saved 2FA key)" : ""));
            DialogService.Toast(L.T(includePasswords ? "Msg_ExportDoneWithPasswords" : includeTwoFactor ? "Msg_ExportDoneWithTwoFactor" : "Msg_ExportDone", path, extra));
            RefreshRecentExports();
        }
        catch (UnauthorizedAccessException)
        { DialogService.Show(L.T("Msg_ExportDenied"), L.T("Title_ExportPermissionDenied"), MessageBoxButton.OK, MessageBoxImage.Error); _logs.Log("Error Occurred", "Export permission denied."); }
        catch (Exception ex) { DialogService.Show(L.T("Msg_ExportFailed", ex.Message), L.T("Title_ExportFailed"), MessageBoxButton.OK, MessageBoxImage.Error); _logs.Log("Error Occurred", "Export failed: " + ex.Message); }
    }

    private void RefreshExportPreview()
    {
        if (ExportPreviewGrid == null) return;
        ExportPreviewGrid.ItemsSource = _accounts.Take(4).ToList();
    }

    private void RefreshRecentExports()
    {
        if (RecentExportsList == null) return;
        var rows = new List<RecentExportRow>();
        try
        {
            var folder = _settings.Current.ExportFolder;
            if (Directory.Exists(folder))
            {
                foreach (var file in new DirectoryInfo(folder).GetFiles()
                    .Where(f => f.Extension.Equals(".xlsx", StringComparison.OrdinalIgnoreCase)
                        || f.Extension.Equals(".txt", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(f => f.LastWriteTime).Take(5))
                {
                    rows.Add(new RecentExportRow
                    {
                        Icon = file.Extension.Equals(".xlsx", StringComparison.OrdinalIgnoreCase) ? "Excel" : "Text",
                        Name = file.Name,
                        Hint = (file.Length / 1024) + " KB • " + file.LastWriteTime.ToString("yyyy-MM-dd HH:mm"),
                        FullPath = file.FullName
                    });
                }
            }
        }
        catch { /* best-effort list; a missing folder is not an error */ }
        RecentExportsList.ItemsSource = rows;
    }

    private void RecentOpenFileBtn_Click(object s, RoutedEventArgs e)
    {
        if ((s as System.Windows.Controls.Button)?.DataContext is not RecentExportRow row) return;
        if (string.IsNullOrEmpty(row.FullPath) || !File.Exists(row.FullPath)) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = "/select,\"" + row.FullPath + "\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex) { _logs.Log("Error Occurred", "Could not open export folder: " + ex.Message); }
    }

    // ---------- Logs ----------

    // v0.18 (Item 4): follow new log rows to the newest entry. The
    // dashboard feed always follows (it is a live feed); the Logs page
    // only follows when the user is already at (or near) the bottom, so
    // reading older rows is never yanked away by a new entry.
    // v0.29 (Item 8): scroll ONLY the list's own ScrollViewer, never
    // the page. The old ScrollIntoView call bubbled
    // RequestBringIntoView to MainScrollViewer and dragged the WHOLE
    // page down (the Clear Logs complaint: after a clear the list
    // holds 1 entry, ScrollableHeight ~0, the near-bottom check
    // trivially passed, and the page jumped). ScrollToVerticalOffset
    // on the inner viewer never touches the page. A list with 0-1
    // items has nothing to follow to — skip it outright.
    private static void ScrollLogListToNewest(System.Windows.Controls.ListBox list, bool always)
    {
        if (list == null || list.Items.Count <= 1) return;
        var sv = FindScrollViewer(list);
        if (sv == null) return;
        if (!always && sv.VerticalOffset < sv.ScrollableHeight - 40) return;
        sv.ScrollToVerticalOffset(sv.ScrollableHeight);
    }

    private static System.Windows.Controls.ScrollViewer? FindScrollViewer(System.Windows.DependencyObject root)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is System.Windows.Controls.ScrollViewer sv) return sv;
            var found = FindScrollViewer(child);
            if (found != null) return found;
        }
        return null;
    }

    // v0.29 (Item 8): Clear Logs must not move the page. The clear
    // adds ONE entry ("Log history cleared by user.") and the
    // CollectionChanged follow would scroll for it. The flag is set
    // right before that Log call and the handler clears it when the
    // Add arrives (a Reset from the clear itself must not consume
    // it — the handler only clears on Add).
    private bool _suppressLogFollowOnce;

    // v0.29 (Item 10): the Logs list's in-place filter view (same
    // pattern as the account grids, Item 6). Bound once in
    // BindLogLists; ApplyLogFilter refreshes it, never replaces it.
    private ICollectionView? _logsView;

    private void ApplyLogFilter()
    {
        if (!_initialized || LogsList == null) return;
        if (_logsView == null) return;
        // v0.29 (Item 10): the Logs list filters IN PLACE now (same
        // class as Item 6 — the old code replaced LogsList.ItemsSource
        // with a fresh list on every keystroke/combo change, which
        // snapped the page). The view refreshes in place; the page
        // offset is saved + restored around it, like ApplyFilter.
        var offset = MainScrollViewer?.VerticalOffset ?? 0;
        _logsView.Refresh();
        var shown = _logsView.Cast<LogEntry>().ToList();
        // v0.42: the badge + Summary panel are gone — the HTML chips row
        // above the list carries the same four counts (filtered counts,
        // like the old Summary panel).
        if (LogChipTodayText != null) LogChipTodayText.Text = shown.Count(x => x.Time.Date == DateTime.Today).ToString();
        if (LogChipSuccessText != null) LogChipSuccessText.Text = shown.Count(x => x.Level == "Success").ToString();
        if (LogChipWarningText != null) LogChipWarningText.Text = shown.Count(x => x.Level == "Warning").ToString();
        if (LogChipErrorText != null) LogChipErrorText.Text = shown.Count(x => x.Level == "Error").ToString();
        if (LogsEmptyText != null) LogsEmptyText.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SetLogPillVisuals();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            try { MainScrollViewer?.ScrollToVerticalOffset(offset); } catch { }
        }));
    }

    private bool LogFilter(object item)
    {
        // The filter predicate for the Logs view — same semantics as
        // the old LINQ chain in ApplyLogFilter (level + date + query),
        // read live at Refresh() time.
        if (item is not LogEntry x) return false;
        var filter = _logFilterIndex;
        if (filter == 1 && x.Level != "Success") return false;
        if (filter == 2 && x.Level != "Info") return false;
        if (filter == 3 && x.Level != "Warning") return false;
        if (filter == 4 && x.Level != "Error") return false;
        if (filter == 5 && !x.Category.Contains("Account", StringComparison.OrdinalIgnoreCase)) return false;
        if (filter == 6 && !x.Category.Contains("Export", StringComparison.OrdinalIgnoreCase)) return false;
        var date = _logDateIndex;
        if (date == 0 && x.Time.Date != DateTime.Today) return false;
        if (date == 1 && x.Time.Date != DateTime.Today.AddDays(-1)) return false;
        if (date == 2 && x.Time.Date < DateTime.Today.AddDays(-6)) return false;
        var q = (LogSearchBox?.Text ?? "").Trim();
        if (!string.IsNullOrEmpty(q) && !x.Message.Contains(q, StringComparison.OrdinalIgnoreCase) && !x.Category.Contains(q, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    private DispatcherTimer? _logFilterDebounceTimer;

    private void ScheduleLogFilterRefresh()
    {
        // v0.29 (Item 10): typing in the log search box refreshes
        // the filter ~250 ms after the last keystroke, not on every
        // keystroke (same debounce as the account search, Item 6).
        if (_logFilterDebounceTimer == null)
        {
            _logFilterDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _logFilterDebounceTimer.Tick += (_, _) => { _logFilterDebounceTimer.Stop(); ApplyLogFilter(); };
        }
        _logFilterDebounceTimer.Stop();
        _logFilterDebounceTimer.Start();
    }

    private void LogsList_SelectionChanged(object s, SelectionChangedEventArgs e)
    {
        if (LogDetailText == null) return;
        if (LogsList.SelectedItem is LogEntry entry)
            LogDetailText.Text = entry.Display;
        else
            LogDetailText.Text = L.T("Log_DetailHint");
    }

    // v0.42: the Logs filter combos are gone — two pill rows (7 level
    // pills + 4 date pills, HTML order). Tags carry the OLD combo
    // indices, so the predicate above is unchanged. Default date is
    // All Time (3, HTML default) — the old combo defaulted to Today.
    private int _logFilterIndex;
    private int _logDateIndex = 3;
    private Button[] LogPills => new[] { LogPillAll, LogPillInfo, LogPillSuccess, LogPillWarning, LogPillError, LogPillCreate, LogPillExports };
    private Button[] LogDatePills => new[] { LogDatePillAll, LogDatePillToday, LogDatePillYesterday, LogDatePillWeek };
    private void LogPill_Click(object s, RoutedEventArgs e)
    {
        if (s is Button b && int.TryParse(b.Tag?.ToString(), out int idx))
        {
            _logFilterIndex = idx;
            SetLogPillVisuals();
            ApplyLogFilter();
        }
    }
    private void LogDatePill_Click(object s, RoutedEventArgs e)
    {
        if (s is Button b && int.TryParse(b.Tag?.ToString(), out int idx))
        {
            _logDateIndex = idx;
            SetLogPillVisuals();
            ApplyLogFilter();
        }
    }
    private void SetLogPillVisuals()
    {
        if (LogPillAll == null || LogDatePillAll == null) return;
        foreach (var p in LogPills)
        {
            if (p == null) continue;
            SetPillActive(p, int.TryParse(p.Tag?.ToString(), out int idx) && idx == _logFilterIndex);
        }
        foreach (var p in LogDatePills)
        {
            if (p == null) continue;
            SetPillActive(p, int.TryParse(p.Tag?.ToString(), out int idx) && idx == _logDateIndex);
        }
    }
    private void SetPillActive(Button p, bool active)
    {
        if (active)
        {
            p.Background = (Brush)FindResource("SidebarBrush");
            p.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xF4, 0xE2));
            p.BorderBrush = (Brush)FindResource("SidebarBrush");
        }
        else
        {
            p.ClearValue(Button.BackgroundProperty);
            p.ClearValue(Button.ForegroundProperty);
            p.ClearValue(Button.BorderBrushProperty);
        }
    }
    private void LogSearchBox_TextChanged(object s, TextChangedEventArgs e) { if (!_initialized) return; ScheduleLogFilterRefresh(); }
    private void ClearLogsBtn_Click(object s, RoutedEventArgs e)
    {
        // v0.29 (Item 8): Clear Logs must not move the page. Save the
        // offset first, suppress the follow for the one entry the
        // clear adds (flag set before the Log call), and restore the
        // offset after layout settles.
        var offset = MainScrollViewer?.VerticalOffset ?? 0;
        _db.PruneLogs(0);
        _logs.LoadRecent(0);
        _suppressLogFollowOnce = true;
        _logs.Log("Application Started", "Log history cleared by user.");
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            try { MainScrollViewer?.ScrollToVerticalOffset(offset); } catch { }
        }));
    }
    private void ExportLogsBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        try
        {
            var folder = ExportService.DefaultFolder;
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "Automation Logs.txt");
            File.WriteAllLines(path, _logs.Entries.Select(x => $"{x.Time:yyyy-MM-dd HH:mm:ss} [{x.Category}] {x.Message}"));
            DialogService.Toast(L.T("Msg_LogsExported", path));
        }
        catch (Exception ex) { DialogService.Show(L.T("Msg_LogsExportFailed", ex.Message), L.T("Title_ExportFailed"), MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    // ---------- Resources ----------
    private void RefreshResources()
    {
        _resources.Refresh();
        if (Math.Abs(_resources.CpuPercent - _lastCpuShown) > 0.5)
        {
            _lastCpuShown = _resources.CpuPercent;
            CpuText.Text = L.T("Res_CpuFmt", _resources.CpuPercent.ToString("F0"));
            CpuBar.Value = _resources.CpuPercent;
        }
        if (Math.Abs(_resources.MemoryLoadPercent - _lastRamShown) > 0.5)
        {
            _lastRamShown = _resources.MemoryLoadPercent;
            RamText.Text = L.T("Res_RamFmt", _resources.MemoryLoadPercent);
            RamBar.Value = _resources.MemoryLoadPercent;
            AvailRamText.Text = L.T("Res_AvailFmt", _resources.AvailableRamMb, _resources.TotalRamMb);
        }
        var warning = _resources.IsHighMemory ? L.T("Res_HighRamFmt", _resources.MemoryLoadPercent)
            : _resources.IsHighCpu ? L.T("Res_HighCpuFmt", _resources.CpuPercent.ToString("F0"))
            : "";
        if (warning != _lastWarning) { _lastWarning = warning; ResourceWarningText.Text = warning; }
        RefreshDashboard();
    }

    // ---------- Settings ----------
    private void LoadSettingsIntoUi()
    {
        // v0.29 (Item 10, Layer A): re-binding the Settings controls
        // re-measures the page — keep it where it was, for every caller.
        using var _scrollGuard = new ScrollGuard(this);
        var s = _settings.Current;
        SetWinCount.Text = s.DefaultBrowserWindowCount.ToString();
        SetTimeout.Text = s.AutomationTimeoutSeconds.ToString();
        SetLogRetention.Text = s.LogRetentionDays.ToString();
        SetExportFolder.Text = s.ExportFolder;
        SetLowResource.IsChecked = s.LowResourceMode;
        // v0.43 (Item 15): one setting, three checkboxes (Settings +
        // Create + Bulk) — all mirror it.
        SetAutoDetectCountry.IsChecked = s.AutoDetectCountry;
        CrAutoDetectCountry.IsChecked = s.AutoDetectCountry;
        BulkAutoDetectCountry.IsChecked = s.AutoDetectCountry;
        SetSkipRecovery.IsChecked = s.SkipRecoveryEmail;
        // v0.19 (Item 3): default recovery email — Settings field +
        // pre-fill on all three Create boxes, but ONLY when the box
        // is empty: a typed per-account override is never clobbered.
        SetDefaultRecovery.Text = s.DefaultRecoveryEmail;
        if (string.IsNullOrWhiteSpace(CrRecovery.Text)) CrRecovery.Text = s.DefaultRecoveryEmail;
        if (string.IsNullOrWhiteSpace(BulkRecovery.Text)) BulkRecovery.Text = s.DefaultRecoveryEmail;
        if (string.IsNullOrWhiteSpace(DashCrRecovery.Text)) DashCrRecovery.Text = s.DefaultRecoveryEmail;
        SetSetupTwoFactor.IsChecked = s.SetupTwoFactorAfterCreation;
        // v0.55 (Item 1): 2FA mode combo — select by Tag ("Auto" /
        // "Manual"); anything unknown falls back to Auto.
        foreach (ComboBoxItem i in SetTwoFactorMode.Items)
            if ((string)i.Tag == (string.Equals(s.TwoFactorMode, "Manual", StringComparison.OrdinalIgnoreCase) ? "Manual" : "Auto"))
                SetTwoFactorMode.SelectedItem = i;
        // Create-form defaults follow the setting (0.14, Task 4) — the
        // user can still uncheck per form / per bulk entry.
        CrSkipRecovery.IsChecked = s.SkipRecoveryEmail;
        BulkSkipRecovery.IsChecked = s.SkipRecoveryEmail;
        DashCrSkipRecovery.IsChecked = s.SkipRecoveryEmail;
        // v0.16 (Task 5): same mirror for the 2FA-after-creation
        // default — Settings is the one source of truth.
        CrSetupTwoFactor.IsChecked = s.SetupTwoFactorAfterCreation;
        BulkSetupTwoFactor.IsChecked = s.SetupTwoFactorAfterCreation;
        DashCrSetupTwoFactor.IsChecked = s.SetupTwoFactorAfterCreation;
        SetSecureStorage.IsChecked = s.SecureCredentialStorage;
        SetStartup.IsChecked = s.StartWithWindows;
        SetLayoutRows.Text = s.LayoutRows.ToString();
        SetLayoutCols.Text = s.LayoutColumns.ToString();
        SetHSpace.Text = s.HorizontalSpacing.ToString();
        SetVSpace.Text = s.VerticalSpacing.ToString();
        SetMargin.Text = s.WindowMargin.ToString();
        SetScreen.Text = s.ScreenIndex.ToString();
        SetCheckUpdates.IsChecked = s.CheckForUpdatesOnStartup;
        SetUpdateInterval.Text = s.UpdateCheckIntervalHours.ToString();
        foreach (ComboBoxItem i in SetLayout.Items) if ((string)i.Content == s.DefaultLayout) SetLayout.SelectedItem = i;
        foreach (ComboBoxItem i in SetDefaultBrowser.Items) if ((string)i.Content == s.DefaultBrowser) SetDefaultBrowser.SelectedItem = i;
        foreach (ComboBoxItem i in SetDefaultMode.Items) if ((string)i.Content == s.DefaultBrowserMode) SetDefaultMode.SelectedItem = i;
        // v0.18 (Item 8): theme items carry the key in Tag (Content is
        // the display name). Old installs saved "Outlook Automation
        // (Light)" or "Command Workspace" — NormalizeKey maps both to
        // Amber (v0.31 default) instead of leaving nothing selected.
        // v0.32: the theme lives on 4 cards now — the saved key selects
        // its card (old saved names normalize the same way).
        _selectedTheme = ThemeService.NormalizeKey(s.Theme);
        RefreshThemeCards();
        SetComboByContent(SetFontFamily, FontService.NormalizeFamily(s.FontFamily));
        SetComboByContent(SetFontSize, FontService.NormalizeSize(s.FontSize));
        // New in 0.04.
        SetComboByContent(SetLanguage, LanguageService.DisplayForCode(s.Language));
        SetComboByTag(SetStartupBehaviour, NormalizeStartupBehaviour(s.StartupBehaviour));
        SetMinimizeToTray.IsChecked = s.MinimizeToTray;
        SetComboValue(SetMaxConcurrent, s.MaxConcurrentSessions.ToString());
        SetComboByContent(SetExportFormat, s.DefaultExportFormat);
        SetAutoExport.IsChecked = s.AutoExportAfterCreation;
        SetAlwaysEncrypted.IsChecked = s.AlwaysEncryptedExport;
        SetSeparateProfileCheck.IsChecked = s.BrowserSeparateProfile;
        SetAutoFillCheck.IsChecked = s.BrowserAutoFill;
        SetClearSessionCheck.IsChecked = s.BrowserClearCookiesOnClose;
        // v0.15 (Task 7): fill-method mirror — same setting as the
        // Browser Options combo (ExternalFillMethodCombo).
        SetComboByContent(SetExternalFillMethodCombo, s.ExternalFillMethod);
        UpdateSettingsDataCard();
        UpdateFillMethodText();
    }

    // ---------- Default recovery email (v0.19, Item 3) ----------
    // ONE setting (AppSettings.DefaultRecoveryEmail), two views: the
    // Settings > General field and the three Create boxes. Rules:
    //  - Settings field edits save IMMEDIATELY (no Save button needed)
    //    and sync into any Create box that is empty or still holds
    //    the previous default — a typed per-account override is
    //    never clobbered.
    //  - First-time capture: while no default is saved yet, the first
    //    address typed on a Create form becomes the default the
    //    moment the box loses focus (or the signup starts) — Shoaib
    //    types it once and it stays. After a default exists, Create
    //    edits are per-account overrides only.
    //  - Empty stays empty: no address is ever invented.
    private void SetDefaultRecovery_TextChanged(object s, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (!_initialized) return;
        var oldDefault = _settings.Current.DefaultRecoveryEmail ?? "";
        var next = SetDefaultRecovery.Text.Trim();
        if (next == oldDefault) return;
        _settings.Current.DefaultRecoveryEmail = next;
        try { _settings.Save(); } catch { }
        SyncRecoveryBoxesFromSetting(oldDefault);
    }

    private void SyncRecoveryBoxesFromSetting(string oldDefault)
    {
        var next = _settings.Current.DefaultRecoveryEmail ?? "";
        var oldNorm = (oldDefault ?? "").Trim();
        foreach (var box in new[] { CrRecovery, BulkRecovery, DashCrRecovery })
        {
            if (box == null) continue;
            // v0.44 (Item 7): a box still holds the OLD default when its text
            // matches after Trim + case-insensitive compare — a pasted/typed
            // trailing space (or case drift) used to make the exact-match test
            // miss, so the box kept showing the stale address after the default
            // changed in Settings. A genuinely different address is still a
            // typed per-account override and is never clobbered.
            if (string.IsNullOrWhiteSpace(box.Text)
                || (!string.IsNullOrEmpty(oldNorm) && string.Equals(box.Text.Trim(), oldNorm, StringComparison.OrdinalIgnoreCase)))
                box.Text = next;
        }
    }

    // v0.44 (Item 7): the Create/Bulk/Dashboard recovery boxes are only
    // pre-filled at startup + on save events — never when the form is
    // OPENED. A box the user cleared mid-session therefore stayed empty
    // until the next LoadSettingsIntoUi. Refill EMPTY boxes only (a typed
    // per-account override is never clobbered) when the page is shown.
    private void RefillEmptyRecoveryBoxes()
    {
        var def = _settings.Current.DefaultRecoveryEmail ?? "";
        if (string.IsNullOrWhiteSpace(def)) return;
        if (CrRecovery != null && string.IsNullOrWhiteSpace(CrRecovery.Text)) CrRecovery.Text = def;
        if (BulkRecovery != null && string.IsNullOrWhiteSpace(BulkRecovery.Text)) BulkRecovery.Text = def;
        if (DashCrRecovery != null && string.IsNullOrWhiteSpace(DashCrRecovery.Text)) DashCrRecovery.Text = def;
    }

    private void RecoveryBox_LostFocus(object s, System.Windows.RoutedEventArgs e) =>
        CaptureDefaultRecoveryEmail(((System.Windows.Controls.TextBox)s).Text.Trim());

    private void CaptureDefaultRecoveryEmail(string typed)
    {
        if (string.IsNullOrWhiteSpace(typed)) return;
        if (!string.IsNullOrWhiteSpace(_settings.Current.DefaultRecoveryEmail)) return; // a default already exists — this edit is a per-account override
        _settings.Current.DefaultRecoveryEmail = typed;
        try { _settings.Save(); } catch { }
        if (SetDefaultRecovery != null) SetDefaultRecovery.Text = typed;
        SyncRecoveryBoxesFromSetting("");
    }

    // v0.06: fills the Settings → General "Data & storage" card.
    private void UpdateSettingsDataCard()
    {
        if (SetDataAccountsText == null || !_initialized) return;
        SetDataAccountsText.Text = _accounts.Count.ToString();
        SetDataLogsText.Text = _logs.Entries.Count(x => x.Time.Date == DateTime.Today).ToString();
        try { SetDataFolderText.Text = System.IO.Path.GetDirectoryName(_db.DbPath) ?? ""; } catch { SetDataFolderText.Text = ""; }
        SetDataExtText.Text = NativeHostBridge.IsHostRegistered() ? L.T("Br_Registered") : L.T("Br_NotRegistered");
    }

    // Selects the item whose content equals value; if the saved value is
    // not among the items (e.g. MaxConcurrentSessions = 5), adds it so the
    // saved value is shown instead of a blank combo.
    private static void SetComboValue(System.Windows.Controls.ComboBox cb, string value)
    {
        if (cb == null) return;
        foreach (var item in cb.Items)
        {
            if (item is ComboBoxItem ci && string.Equals(ci.Content?.ToString(), value, StringComparison.OrdinalIgnoreCase))
            {
                cb.SelectedItem = item;
                return;
            }
        }
        var added = new ComboBoxItem { Content = value };
        cb.Items.Add(added);
        cb.SelectedItem = added;
    }

    private void SaveSettingsBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        var st = _settings.Current;
        if (int.TryParse(SetWinCount.Text, out var w)) st.DefaultBrowserWindowCount = Math.Clamp(w, 1, 12);
        if (int.TryParse(SetTimeout.Text, out var to)) st.AutomationTimeoutSeconds = Math.Clamp(to, 10, 600);
        if (int.TryParse(SetLogRetention.Text, out var lr)) st.LogRetentionDays = Math.Clamp(lr, 1, 365);
        if (int.TryParse(SetLayoutRows.Text, out var r)) st.LayoutRows = Math.Clamp(r, 1, 4);
        if (int.TryParse(SetLayoutCols.Text, out var c)) st.LayoutColumns = Math.Clamp(c, 1, 4);
        if (int.TryParse(SetHSpace.Text, out var hs)) st.HorizontalSpacing = Math.Clamp(hs, 0, 64);
        if (int.TryParse(SetVSpace.Text, out var vs)) st.VerticalSpacing = Math.Clamp(vs, 0, 64);
        if (int.TryParse(SetMargin.Text, out var mg)) st.WindowMargin = Math.Clamp(mg, 0, 64);
        if (int.TryParse(SetScreen.Text, out var sc)) st.ScreenIndex = Math.Clamp(sc, 0, 3);
        st.DefaultLayout = ComboText(SetLayout);
        st.DefaultBrowser = ComboText(SetDefaultBrowser);
        st.DefaultBrowserMode = ComboText(SetDefaultMode);
        st.Theme = _selectedTheme;
        st.FontFamily = FontService.NormalizeFamily(ComboText(SetFontFamily));
        st.FontSize = FontService.NormalizeSize(ComboText(SetFontSize));
        st.ExportFolder = SetExportFolder.Text.Trim();
        st.LowResourceMode = SetLowResource.IsChecked == true;
        st.AutoDetectCountry = SetAutoDetectCountry.IsChecked == true;
        st.SkipRecoveryEmail = SetSkipRecovery.IsChecked == true;
        st.DefaultRecoveryEmail = SetDefaultRecovery.Text.Trim(); // v0.19 (Item 3) — belt & braces; the field also saves immediately on TextChanged
        st.SetupTwoFactorAfterCreation = SetSetupTwoFactor.IsChecked == true;
        // v0.55 (Item 1): 2FA mode — Tag carries the stored value.
        st.TwoFactorMode = (SetTwoFactorMode.SelectedItem as ComboBoxItem)?.Tag as string ?? "Auto";
        st.SecureCredentialStorage = SetSecureStorage.IsChecked == true;
        st.StartWithWindows = SetStartup.IsChecked == true;
        st.CheckForUpdatesOnStartup = SetCheckUpdates.IsChecked == true;
        if (int.TryParse(SetUpdateInterval.Text, out var uiv)) st.UpdateCheckIntervalHours = Math.Clamp(uiv, 1, 24);
        // New in 0.04.
        st.Language = LanguageService.CodeForDisplay(ComboText(SetLanguage));
        st.StartupBehaviour = (SetStartupBehaviour.SelectedItem as ComboBoxItem)?.Tag as string ?? "Dashboard";
        st.MinimizeToTray = SetMinimizeToTray.IsChecked == true;
        if (int.TryParse(SetMaxConcurrent.Text, out var mc)) st.MaxConcurrentSessions = Math.Clamp(mc, 1, 12);
        st.DefaultExportFormat = ComboText(SetExportFormat);
        st.AutoExportAfterCreation = SetAutoExport.IsChecked == true;
        st.AlwaysEncryptedExport = SetAlwaysEncrypted.IsChecked == true;
        st.BrowserSeparateProfile = SetSeparateProfileCheck.IsChecked == true;
        st.BrowserAutoFill = SetAutoFillCheck.IsChecked == true;
        st.BrowserClearCookiesOnClose = SetClearSessionCheck.IsChecked == true;
        // v0.15 (Task 7): the Settings mirror writes the SAME setting;
        // LoadBrowserOptions() below (already called after Save) syncs
        // the Browser Options combo the other way.
        st.ExternalFillMethod = ComboText(SetExternalFillMethodCombo);
        try
        {
            _settings.Save();
            ExportFolderBox.Text = st.ExportFolder;
            UpdateBulkLowResNote();
            // Settings change applies to the create forms' defaults too.
            CrSkipRecovery.IsChecked = st.SkipRecoveryEmail;
            BulkSkipRecovery.IsChecked = st.SkipRecoveryEmail;
            DashCrSkipRecovery.IsChecked = st.SkipRecoveryEmail;
            CrSetupTwoFactor.IsChecked = st.SetupTwoFactorAfterCreation;
            BulkSetupTwoFactor.IsChecked = st.SetupTwoFactorAfterCreation;
            DashCrSetupTwoFactor.IsChecked = st.SetupTwoFactorAfterCreation;
            ApplyUpdateTimerInterval();
            // Language applies live (DynamicResource reload) — no restart
            // needed. Sync the Browser Options page too.
            LanguageService.Apply(st.Language);
            LoadBrowserOptions();
            DialogService.Toast(L.T("Msg_SettingsSaved"));
            _logs.Log("Application Started", "Settings saved.");
        }
        catch (Exception ex) { DialogService.Show(L.T("Msg_SettingsSaveFailed", ex.Message), L.T("Title_SettingsError"), MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void RestoreDefaultsBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        if (DialogService.Show(L.T("Msg_RestoreDefaultsConfirm"), L.T("Title_RestoreDefaults"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _settings.RestoreDefaults();
        LoadSettingsIntoUi();
        ExportFolderBox.Text = _settings.Current.ExportFolder;
        UpdateBulkLowResNote();
        LanguageService.Apply(_settings.Current.Language);
        LoadBrowserOptions();
        DialogService.Toast(L.T("Msg_SettingsRestored"));
    }

    // The window must open fully on screen. A fixed 1440x900 window
    // centered by the OS on a shorter screen (e.g. 1366x768) starts
    // with a negative Top, so the title bar sits above the visible
    // area and the user has to drag it down. Fit to the work area.
    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var wa = SystemParameters.WorkArea;
        var w = Math.Min(1440, wa.Width * 0.95);
        var h = Math.Min(900, wa.Height * 0.95);
        Width = Math.Min(Math.Max(MinWidth, w), wa.Width);
        Height = Math.Min(Math.Max(MinHeight, h), wa.Height);
        Left = wa.Left + Math.Max(0, (wa.Width - Width) / 2);
        Top = wa.Top + Math.Max(0, (wa.Height - Height) / 2);
    }

    // ---------- Dashboard quick actions ----------
    private void HeaderSettingsBtn_Click(object s, RoutedEventArgs e) => ShowPage("Settings");
    private void HeaderAboutBtn_Click(object s, RoutedEventArgs e) { ShowPage("Settings"); ShowSettingsTab(4); }
    private void DashSearchBox_TextChanged(object s, TextChangedEventArgs e)
    {
        if (!_initialized) return;
        if (SearchBox != null && SearchBox.Text != DashSearchBox.Text) SearchBox.Text = DashSearchBox.Text;
        // v0.29 (Item 6): debounced like the Accounts search box — the
        // sync above already fires SearchBox_TextChanged (which
        // schedules), but if the text was already equal no event fires,
        // so schedule here too; a restart is harmless.
        ScheduleFilterRefresh();
    }
    private async void DashRowOpenBtn_Click(object s, RoutedEventArgs e) { if ((s as Button)?.DataContext is Account a) { WarnIfNoSavedLogin(a); await OpenAccountAsync(a, BrowserService.OutlookLoginUrl); } }
    // v0.42: the Accounts table row "Open" button — same as the dashboard row.
    private async void MgrRowOpenBtn_Click(object s, RoutedEventArgs e) { if ((s as Button)?.DataContext is Account a) { WarnIfNoSavedLogin(a); await OpenAccountAsync(a, BrowserService.OutlookLoginUrl); } }
    // v0.42: the Automation Log card's "Open Logs" button.
    private void DashOpenLogsBtn_Click(object s, RoutedEventArgs e) => ShowPage("Logs");
    private void DashOpenSelectedBtn_Click(object s, RoutedEventArgs e) => OpenBtn_Click(s, e);
    private void DashAddBtn_Click(object s, RoutedEventArgs e) => ShowPage("AddAccount");
    private void DashCreateBtn_Click(object s, RoutedEventArgs e) => ShowPage("CreateAccount");
    private void TileInstalledBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        var installed = _browsers.DetectInstalled().FirstOrDefault();
        if (installed == null) { DialogService.Show(L.T("Msg_NoInstalledBrowser"), L.T("Title_NoInstalledBrowser"), MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        LaunchSelectedWindows(installed.Kind);
    }
    private void TileBuiltInBtn_Click(object s, RoutedEventArgs e) => LaunchSelectedWindows("BuiltIn");
    private void TileMobileTabBtn_Click(object s, RoutedEventArgs e) => ShowPage("MobileTab");
    private void TileBackgroundBtn_Click(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void DashCrUsername_TextChanged(object s, TextChangedEventArgs e)
    {
        if (DashCrEmailPreview == null) return;
        NormalizeUsernameBox(DashCrUsername);
        var u = UsernameFromFullEmail(DashCrUsername.Text);
        if (string.IsNullOrEmpty(u)) { DashCrEmailPreview.Text = ""; return; }
        DashCrEmailPreview.Text = IsValidUsername(u) ? L.T("Prev_EmailFmt", u) : L.T("Prev_Invalid");
        DashCrEmailPreview.Foreground = IsValidUsername(u)
            ? (System.Windows.Media.Brush)FindResource("GreenBrush")
            : (System.Windows.Media.Brush)FindResource("RedBrush");
    }
    private void DashCrGenerateBtn_Click(object s, RoutedEventArgs e) => SetDashCrPassword(BrowserService.GenerateSecurePassword());
    // v0.32: the dashboard quick-create display name, composed from the
    // separate First / Last Name fields (HTML mockup).
    private string DashCrDisplayText()
        => (DashCrFirstName.Text.Trim() + " " + DashCrLastName.Text.Trim()).Trim();

    private async void DashCrStartBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        var username = UsernameFromFullEmail(DashCrUsername.Text);
        if (!IsValidUsername(username)) { DialogService.Show(L.T("Msg_InvalidUsername"), L.T("Title_InvalidUsername"), MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        // v0.32 (re-audit): Quick Create has separate First / Last Name
        // fields now (HTML mockup) — no more splitting one display name.
        var first = DashCrFirstName.Text.Trim();
        var last = DashCrLastName.Text.Trim();
        var display = DashCrDisplayText();
        if (string.IsNullOrWhiteSpace(first)) { DialogService.Show(L.T("Msg_MissingName"), L.T("Title_MissingName"), MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        CaptureDefaultRecoveryEmail(DashCrRecovery.Text.Trim()); // v0.19 (Item 3): first typed address becomes the saved default
        var fill = new BrowserFillData
        {
            Username = username,
            FirstName = first,
            LastName = last,
            Dob = DashCrDob.SelectedDate,
            Country = "United States",
            RecoveryEmail = DashCrRecovery.Text.Trim(),
            SkipRecoveryEmail = DashCrSkipRecovery.IsChecked == true,
            SetupTwoFactor = DashCrSetupTwoFactor.IsChecked == true,
            Password = GetDashCrPassword()
        };
        await StartSignupAsync(fill, display, _settings.Current.DefaultBrowser);
    }
    private void DashBrowseBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        var dlg = new System.Windows.Forms.FolderBrowserDialog { SelectedPath = DashExportFolder.Text };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) DashExportFolder.Text = dlg.SelectedPath;
    }
    private void DashExportBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        if (_accounts.Count == 0) { DialogService.Show(L.T("Msg_ExportNoAccounts"), L.T("Title_NothingToExport"), MessageBoxButton.OK, MessageBoxImage.Information); return; }
        DoExport(_accounts.ToList(), DashExportText.IsChecked == true, DashExportFolder.Text.Trim(), DashIncludePasswordsCheck.IsChecked == true, DashIncludeTwoFactorCheck.IsChecked == true);
    }

    // ---------- Auto-update ----------
    // v0.29 (Item 2 + Item 9): the background timer follows the
    // USER's interval setting (About → Updates, 1-24h, default 1h)
    // — Item 2 had retired the setting (fixed 1h, box removed),
    // Item 9 restored it because Shoaib's 0.28 screenshot proves
    // the field belongs on the About tab. The 1h THROTTLE window
    // (AutoUpdateCheckIntervalHours, below) is separate: it gates
    // timer ticks only, so a manual no-update check never silences
    // a startup check. Hourly-by-default is polite: GitHub allows
    // 60 unauthenticated API calls per hour and the default makes
    // exactly one.
    private const double AutoUpdateCheckIntervalHours = 1;
    private void ApplyUpdateTimerInterval()
    {
        _updateTimer.Interval = TimeSpan.FromHours(Math.Clamp(_settings.Current.UpdateCheckIntervalHours, 1, 24));
    }

    private async void CheckUpdatesBtn_Click(object s, RoutedEventArgs e)
    {
        using var _scrollGuard = new ScrollGuard(this);
        UpdateStatusText.Text = L.T("Upd_Checking");
        await CheckForUpdatesAsync(true);
        UpdateStatusText.Text = L.T("Upd_CheckDone");
    }

    private async Task CheckForUpdatesAsync(bool force, bool startup = false)
    {
        if (_updateCheckRunning) return;
        var s = _settings.Current;
        // v0.29 (Item 2): the throttle is ONE HOUR and covers TIMER
        // checks only. A STARTUP check always runs (a manual
        // no-update check earlier in the day must never silence the
        // next launch — that was the reported bug: release at 11am,
        // no pop-up until a manual check). A timer tick that lands
        // inside the hour is skipped AND LOGGED, so the silence is
        // visible in Logs instead of mysterious. force (manual "Check
        // now") bypasses everything, as before.
        var interval = TimeSpan.FromHours(AutoUpdateCheckIntervalHours);
        if (!force && !startup)
        {
            // v0.13 (Task 6): the throttle is ONLY for a genuinely
            // up-to-date result. LastUpdateCheckUtc is stamped ONLY
            // when a check finds NO update (see below) — a check that
            // FOUND an update the user has not installed yet never
            // throttles. Dismissing ("Baad Mein" / X) only records
            // LastUpdateReminderUtc — it NEVER suppresses a re-prompt:
            // a dismissed update is still pending, so the next startup
            // / timer check runs fresh and prompts again. The old code
            // stamped the check time on EVERY check and throttled on
            // the reminder too, so after one dismiss the app stayed
            // silent for 6h as if "already checked" — while the update
            // was never installed.
            if (s.LastUpdateCheckUtc != default && DateTime.UtcNow - s.LastUpdateCheckUtc < interval)
            {
                _logs.Log("Update", "Update check skipped — already checked within the last hour (last check " + s.LastUpdateCheckUtc.ToLocalTime().ToString("t") + ").");
                return;
            }
        }
        _updateCheckRunning = true;
        try
        {
            // v0.15 (Task 11): the check uses the SAME proxy as the
            // download (never the system proxy — see
            // UpdateService.CheckForUpdateAsync). A system proxy that
            // blocks api.github.com used to kill the check silently
            // (no popup) even though the download would have worked.
            var proxy = ResolveProxyArg(null);
            // v0.18 (Item 7): the updater goes direct when the proxy
            // fails — that is by design, but it must be logged, not
            // silent (a dead Custom proxy used to look like "no
            // update available" with no trace anywhere).
            if (proxy.FailedMode != null)
                _logs.Log("Proxy Failed", "Update check: " + (proxy.FailedMode == ProxyModes.Free ? "no working free proxy — checking direct." : "custom proxy " + (string.IsNullOrEmpty(proxy.FailedTarget) ? "(not configured)" : proxy.FailedTarget) + " did not apply (" + (proxy.FailedReason ?? "?") + ") — checking direct."));
            var info = await _updates.CheckForUpdateAsync(proxy.Arg, proxy.User, proxy.Pass);
            // v0.13 (Task 6): stamp the "checked" time ONLY when this
            // check found no update — that is the only case the
            // throttle may silence ("already checked" is only true
            // when up-to-date). A pending update leaves the stamp
            // alone, so the next check runs fresh and prompts again.
            if (!info.Available)
            {
                s.LastUpdateCheckUtc = DateTime.UtcNow;
                try { _settings.Save(); } catch { }
            }
            _logs.Log("Application Started", info.Available ? "Update available: v" + info.LatestVersion + "." : "Update check: no new version.");
            if (info.Available)
            {
                // v0.10 (Task 1): never prompt for a version that is
                // already installed (or older) — the service already
                // compares lv > cv, this is the belt-and-braces check
                // for the 1.1.0-vs-0.0x numeric case — and never
                // re-prompt a version that failed in this session.
                var alreadyInstalled = Version.TryParse(info.LatestVersion, out var lv)
                    && Version.TryParse(AppVersion.Current, out var cv) && lv <= cv;
                if (alreadyInstalled)
                {
                    _logs.Log("Update", "Update v" + info.LatestVersion + " is not newer than installed " + AppVersion.Current + " — no prompt.");
                }
                else if (!force && _failedUpdateVersions.Contains(info.LatestVersion))
                {
                    // v0.13 (Task 6): a FAILED download is still not
                    // re-prompted by AUTOMATIC checks in this session
                    // (no failed-popup loop) — but a MANUAL check is the
                    // user asking to try again, so it bypasses this
                    // suppression and shows the popup. Dismissed
                    // ("Baad Mein" / X) is NOT failed: dismissing never
                    // adds the version here, so a dismissed update
                    // always re-prompts. Failed ≠ dismissed.
                    _logs.Log("Update", "Update v" + info.LatestVersion + " failed earlier this session — not re-prompting.");
                }
                else
                {
                    // The update download uses the app's proxy setting (if any);
                    // otherwise it goes direct — no system proxy.
                    var win = new UpdateWindow(info, _updates, () =>
                    {
                        _settings.Current.LastUpdateReminderUtc = DateTime.UtcNow;
                        try { _settings.Save(); } catch { }
                    }, ResolveProxyArg(null),
                    onFailed: v =>
                    {
                        _failedUpdateVersions.Add(v);
                        _logs.Log("Update", "Update v" + v + " failed this session — will not re-prompt until restart.");
                    },
                    log: msg => _logs.Log("Update", msg));
                    win.Owner = this;
                    win.ShowDialog();
                }
            }
            else if (force)
            {
                DialogService.Toast(L.T("Msg_UpdateLatest", AppVersion.Display));
            }
        }
        catch (UpdateRateLimitException ex)
        {
            // v0.26 (403 fix): GitHub rate limit — SOFT fail, never a
            // scary error dialog. The check simply could not run right
            // now; LastUpdateCheckUtc is NOT stamped, so the next
            // startup/timer check retries on its own. A manual check
            // gets a friendly toast with the reset time when known.
            _logs.Log("Update", "Update check rate-limited by GitHub (403)" + (ex.ResetAt.HasValue ? " — quota resets at " + ex.ResetAt.Value.LocalDateTime.ToString("t") + "." : " — try again later."));
            if (force) DialogService.Toast(ex.ResetAt.HasValue
                ? L.T("Upd_RateLimitedFmt", ex.ResetAt.Value.LocalDateTime.ToString("t"))
                : L.T("Upd_RateLimited"));
        }
        catch (Exception ex)
        {
            // v0.15 (Task 11): sanitize — a check failure must never
            // carry proxy credentials into the Logs (same rule as the
            // download path; the arg itself is clean, this is the
            // belt-and-braces copy).
            _logs.Log("Error Occurred", "Update check failed: " + UpdateService.SanitizeProxyMessage(ex.Message));
            if (force) DialogService.Show(L.T("Msg_UpdateCheckFailed", ex.Message), L.T("Title_UpdateCheck"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { _updateCheckRunning = false; }
    }
}

/// <summary>
/// v0.18 (Item 9) — Style 3 Accent: attached flag the ShowPage loop sets
/// on the active nav button. The NavButton template in App.xaml shows its
/// 3px amber left bar (AccentBar) only while this is true. A plain bool
/// attached DP — no glyph, no extra visual — so the bar lives in the
/// template's padding zone and the icon/text alignment never moves.
/// NavBuiltin never gets this set (it opens a window, not a page).
/// </summary>
public static class NavAccent
{
    public static readonly DependencyProperty IsActiveProperty =
        DependencyProperty.RegisterAttached("IsActive", typeof(bool), typeof(NavAccent), new PropertyMetadata(false));

    public static bool GetIsActive(DependencyObject d) => (bool)d.GetValue(IsActiveProperty);

    public static void SetIsActive(DependencyObject d, bool value) => d.SetValue(IsActiveProperty, value);
}
