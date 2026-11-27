using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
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
    private readonly EmulatorService _emulators = new();
    private readonly ResourceMonitorService _resources = new();
    private readonly VerificationService _verification = new();
    private readonly UpdateService _updates = new();
    private readonly DispatcherTimer _updateTimer = new();
    private bool _updateCheckRunning;
    private readonly ObservableCollection<Account> _accounts = new();
    private readonly List<Process> _browserProcesses = new();
    private readonly List<BrowserWindow> _builtInWindows = new();
    private readonly DispatcherTimer _resourceTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private int? _editingId;
    private double _lastCpuShown = -1, _lastRamShown = -1;
    private string _lastWarning = "\u0001";

    // Startup problems are collected, not fatal: one failing section must
    // never kill the whole app. The user sees a warning listing what did
    // not load, and the full cause goes to crash.log.
    private readonly List<string> _startupProblems = new();

    public MainWindow()
    {
        InitializeComponent();
        _logs = new LogService(_db);
        SafeStartupStep("Log history", () => _logs.LoadRecent(_settings.Current.LogRetentionDays));
        VersionText.Text = $"{AppVersion.Display}  •  Outlook Automation";
        AboutVersionText.Text = $"Outlook Automation Tool {AppVersion.Display}";
        SafeStartupStep("LoadAccounts", LoadAccounts);
        SafeStartupStep("LoadSettingsIntoUi", LoadSettingsIntoUi);
        SafeStartupStep("RefreshBrowsers", RefreshBrowsers);
        SafeStartupStep("RefreshEmulators", RefreshEmulators);
        SafeStartupStep("ExportFolder", () =>
        {
            ExportFolderBox.Text = _settings.Current.ExportFolder;
            SetExportFolder.Text = _settings.Current.ExportFolder;
        });
        SafeStartupStep("LowResourceToggle", () => LowResourceToggle.IsChecked = _settings.Current.LowResourceMode);
        SafeStartupStep("BindLogLists", () =>
        {
            LogsList.ItemsSource = _logs.Entries;
            LogsList.DisplayMemberPath = "Display";
            RecentLogsList.ItemsSource = _logs.Entries;
            RecentLogsList.DisplayMemberPath = "Display";
            DashLogsList.ItemsSource = _logs.Entries;
            DashLogsList.DisplayMemberPath = "Display";
            BulkQueueList.ItemsSource = _bulkQueue;
            BulkQueueList.DisplayMemberPath = "Display";
            DashExportFolder.Text = _settings.Current.ExportFolder;
        });
        _resourceTimer.Tick += (_, _) =>
        {
            try { RefreshResources(); }
            catch (Exception ex) { CrashLog.Write("Resource timer tick", ex); }
        };
        _resourceTimer.Start();
        SafeStartupStep("RefreshResources", RefreshResources);
        SafeStartupStep("StartupLog", () => _logs.Log("Application Started", "Outlook Account Manager started."));
        SafeStartupStep("PruneLogs", () => _db.PruneLogs(_settings.Current.LogRetentionDays));
        SafeStartupStep("ShowPage", () => ShowPage("Dashboard"));
        // Auto-update: polite check on startup + every configured interval (default 6 hours).
        _updateTimer.Tick += async (_, _) => await CheckForUpdatesAsync(false);
        ApplyUpdateTimerInterval();
        _updateTimer.Start();
        if (_settings.Current.CheckForUpdatesOnStartup) _ = CheckForUpdatesAsync(false);
        // XAML is fully loaded now: events may run. Populate the grids once
        // (LoadAccounts' ApplyFilter returned early while _initialized was false).
        _initialized = true;
        SafeStartupStep("ApplyFilter", ApplyFilter);
        if (_startupProblems.Count > 0)
        {
            var msg = "App khul gayi hai, lekin kuch hissay theek se load nahi hue:\n- " + string.Join("\n- ", _startupProblems) +
                "\n\nPoori detail is file me hai:\n" + CrashLog.LogPath;
            try { _logs.Log("Error Occurred", "Startup problems: " + string.Join("; ", _startupProblems)); } catch { }
            System.Windows.MessageBox.Show(msg, "Startup warning", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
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
        if (_pages.Count == 0)
        {
            _pages["Dashboard"] = PageDashboard; _pages["AccountManager"] = PageAccountManager;
            _pages["AddAccount"] = PageAddAccount; _pages["CreateAccount"] = PageCreateAccount;
            _pages["MultiWindow"] = PageMultiWindow; _pages["BrowserOptions"] = PageBrowserOptions;
            _pages["EmulatorManager"] = PageEmulatorManager; _pages["Export"] = PageExport;
            _pages["Logs"] = PageLogs; _pages["Settings"] = PageSettings;
        }
        foreach (var kv in _pages) kv.Value.Visibility = kv.Key == name ? Visibility.Visible : Visibility.Collapsed;
        foreach (var b in new[] { NavDashboard, NavAccounts, NavAdd, NavCreate, NavMulti, NavBrowser, NavEmulator, NavExport, NavLogs, NavSettings })
            b.Background = (string)b.Tag == name
                ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x25, 0x63, 0xEB))
                : System.Windows.Media.Brushes.Transparent;
        if (name == "Logs") _logs.LoadRecent(_settings.Current.LogRetentionDays);
        if (name == "BrowserOptions") RefreshBrowsers();
        if (name == "EmulatorManager") RefreshEmulators();
    }
    private void Nav_Click(object s, RoutedEventArgs e) => ShowPage((string)((System.Windows.Controls.Button)s).Tag);
    private void AddAccountTopButton_Click(object s, RoutedEventArgs e) => ShowPage("AddAccount");

    // ---------- Accounts ----------
    private void LoadAccounts()
    {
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

    private void ApplyFilter()
    {
        if (!_initialized) return;
        var q = (SearchBox?.Text ?? DashSearchBox?.Text ?? TopSearchBox?.Text ?? "").Trim().ToLowerInvariant();
        var filter = FilterCombo?.SelectedItem is ComboBoxItem f ? f.Content?.ToString() : "All statuses";
        var sort = SortCombo?.SelectedItem is ComboBoxItem s ? s.Content?.ToString() : "Sort: Client Name";
        IEnumerable<Account> list = _accounts;
        if (!string.IsNullOrEmpty(q))
            list = list.Where(a => (a.ClientName + " " + a.AccountName + " " + a.Email).ToLowerInvariant().Contains(q));
        if (filter == "Active") list = list.Where(a => a.Status == LoginStatus.Active);
        else if (filter == "LoginRequired") list = list.Where(a => a.Status == LoginStatus.LoginRequired);
        else if (filter == "PendingVerification") list = list.Where(a => a.Status == LoginStatus.PendingVerification);
        else if (filter == "Failed") list = list.Where(a => a.Status == LoginStatus.Failed);
        list = sort switch
        {
            "Sort: Email" => list.OrderBy(a => a.Email),
            "Sort: Last Accessed" => list.OrderByDescending(a => a.LastAccessed ?? DateTime.MinValue),
            _ => list.OrderBy(a => a.ClientName).ThenBy(a => a.AccountName)
        };
        if (DashboardGrid == null || AccountsGrid == null) return;
        var result = list.ToList();
        DashboardGrid.ItemsSource = result;
        AccountsGrid.ItemsSource = result;
    }

    private void SearchBox_TextChanged(object s, TextChangedEventArgs e) { if (!_initialized) return; ApplyFilter(); }
    private void TopSearchBox_TextChanged(object s, TextChangedEventArgs e) { if (!_initialized) return; if (SearchBox != null && SearchBox.Text != TopSearchBox.Text) { SearchBox.Text = TopSearchBox.Text; } ApplyFilter(); }
    private void FilterCombo_Changed(object s, SelectionChangedEventArgs e) { if (!_initialized) return; ApplyFilter(); }
    private void SortCombo_Changed(object s, SelectionChangedEventArgs e) { if (!_initialized) return; ApplyFilter(); }
    private void SelectAllBtn_Click(object s, RoutedEventArgs e) => AccountsGrid.SelectAll();

    private List<Account> SelectedAccounts()
    {
        var sel = AccountsGrid.SelectedItems.Cast<Account>().ToList();
        if (sel.Count == 0 && DashboardGrid.SelectedItem is Account d) sel.Add(d);
        return sel;
    }

    private void SaveAccountBtn_Click(object s, RoutedEventArgs e)
    {
        var email = AddEmail.Text.Trim();
        if (!BrowserService.IsValidEmail(email)) { System.Windows.MessageBox.Show("Enter a valid email address.", "Invalid email", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        if (string.IsNullOrWhiteSpace(AddAccountName.Text)) { System.Windows.MessageBox.Show("Enter an account name.", "Missing account name", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        var a = new Account
        {
            Id = _editingId ?? 0,
            ClientName = AddClientName.Text.Trim(), AccountName = AddAccountName.Text.Trim(), Email = email,
            BrowserProfile = string.IsNullOrWhiteSpace(AddProfile.Text) ? "Default" : AddProfile.Text.Trim(),
            Browser = ComboText(AddBrowserCombo), Notes = AddNotes.Text.Trim(),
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
            AddClientName.Text = AddAccountName.Text = AddEmail.Text = AddNotes.Text = ""; SetAddPassword("");
            ResetPasswordVisibility(AddPassword, AddPasswordVisible, AddEyeBtn);
            LoadAccounts();
            System.Windows.MessageBox.Show("Account saved. Password (if entered) is stored only in Windows Credential Manager.", "Saved", MessageBoxButton.OK, MessageBoxImage.Information);
            ShowPage("AccountManager");
        }
        catch (Exception ex) { System.Windows.MessageBox.Show("Could not save the account: " + ex.Message, "Database error", MessageBoxButton.OK, MessageBoxImage.Error); _logs.Log("Error Occurred", "Save account failed: " + ex.Message); }
    }
    private void ClearAddBtn_Click(object s, RoutedEventArgs e)
    {
        _editingId = null;
        AddClientName.Text = AddAccountName.Text = AddEmail.Text = AddNotes.Text = ""; SetAddPassword("");
        ResetPasswordVisibility(AddPassword, AddPasswordVisible, AddEyeBtn);
    }

    private void EditBtn_Click(object s, RoutedEventArgs e)
    {
        var a = SelectedAccounts().FirstOrDefault();
        if (a == null) { System.Windows.MessageBox.Show("Select an account first.", "No account selected", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        _editingId = a.Id;
        AddClientName.Text = a.ClientName; AddAccountName.Text = a.AccountName; AddEmail.Text = a.Email;
        AddProfile.Text = a.BrowserProfile; AddNotes.Text = a.Notes;
        foreach (ComboBoxItem i in AddBrowserCombo.Items) if ((string)i.Content == a.Browser) AddBrowserCombo.SelectedItem = i;
        ShowPage("AddAccount");
    }

    private void RemoveBtn_Click(object s, RoutedEventArgs e)
    {
        var sel = SelectedAccounts();
        if (sel.Count == 0) { System.Windows.MessageBox.Show("Select an account first.", "No account selected", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        var names = string.Join(", ", sel.Select(a => a.Email));
        if (System.Windows.MessageBox.Show($"Remove {sel.Count} account(s) from this app?\n{names}\n\nThis does NOT delete the real Microsoft account.", "Remove Account", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        foreach (var a in sel)
        {
            _db.DeleteAccount(a.Id);
            try { CredentialService.Delete(a.Email); } catch { }
            _logs.Log("Account Added", $"Account removed from app (Microsoft account untouched): {a.Email}");
        }
        LoadAccounts();
    }

    private void ChangeProfileBtn_Click(object s, RoutedEventArgs e)
    {
        var a = SelectedAccounts().FirstOrDefault();
        if (a == null) { System.Windows.MessageBox.Show("Select an account first.", "No account selected", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        var next = Prompt("Change Browser Profile", "New browser profile name:", a.BrowserProfile);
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
    private void OpenAccount(Account a, string url, BrowserFillData? fill = null)
    {
        _logs.Log("Login Started", $"Login started for {a.Email}");
        // Login auto-fill: when the caller did not supply fill data
        // (signup does), use the stored credential so the Built-in
        // browser can fill the login form. External browsers ignore
        // fill data — they open the page for the user to type in.
        if (fill == null && a.HasStoredPassword)
        {
            try
            {
                var pwd = CredentialService.Read(a.Email);
                if (!string.IsNullOrEmpty(pwd)) fill = new BrowserFillData { Email = a.Email, Password = pwd };
            }
            catch { }
        }
        if (a.Browser == "BuiltIn")
        {
            var w = new BrowserWindow(a, _browsers.ProfileDirFor(a), url, fill);
            _builtInWindows.Add(w);
            w.Closed += (_, _) => { _builtInWindows.Remove(w); RefreshDashboard(); };
            w.Show();
            a.LastAccessed = DateTime.Now; _db.UpdateAccount(a);
            _logs.Log("Browser Opened", $"Built-in browser opened for {a.Email}");
            RefreshDashboard();
            return;
        }
        try
        {
            var proc = _browsers.OpenAccount(a, url, new List<BrowserWindowInfo>());
            if (proc != null) _browserProcesses.Add(proc);
            a.LastAccessed = DateTime.Now; _db.UpdateAccount(a);
            _logs.Log("Browser Opened", $"Browser opened for {a.Email} in its own profile");
        }
        catch (Exception ex) { System.Windows.MessageBox.Show(ex.Message, "Browser launch failed", MessageBoxButton.OK, MessageBoxImage.Error); _logs.Log("Error Occurred", "Browser launch failed: " + ex.Message); }
        RefreshDashboard();
    }

    private void OpenBtn_Click(object s, RoutedEventArgs e)
    {
        var sel = SelectedAccounts();
        if (sel.Count == 0) { System.Windows.MessageBox.Show("Select an account first.", "No account selected", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        foreach (var a in sel) OpenAccount(a, BrowserService.OutlookLoginUrl);
        LoadAccounts();
    }

    private void TestLoginBtn_Click(object s, RoutedEventArgs e)
    {
        var a = SelectedAccounts().FirstOrDefault();
        if (a == null) { System.Windows.MessageBox.Show("Select an account first.", "No account selected", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        OpenAccount(a, BrowserService.OutlookLoginUrl);
        _verification.Require(VerificationState.WaitingSecurityConfirmation, a.Email);
        UpdateVerificationUi();
        _logs.Log("Verification Required", $"Waiting for security confirmation for {a.Email}");
        var result = System.Windows.MessageBox.Show("The Outlook login page is open. After you sign in, did the mailbox open successfully?\n\nYes = mark Login Successful\nNo = mark Login Failed", "Test Login - confirm result", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (result == MessageBoxResult.Yes) { a.Status = LoginStatus.Active; _verification.MarkLogin(true, a.Email); _logs.Log("Login Successful", $"Login successful for {a.Email}"); }
        else if (result == MessageBoxResult.No) { a.Status = LoginStatus.Failed; _verification.MarkLogin(false, a.Email); _logs.Log("Login Failed", $"Login failed for {a.Email}"); }
        _db.UpdateAccount(a); LoadAccounts(); UpdateVerificationUi();
    }

    // ---------- Multi-window ----------
    private int RequestedWindowCount()
    {
        var t = ComboText(WinCountCombo);
        if (t == "Custom" && int.TryParse(CustomWinCount.Text, out var c)) return Math.Clamp(c, 1, 12);
        return int.TryParse(t, out var n) ? n : 2;
    }
    private void WinCountCombo_Changed(object s, SelectionChangedEventArgs e) { if (CustomWinCount != null) CustomWinCount.IsEnabled = ComboText(WinCountCombo) == "Custom"; }

    private void LaunchWindowsBtn_Click(object s, RoutedEventArgs e) => LaunchSelectedWindows();
    private void RailOpenSelectedBtn_Click(object s, RoutedEventArgs e) => LaunchSelectedWindows();

    private void LaunchSelectedWindows(string? browserOverride = null)
    {
        var count = RequestedWindowCount();
        var browser = browserOverride ?? ComboText(LaunchBrowserCombo);
        if (string.IsNullOrEmpty(browser)) browser = ComboText(RailBrowserCombo);
        var selected = SelectedAccounts();
        var targets = selected.Count > 0 ? selected : _accounts.ToList();
        if (targets.Count == 0) { System.Windows.MessageBox.Show("Add an account first - there is nothing to open.", "No accounts", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        var warning = _resources.CheckLaunch(count, 0, _settings.Current.LowResourceMode);
        if (warning != null && System.Windows.MessageBox.Show(warning + "\n\nContinue anyway?", "Resource warning", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        if (!int.TryParse(MaxConcurrent.Text, out var max)) max = 4;
        max = Math.Clamp(max, 1, 12);
        var toOpen = targets.Take(count).ToList();
        var queued = targets.Skip(count).ToList();
        QueueList.ItemsSource = queued.Select(a => a.Email + " - queued").ToList();
        int opened = 0;
        foreach (var a in toOpen)
        {
            if (opened >= max)
            {
                QueueList.ItemsSource = toOpen.Skip(opened).Concat(queued).Select(x => x.Email + " - queued (max concurrent sessions reached)").ToList();
                System.Windows.MessageBox.Show($"Opened {opened} window(s). The rest are queued because Maximum Concurrent Sessions is {max}.", "Queue", MessageBoxButton.OK, MessageBoxImage.Information);
                break;
            }
            var copy = new Account { Id = a.Id, ClientName = a.ClientName, AccountName = a.AccountName, Email = a.Email, BrowserProfile = a.BrowserProfile, Browser = browser, Notes = a.Notes, Status = a.Status, HasStoredPassword = a.HasStoredPassword };
            OpenAccount(copy, BrowserService.OutlookLoginUrl);
            opened++;
        }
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

    private void TileWindowsBtn_Click(object s, RoutedEventArgs e) { TileOpenWindows(); System.Windows.MessageBox.Show("Windows tiled to the current layout.", "Layout applied", MessageBoxButton.OK, MessageBoxImage.Information); }
    private void RailTileBtn_Click(object s, RoutedEventArgs e) { TileOpenWindows(); }
    private void StopAllBrowsersBtn_Click(object s, RoutedEventArgs e) => StopSelectedTasks();
    private void StopSelectedBtn_Click(object s, RoutedEventArgs e) => StopSelectedTasks();

    private void StopSelectedTasks()
    {
        int stopped = 0;
        foreach (var p in _browserProcesses.Where(p => !p.HasExited).ToList()) { try { p.Kill(); stopped++; } catch { } }
        _browserProcesses.Clear();
        foreach (var w in _builtInWindows.ToList()) { try { w.Close(); stopped++; } catch { } }
        _builtInWindows.Clear();
        _logs.Log("Browser Opened", $"Stopped {stopped} browser window(s).");
        RefreshDashboard();
    }

    // ---------- Browser options ----------
    private void RefreshBrowsers()
    {
        var found = _browsers.DetectInstalled();
        DetectedBrowsersList.ItemsSource = found.Count == 0
            ? new[] { "No installed browser detected (Edge / Chrome / Firefox). Use the built-in browser." }
            : found.Select(b => $"{b.Name} - {b.ExePath}").ToList();
    }
    private void RefreshBrowsersBtn_Click(object s, RoutedEventArgs e) { RefreshBrowsers(); _logs.Log("Browser Opened", "Browser detection refreshed."); }

    // ---------- Emulators ----------
    private readonly ObservableCollection<EmulatorInstance> _emulatorInstances = new();
    private EmulatorService.DetectedEmulator? _selectedEmulator;

    private void RefreshEmulators()
    {
        var found = _emulators.DetectInstalled();
        EmulatorList.ItemsSource = found.Count == 0
            ? new[] { "No emulator detected. Install LDPlayer or MEmu, then press refresh." }
            : found.Select(d => $"{d.Name} - {d.ConsolePath} ({d.Instances.Length} instance(s))").ToList();
        _selectedEmulator = found.FirstOrDefault();
        if (_selectedEmulator != null)
            InstanceList.ItemsSource = _selectedEmulator.Instances.Select(i => i + " - Stopped").ToList();
        AssignEmuAccountCombo.ItemsSource = _accounts.Select(a => a.Email).ToList();
        EmuStatusText.Text = found.Count == 0
            ? "No emulator detected on this PC."
            : $"{found.Count} emulator(s) detected. Low Resource Mode: start with 1 instance.";
    }
    private void EmuCountCombo_Changed(object s, SelectionChangedEventArgs e) { if (CustomEmuCount != null) CustomEmuCount.IsEnabled = ComboText(EmuCountCombo) == "Custom"; }

    private int RequestedEmuCount()
    {
        var t = ComboText(EmuCountCombo);
        if (t == "Custom" && int.TryParse(CustomEmuCount.Text, out var c)) return Math.Clamp(c, 1, 6);
        return int.TryParse(t, out var n) ? n : 1;
    }

    private void LaunchEmuBtn_Click(object s, RoutedEventArgs e)
    {
        if (_selectedEmulator == null) { System.Windows.MessageBox.Show("No emulator detected. Install LDPlayer or MEmu first.", "Emulator unavailable", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        var count = RequestedEmuCount();
        var warning = _resources.CheckLaunch(0, count, _settings.Current.LowResourceMode);
        if (warning != null && System.Windows.MessageBox.Show(warning + "\n\nContinue anyway?", "Resource warning", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        var assign = AssignEmuAccountCombo.SelectedItem as string;
        int started = 0;
        foreach (var inst in _selectedEmulator.Instances.Take(count))
        {
            try
            {
                _emulators.Launch(_selectedEmulator.ConsolePath, _selectedEmulator.Kind, inst, _settings.Current.LowResourceMode);
                _emulatorInstances.Add(new EmulatorInstance { Id = inst, Emulator = _selectedEmulator.Name, AssignedAccountEmail = assign, Status = "Running" });
                _logs.Log("Emulator Started", $"Emulator started: {_selectedEmulator.Name} {inst}" + (assign != null ? $" for {assign}" : ""));
                started++;
            }
            catch (Exception ex) { System.Windows.MessageBox.Show(ex.Message, "Emulator launch failed", MessageBoxButton.OK, MessageBoxImage.Error); _logs.Log("Error Occurred", "Emulator launch failed: " + ex.Message); }
        }
        InstanceList.ItemsSource = _emulatorInstances.Select(i => $"{i.Id} - {i.Status}" + (i.AssignedAccountEmail != null ? $" - {i.AssignedAccountEmail}" : "")).ToList();
        EmuStatusText.Text = $"Started {started} instance(s).";
        RefreshDashboard();
    }
    private void StopEmuBtn_Click(object s, RoutedEventArgs e) => StopEmulators(selectedOnly: true);
    private void StopAllEmuBtn_Click(object s, RoutedEventArgs e) => StopEmulators(selectedOnly: false);
    private void StopEmulators(bool selectedOnly)
    {
        if (_selectedEmulator == null) return;
        var targets = selectedOnly
            ? _emulatorInstances.Where(i => InstanceList.SelectedItem != null && InstanceList.SelectedItem.ToString()!.StartsWith(i.Id)).ToList()
            : _emulatorInstances.ToList();
        if (targets.Count == 0) targets = _emulatorInstances.ToList();
        foreach (var inst in targets)
        {
            try { _emulators.Stop(_selectedEmulator.ConsolePath, _selectedEmulator.Kind, inst.Id); _logs.Log("Emulator Stopped", $"Emulator stopped: {inst.Id}"); }
            catch (Exception ex) { _logs.Log("Error Occurred", "Emulator stop failed: " + ex.Message); }
            _emulatorInstances.Remove(inst);
        }
        InstanceList.ItemsSource = _emulatorInstances.Select(i => $"{i.Id} - {i.Status}").ToList();
        RefreshDashboard();
    }
    private void TileEmuBtn_Click(object s, RoutedEventArgs e)
    {
        var s2 = _settings.Current;
        var rects = _tiling.ComputeRects(Math.Max(1, _emulatorInstances.Count), 2, 2, s2.HorizontalSpacing, s2.VerticalSpacing, s2.WindowMargin, s2.ScreenIndex);
        _logs.Log("Window Layout Applied", $"Emulator layout computed for {_emulatorInstances.Count} instance(s) ({rects.Count} rect(s)). Move emulator windows with the emulator's own window controls if they do not move automatically.");
        System.Windows.MessageBox.Show("Emulator layout applied where the emulator exposes its window. If an emulator window did not move, drag it manually - some emulators do not allow external window moves.", "Layout applied", MessageBoxButton.OK, MessageBoxImage.Information);
    }
    private void AssignEmulatorBtn_Click(object s, RoutedEventArgs e)
    {
        var a = SelectedAccounts().FirstOrDefault();
        if (a == null) { System.Windows.MessageBox.Show("Select an account first.", "No account selected", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        var inst = _emulatorInstances.FirstOrDefault();
        if (inst == null) { System.Windows.MessageBox.Show("Start an emulator instance first.", "No running instance", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        a.AssignedEmulator = inst.Id; _db.UpdateAccount(a);
        inst.AssignedAccountEmail = a.Email;
        _logs.Log("Emulator Started", $"Assigned {a.Email} to emulator instance {inst.Id}");
        LoadAccounts();
    }

    // ---------- Password show / hide (PasswordBox + overlay TextBox swap) ----------
    private string GetAddPassword() => AddPasswordVisible.Visibility == Visibility.Visible ? AddPasswordVisible.Text : AddPassword.Password;
    private void SetAddPassword(string p) { AddPassword.Password = p; AddPasswordVisible.Text = p; }
    private string GetCrPassword() => CrPasswordVisible.Visibility == Visibility.Visible ? CrPasswordVisible.Text : CrPassword.Password;
    private void SetCrPassword(string p) { CrPassword.Password = p; CrPasswordVisible.Text = p; }
    private string GetDashCrPassword() => DashCrPasswordVisible.Visibility == Visibility.Visible ? DashCrPasswordVisible.Text : DashCrPassword.Password;
    private void SetDashCrPassword(string p) { DashCrPassword.Password = p; DashCrPasswordVisible.Text = p; }
    private void ResetPasswordVisibility(PasswordBox pb, TextBox tb, Button eye)
    {
        tb.Visibility = Visibility.Collapsed; pb.Visibility = Visibility.Visible; eye.Content = "Show";
    }
    private void TogglePasswordVisibility(PasswordBox pb, TextBox tb, Button eye)
    {
        if (tb.Visibility == Visibility.Visible)
        {
            pb.Password = tb.Text;
            tb.Visibility = Visibility.Collapsed; pb.Visibility = Visibility.Visible;
            eye.Content = "Show"; pb.Focus();
        }
        else
        {
            tb.Text = pb.Password;
            pb.Visibility = Visibility.Collapsed; tb.Visibility = Visibility.Visible;
            eye.Content = "Hide"; tb.Focus();
        }
    }
    private void AddEyeBtn_Click(object s, RoutedEventArgs e) => TogglePasswordVisibility(AddPassword, AddPasswordVisible, AddEyeBtn);
    private void CrEyeBtn_Click(object s, RoutedEventArgs e) => TogglePasswordVisibility(CrPassword, CrPasswordVisible, CrEyeBtn);
    private void DashCrEyeBtn_Click(object s, RoutedEventArgs e) => TogglePasswordVisibility(DashCrPassword, DashCrPasswordVisible, DashCrEyeBtn);

    // ---------- Create account (assisted, official page only) ----------
    // The username is a PLAIN name only — no country suffix, no ".usa".
    // The country selector drives ONLY the first/last name suggestions.
    // Full email is always username + "@outlook.com".
    private static readonly Dictionary<string, (string[] First, string[] Last)> CountryNames = new()
    {
        ["USA"] = (new[] { "James", "Mary", "John", "Patricia", "Robert", "Jennifer", "Michael", "Linda", "William", "Elizabeth", "David", "Barbara", "Richard", "Susan", "Joseph", "Jessica" },
                   new[] { "Smith", "Johnson", "Williams", "Brown", "Jones", "Garcia", "Miller", "Davis", "Rodriguez", "Martinez", "Hernandez", "Lopez", "Gonzalez", "Wilson", "Anderson", "Thomas" }),
        ["UK"] = (new[] { "Oliver", "Amelia", "George", "Isla", "Harry", "Ava", "Jack", "Grace", "Charlie", "Freya", "Thomas", "Ivy", "William", "Ella", "James", "Mia" },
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

    private void UpdateCrEmailPreview()
    {
        if (CrUsername == null || CrEmailPreview == null) return;
        var u = CrUsername.Text.Trim();
        if (string.IsNullOrEmpty(u))
        {
            CrEmailPreview.Text = "Your new email will be: username@outlook.com";
            CrEmailPreview.Foreground = (System.Windows.Media.Brush)FindResource("MutedBrush");
            return;
        }
        if (!IsValidUsername(u))
        {
            CrEmailPreview.Text = "Username mein sirf letters, digits, . _ - allowed hain (dot se start/end nahi).";
            CrEmailPreview.Foreground = (System.Windows.Media.Brush)FindResource("RedBrush");
            return;
        }
        CrEmailPreview.Text = "Your new email: " + u + "@outlook.com";
        CrEmailPreview.Foreground = (System.Windows.Media.Brush)FindResource("GreenBrush");
    }

    private void CrUsername_TextChanged(object s, TextChangedEventArgs e) => UpdateCrEmailPreview();

    private void CrCountryCombo_Changed(object s, SelectionChangedEventArgs e)
    {
        if (!_initialized) return;
        SuggestNames(force: false);
    }

    private void CrSuggestNamesBtn_Click(object s, RoutedEventArgs e) => SuggestNames(force: true);

    private void SuggestNames(bool force)
    {
        var country = ComboText(CrCountryCombo);
        if (string.IsNullOrEmpty(country)) country = "USA";
        if (!CountryNames.TryGetValue(country, out var names)) names = CountryNames["USA"];
        var rnd = Random.Shared;
        if (force || string.IsNullOrWhiteSpace(CrFirstName.Text)) CrFirstName.Text = names.First[rnd.Next(names.First.Length)];
        if (force || string.IsNullOrWhiteSpace(CrLastName.Text)) CrLastName.Text = names.Last[rnd.Next(names.Last.Length)];
        if (force || string.IsNullOrWhiteSpace(CrUsername.Text))
        {
            var baseName = (CrFirstName.Text.Trim() + "." + CrLastName.Text.Trim()).ToLowerInvariant();
            CrUsername.Text = new string(baseName.Where(c => char.IsLetterOrDigit(c) || c == '.').ToArray());
        }
        UpdateCrEmailPreview();
    }

    private void CrGenerateBtn_Click(object s, RoutedEventArgs e)
    {
        var pwd = BrowserService.GenerateSecurePassword();
        SetCrPassword(pwd);
        System.Windows.MessageBox.Show("A secure password was generated into the password field. Press Show to see it, and save it in your password manager before continuing.", "Password generated", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    // Opens the official signup page for one account (single or bulk).
    // In the Built-in browser the fields are auto-filled; in an external
    // browser the page just opens and the user types.
    private void StartSignup(BrowserFillData fill, string displayName, string browser)
    {
        var email = (fill.Username ?? "").Trim() + "@outlook.com";
        fill.Email = email;
        var temp = new Account { Email = email, BrowserProfile = "Signup", Browser = browser, AccountName = displayName };
        OpenAccount(temp, BrowserService.MicrosoftSignupUrl, fill);
        _verification.Require(VerificationState.WaitingCaptcha, email);
        UpdateVerificationUi();
        CreateStatusText.Text = "The official Microsoft signup page is open for " + email
            + (browser == "BuiltIn" ? " — the fields are filled for you automatically." : " — type the details yourself (auto-fill works in the Built-in browser only).")
            + " Complete CAPTCHA / phone / OTP yourself in the browser, then press Resume. This tool never bypasses Microsoft security checks.";
        _logs.Log("Account Creation Started", "Account creation started on the official Microsoft signup page for " + email + ".");
    }

    private void OpenSignupBtn_Click(object s, RoutedEventArgs e)
    {
        var username = CrUsername.Text.Trim();
        if (!IsValidUsername(username)) { System.Windows.MessageBox.Show("Enter a valid username first (letters, digits, . _ - only). @outlook.com is added automatically.", "Invalid username", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        if (string.IsNullOrWhiteSpace(CrFirstName.Text) || string.IsNullOrWhiteSpace(CrLastName.Text)) { System.Windows.MessageBox.Show("Enter the first and last name.", "Missing name", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        var fill = new BrowserFillData
        {
            Username = username,
            FirstName = CrFirstName.Text.Trim(),
            LastName = CrLastName.Text.Trim(),
            Dob = CrDob.SelectedDate,
            RecoveryEmail = CrRecovery.Text.Trim(),
            Password = GetCrPassword()
        };
        StartSignup(fill, string.IsNullOrWhiteSpace(CrDisplayName.Text) ? username : CrDisplayName.Text.Trim(), ComboText(CrBrowserCombo));
    }

    private void SaveCreatedBtn_Click(object s, RoutedEventArgs e)
    {
        var username = CrUsername.Text.Trim();
        if (!IsValidUsername(username)) { System.Windows.MessageBox.Show("Enter the username of the account you just created. @outlook.com is added automatically.", "Invalid username", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        var email = username + "@outlook.com";
        var a = new Account
        {
            ClientName = CrFirstName.Text.Trim() + " " + CrLastName.Text.Trim(),
            AccountName = string.IsNullOrWhiteSpace(CrDisplayName.Text) ? email : CrDisplayName.Text.Trim(),
            Email = email, RecoveryEmail = CrRecovery.Text.Trim(), BrowserProfile = "Default",
            Browser = ComboText(CrBrowserCombo), Status = LoginStatus.PendingVerification, CreatedAt = DateTime.Now
        };
        try
        {
            a.Id = _db.AddAccount(a);
            var pwd = GetCrPassword();
            if (!string.IsNullOrEmpty(pwd)) { CredentialService.Save(email, pwd); a.HasStoredPassword = true; _db.UpdateAccount(a); }
            _logs.Log("Account Creation Completed", $"Account creation completed for {email}");
            LoadAccounts();
            System.Windows.MessageBox.Show("Account saved. Mark it Active after you confirm the mailbox opens.", "Saved", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { System.Windows.MessageBox.Show("Could not save the account: " + ex.Message, "Database error", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    // ---------- Bulk creation (up to 5 accounts, one by one) ----------
    private sealed class BulkEntry : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        public string FirstName { get; set; } = "";
        public string LastName { get; set; } = "";
        public string Country { get; set; } = "USA";
        public string Username { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public DateTime? Dob { get; set; }
        public string RecoveryEmail { get; set; } = "";
        public string Password { get; set; } = "";
        public string Email => Username.Trim() + "@outlook.com";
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
            }
        }
        public string Display => $"{Email} — {FirstName} {LastName} ({Country}) — {Status}";
    }
    private readonly ObservableCollection<BulkEntry> _bulkQueue = new();
    private int _bulkIndex = -1;
    private bool _bulkRunning;

    private void BulkAddBtn_Click(object s, RoutedEventArgs e)
    {
        if (_bulkQueue.Count >= 5) { System.Windows.MessageBox.Show("Queue full — maximum 5 accounts at a time. Finish or clear the queue first.", "Queue full", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        var username = CrUsername.Text.Trim();
        if (!IsValidUsername(username)) { System.Windows.MessageBox.Show("Enter a valid username first (letters, digits, . _ - only).", "Invalid username", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        if (_bulkQueue.Any(b => b.Username.Equals(username, StringComparison.OrdinalIgnoreCase))) { System.Windows.MessageBox.Show("This username is already in the queue.", "Duplicate username", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        if (string.IsNullOrWhiteSpace(CrFirstName.Text) || string.IsNullOrWhiteSpace(CrLastName.Text)) { System.Windows.MessageBox.Show("Enter the first and last name.", "Missing name", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        _bulkQueue.Add(new BulkEntry
        {
            FirstName = CrFirstName.Text.Trim(), LastName = CrLastName.Text.Trim(),
            Country = string.IsNullOrEmpty(ComboText(CrCountryCombo)) ? "USA" : ComboText(CrCountryCombo),
            Username = username,
            DisplayName = string.IsNullOrWhiteSpace(CrDisplayName.Text) ? username : CrDisplayName.Text.Trim(),
            Dob = CrDob.SelectedDate, RecoveryEmail = CrRecovery.Text.Trim(), Password = GetCrPassword()
        });
        BulkStatusText.Text = $"Added {username}@outlook.com to the queue ({_bulkQueue.Count}/5).";
        _logs.Log("Account Creation Started", $"Bulk queue: added {username}@outlook.com ({_bulkQueue.Count}/5).");
    }

    private void BulkStartBtn_Click(object s, RoutedEventArgs e)
    {
        if (_bulkRunning) return;
        if (_bulkQueue.Count == 0) { System.Windows.MessageBox.Show("Queue is empty — add at least one account first.", "Empty queue", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        _bulkRunning = true; _bulkIndex = 0;
        BulkStartBtn.IsEnabled = false; BulkNextBtn.IsEnabled = true; BulkSkipBtn.IsEnabled = true; BulkClearBtn.IsEnabled = false;
        StartBulkEntry(_bulkIndex);
    }

    private void StartBulkEntry(int index)
    {
        var entry = _bulkQueue[index];
        entry.Status = "Creating";
        var fill = new BrowserFillData { Username = entry.Username, FirstName = entry.FirstName, LastName = entry.LastName, Dob = entry.Dob, RecoveryEmail = entry.RecoveryEmail, Password = entry.Password };
        StartSignup(fill, entry.DisplayName, ComboText(CrBrowserCombo));
        entry.Status = "Waiting verification";
        BulkStatusText.Text = $"Bulk {index + 1} of {_bulkQueue.Count}: {entry.Email} — browser mein CAPTCHA / phone / OTP complete karo, phir “Done — Next Account” dabao.";
    }

    private void BulkNextBtn_Click(object s, RoutedEventArgs e)
    {
        if (!_bulkRunning || _bulkIndex < 0 || _bulkIndex >= _bulkQueue.Count) return;
        var entry = _bulkQueue[_bulkIndex];
        try { SaveBulkEntry(entry); entry.Status = "Done"; }
        catch (Exception ex)
        {
            entry.Status = "Failed";
            _logs.Log("Error Occurred", "Bulk save failed for " + entry.Email + ": " + ex.Message);
            System.Windows.MessageBox.Show("Could not save " + entry.Email + ": " + ex.Message, "Save failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        AdvanceBulk();
    }

    private void BulkSkipBtn_Click(object s, RoutedEventArgs e)
    {
        if (!_bulkRunning || _bulkIndex < 0 || _bulkIndex >= _bulkQueue.Count) return;
        _bulkQueue[_bulkIndex].Status = "Failed";
        _logs.Log("Account Creation Started", "Bulk queue: skipped " + _bulkQueue[_bulkIndex].Email + ".");
        AdvanceBulk();
    }

    private void AdvanceBulk()
    {
        _bulkIndex++;
        if (_bulkIndex < _bulkQueue.Count) { StartBulkEntry(_bulkIndex); return; }
        FinishBulk();
    }

    private void FinishBulk()
    {
        var done = _bulkQueue.Count(b => b.Status == "Done");
        _bulkRunning = false; _bulkIndex = -1;
        BulkStartBtn.IsEnabled = true; BulkNextBtn.IsEnabled = false; BulkSkipBtn.IsEnabled = false; BulkClearBtn.IsEnabled = true;
        BulkStatusText.Text = $"Bulk creation complete: {done} of {_bulkQueue.Count} account(s) saved.";
        _verification.Resume(); UpdateVerificationUi();
        LoadAccounts();
        System.Windows.MessageBox.Show($"Bulk creation complete: {done} of {_bulkQueue.Count} account(s) saved.", "Bulk creation", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void BulkClearBtn_Click(object s, RoutedEventArgs e)
    {
        if (_bulkRunning) { System.Windows.MessageBox.Show("Bulk creation is running — finish it first.", "Bulk running", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        _bulkQueue.Clear();
        BulkStatusText.Text = "Queue cleared.";
    }

    private void SaveBulkEntry(BulkEntry entry)
    {
        var a = new Account
        {
            ClientName = entry.FirstName + " " + entry.LastName,
            AccountName = string.IsNullOrWhiteSpace(entry.DisplayName) ? entry.Email : entry.DisplayName,
            Email = entry.Email, RecoveryEmail = entry.RecoveryEmail, BrowserProfile = "Default",
            Browser = ComboText(CrBrowserCombo), Status = LoginStatus.PendingVerification, CreatedAt = DateTime.Now
        };
        a.Id = _db.AddAccount(a);
        if (!string.IsNullOrEmpty(entry.Password)) { CredentialService.Save(entry.Email, entry.Password); a.HasStoredPassword = true; _db.UpdateAccount(a); }
        _logs.Log("Account Creation Completed", $"Bulk account saved: {entry.Email}");
    }

    // ---------- Verification ----------
    private void UpdateVerificationUi()
    {
        VerifyStatusText.Text = _verification.StatusText;
        VerifyAccountText.Text = string.IsNullOrEmpty(_verification.AccountEmail) ? "No account pending." : $"Account: {_verification.AccountEmail}";
        ResumeBtn.IsEnabled = _verification.IsPaused;
        StatusPill.Text = _verification.IsPaused ? "● Paused - verification needed" : "● Ready";
    }
    private void ResumeBtn_Click(object s, RoutedEventArgs e)
    {
        _verification.Resume();
        UpdateVerificationUi();
        _logs.Log("Verification Required", "Verification resumed by user: " + _verification.StatusText);
        System.Windows.MessageBox.Show("Resumed. Continue the signup / login steps in the browser window.", "Resumed", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    // ---------- Export ----------
    private void BrowseExportBtn_Click(object s, RoutedEventArgs e)
    {
        var dlg = new System.Windows.Forms.FolderBrowserDialog { SelectedPath = ExportFolderBox.Text };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) ExportFolderBox.Text = dlg.SelectedPath;
    }
    private void ExportSelectedBtn_Click(object s, RoutedEventArgs e)
    {
        var sel = SelectedAccounts();
        if (sel.Count == 0) { System.Windows.MessageBox.Show("Select one or more accounts first.", "Nothing selected", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        DoExport(sel);
    }
    private void DoExportBtn_Click(object s, RoutedEventArgs e)
    {
        var scope = ComboText(ExportScopeCombo);
        var accounts = scope == "Selected Accounts" ? SelectedAccounts() : _accounts.ToList();
        if (accounts.Count == 0) { System.Windows.MessageBox.Show("There are no accounts to export.", "Nothing to export", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        DoExport(accounts);
    }
    private void DoExport(List<Account> accounts) => DoExport(accounts, ComboText(ExportFormatCombo).Contains("Text"), ExportFolderBox.Text.Trim());
    private void DoExport(List<Account> accounts, bool exportText, string folderOverride)
    {
        var folder = string.IsNullOrWhiteSpace(folderOverride) ? ExportService.DefaultFolder : folderOverride;
        var free = ResourceMonitorService.FreeDiskMb(folder);
        if (free >= 0 && free < 50)
        { System.Windows.MessageBox.Show("Very little disk space is free. Free some space before exporting.", "Insufficient disk space", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        var name = string.IsNullOrWhiteSpace(ExportFileName.Text) ? "Outlook Accounts" : ExportFileName.Text.Trim();
        try
        {
            string path = exportText
                ? ExportService.ExportTxt(accounts, folder, name)
                : ExportService.ExportXlsx(accounts, folder, name);
            var extra = "";
            if (ExportEncryptedCheck.IsChecked == true)
            {
                if (System.Windows.MessageBox.Show("Export an encrypted credential file too? It is protected with Windows DPAPI for this Windows user only. Confirm you understand this file still contains credentials (encrypted).", "Encrypted credential export", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                {
                    var creds = accounts.Select(a => (a.Email, CredentialService.Read(a.Email) ?? "")).Where(c => !string.IsNullOrEmpty(c.Item2)).ToList();
                    extra = "\nEncrypted credentials: " + ExportService.ExportEncryptedCredentials(creds, folder, name + " - Credentials");
                }
            }
            ExportStatusText.Text = $"Exported {accounts.Count} account(s) to {path}{extra}";
            _logs.Log("Export Completed", $"Exported {accounts.Count} account(s) to {path}");
            System.Windows.MessageBox.Show($"Export completed.\n{path}{extra}\n\nPasswords were not exported in plain text.", "Export completed", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (UnauthorizedAccessException)
        { System.Windows.MessageBox.Show("Export permission denied for that folder. Choose another folder and try again.", "Export permission denied", MessageBoxButton.OK, MessageBoxImage.Error); _logs.Log("Error Occurred", "Export permission denied."); }
        catch (Exception ex) { System.Windows.MessageBox.Show("Export failed: " + ex.Message, "Export failed", MessageBoxButton.OK, MessageBoxImage.Error); _logs.Log("Error Occurred", "Export failed: " + ex.Message); }
    }

    // ---------- Logs ----------
    private void LogFilterCombo_Changed(object s, SelectionChangedEventArgs e)
    {
        // Can fire during InitializeComponent (IsSelected in XAML) while
        // _logs is still null — guard like the other filter handlers.
        if (!_initialized) return;
        var f = ComboText(LogFilterCombo);
        if (LogsList == null) return;
        LogsList.ItemsSource = f == "All events" ? _logs.Entries : _logs.Entries.Where(x => x.Category.Contains(f, StringComparison.OrdinalIgnoreCase) || x.Message.Contains(f, StringComparison.OrdinalIgnoreCase)).ToList();
    }
    private void ClearLogsBtn_Click(object s, RoutedEventArgs e)
    {
        _db.PruneLogs(0);
        _logs.LoadRecent(0);
        _logs.Log("Application Started", "Log history cleared by user.");
    }
    private void ExportLogsBtn_Click(object s, RoutedEventArgs e)
    {
        try
        {
            var folder = ExportService.DefaultFolder;
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "Automation Logs.txt");
            File.WriteAllLines(path, _logs.Entries.Select(x => $"{x.Time:yyyy-MM-dd HH:mm:ss} [{x.Category}] {x.Message}"));
            System.Windows.MessageBox.Show("Logs exported to " + path, "Logs exported", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { System.Windows.MessageBox.Show("Could not export logs: " + ex.Message, "Export failed", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    // ---------- Resources ----------
    private void RefreshResources()
    {
        _resources.Refresh();
        if (Math.Abs(_resources.CpuPercent - _lastCpuShown) > 0.5)
        {
            _lastCpuShown = _resources.CpuPercent;
            CpuText.Text = $"CPU: {_resources.CpuPercent:F0}%";
            CpuBar.Value = _resources.CpuPercent;
        }
        if (Math.Abs(_resources.MemoryLoadPercent - _lastRamShown) > 0.5)
        {
            _lastRamShown = _resources.MemoryLoadPercent;
            RamText.Text = $"RAM load: {_resources.MemoryLoadPercent}%";
            RamBar.Value = _resources.MemoryLoadPercent;
            AvailRamText.Text = $"Available RAM: {_resources.AvailableRamMb} MB of {_resources.TotalRamMb} MB";
        }
        var warning = _resources.IsHighMemory ? $"High RAM usage ({_resources.MemoryLoadPercent}%). Avoid launching more windows or emulators."
            : _resources.IsHighCpu ? $"High CPU usage ({_resources.CpuPercent:F0}%). Wait before launching more."
            : "";
        if (warning != _lastWarning) { _lastWarning = warning; ResourceWarningText.Text = warning; }
        RefreshDashboard();
    }

    private void LowResourceToggle_Changed(object s, RoutedEventArgs e)
    {
        if (!_initialized) return;
        if (_settings == null) return;
        _settings.Current.LowResourceMode = LowResourceToggle.IsChecked == true;
        try { _settings.Save(); } catch { }
        _logs?.Log("Application Started", "Low Resource Mode " + (_settings.Current.LowResourceMode ? "enabled." : "disabled."));
    }

    // ---------- Settings ----------
    private void LoadSettingsIntoUi()
    {
        var s = _settings.Current;
        SetWinCount.Text = s.DefaultBrowserWindowCount.ToString();
        SetEmuCount.Text = s.DefaultEmulatorCount.ToString();
        SetTimeout.Text = s.AutomationTimeoutSeconds.ToString();
        SetLogRetention.Text = s.LogRetentionDays.ToString();
        SetExportFolder.Text = s.ExportFolder;
        SetLowResource.IsChecked = s.LowResourceMode;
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
        foreach (ComboBoxItem i in SetDefaultEmulator.Items) if ((string)i.Content == s.DefaultEmulator) SetDefaultEmulator.SelectedItem = i;
        foreach (ComboBoxItem i in SetTheme.Items) if ((string)i.Content == s.Theme) SetTheme.SelectedItem = i;
        // Old installs saved "Command Workspace"; the only theme now is
        // the light one, so fall back to it instead of leaving nothing selected.
        if (SetTheme.SelectedItem == null && SetTheme.Items.Count > 0) SetTheme.SelectedIndex = 0;
    }

    private void SaveSettingsBtn_Click(object s, RoutedEventArgs e)
    {
        var st = _settings.Current;
        if (int.TryParse(SetWinCount.Text, out var w)) st.DefaultBrowserWindowCount = Math.Clamp(w, 1, 12);
        if (int.TryParse(SetEmuCount.Text, out var em)) st.DefaultEmulatorCount = Math.Clamp(em, 1, 6);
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
        st.DefaultEmulator = ComboText(SetDefaultEmulator);
        st.Theme = ComboText(SetTheme);
        st.ExportFolder = SetExportFolder.Text.Trim();
        st.LowResourceMode = SetLowResource.IsChecked == true;
        st.SecureCredentialStorage = SetSecureStorage.IsChecked == true;
        st.StartWithWindows = SetStartup.IsChecked == true;
        st.CheckForUpdatesOnStartup = SetCheckUpdates.IsChecked == true;
        if (int.TryParse(SetUpdateInterval.Text, out var ui)) st.UpdateCheckIntervalHours = Math.Clamp(ui, 1, 24);
        try
        {
            _settings.Save();
            ExportFolderBox.Text = st.ExportFolder;
            LowResourceToggle.IsChecked = st.LowResourceMode;
            ApplyUpdateTimerInterval();
            System.Windows.MessageBox.Show("Settings saved.", "Settings", MessageBoxButton.OK, MessageBoxImage.Information);
            _logs.Log("Application Started", "Settings saved.");
        }
        catch (Exception ex) { System.Windows.MessageBox.Show("Could not save settings: " + ex.Message, "Settings error", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void RestoreDefaultsBtn_Click(object s, RoutedEventArgs e)
    {
        if (System.Windows.MessageBox.Show("Restore all settings to defaults?", "Restore Defaults", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _settings.RestoreDefaults();
        LoadSettingsIntoUi();
        ExportFolderBox.Text = _settings.Current.ExportFolder;
        LowResourceToggle.IsChecked = _settings.Current.LowResourceMode;
        System.Windows.MessageBox.Show("Settings restored to defaults.", "Settings", MessageBoxButton.OK, MessageBoxImage.Information);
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
    private void HeaderAboutBtn_Click(object s, RoutedEventArgs e) { ShowPage("Settings"); SettingsTabs.SelectedIndex = 4; }
    private void DashSearchBox_TextChanged(object s, TextChangedEventArgs e)
    {
        if (!_initialized) return;
        if (SearchBox != null && SearchBox.Text != DashSearchBox.Text) SearchBox.Text = DashSearchBox.Text;
        ApplyFilter();
    }
    private void DashRowOpenBtn_Click(object s, RoutedEventArgs e) { if ((s as Button)?.DataContext is Account a) OpenAccount(a, BrowserService.OutlookLoginUrl); }
    private void DashOpenSelectedBtn_Click(object s, RoutedEventArgs e) => OpenBtn_Click(s, e);
    private void DashAddBtn_Click(object s, RoutedEventArgs e) => ShowPage("AddAccount");
    private void DashCreateBtn_Click(object s, RoutedEventArgs e) => ShowPage("CreateAccount");
    private void TileInstalledBtn_Click(object s, RoutedEventArgs e)
    {
        var installed = _browsers.DetectInstalled().FirstOrDefault();
        if (installed == null) { System.Windows.MessageBox.Show("No installed browser detected (Edge / Chrome / Firefox). Use the built-in browser.", "No installed browser", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        LaunchSelectedWindows(installed.Kind);
    }
    private void TileBuiltInBtn_Click(object s, RoutedEventArgs e) => LaunchSelectedWindows("BuiltIn");
    private void TileEmulatorBtn_Click(object s, RoutedEventArgs e) => ShowPage("EmulatorManager");
    private void TileBackgroundBtn_Click(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void DashCrUsername_TextChanged(object s, TextChangedEventArgs e)
    {
        if (DashCrEmailPreview == null) return;
        var u = DashCrUsername.Text.Trim();
        if (string.IsNullOrEmpty(u)) { DashCrEmailPreview.Text = ""; return; }
        DashCrEmailPreview.Text = IsValidUsername(u) ? "Your new email: " + u + "@outlook.com" : "Username mein sirf letters, digits, . _ - allowed hain.";
        DashCrEmailPreview.Foreground = IsValidUsername(u)
            ? (System.Windows.Media.Brush)FindResource("GreenBrush")
            : (System.Windows.Media.Brush)FindResource("RedBrush");
    }
    private void DashCrGenerateBtn_Click(object s, RoutedEventArgs e) => SetDashCrPassword(BrowserService.GenerateSecurePassword());
    private void DashCrStartBtn_Click(object s, RoutedEventArgs e)
    {
        var username = DashCrUsername.Text.Trim();
        if (!IsValidUsername(username)) { System.Windows.MessageBox.Show("Enter a valid username first (letters, digits, . _ - only). @outlook.com is added automatically.", "Invalid username", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        var display = DashCrDisplayName.Text.Trim();
        if (string.IsNullOrWhiteSpace(display)) { System.Windows.MessageBox.Show("Enter an account name (first name) first.", "Missing name", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        var parts = display.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var fill = new BrowserFillData
        {
            Username = username,
            FirstName = parts.Length > 0 ? parts[0] : "",
            LastName = parts.Length > 1 ? string.Join(" ", parts.Skip(1)) : "",
            Dob = DashCrDob.SelectedDate,
            RecoveryEmail = DashCrRecovery.Text.Trim(),
            Password = GetDashCrPassword()
        };
        StartSignup(fill, display, _settings.Current.DefaultBrowser);
    }
    private void DashBrowseBtn_Click(object s, RoutedEventArgs e)
    {
        var dlg = new System.Windows.Forms.FolderBrowserDialog { SelectedPath = DashExportFolder.Text };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) DashExportFolder.Text = dlg.SelectedPath;
    }
    private void DashExportBtn_Click(object s, RoutedEventArgs e)
    {
        if (_accounts.Count == 0) { System.Windows.MessageBox.Show("There are no accounts to export.", "Nothing to export", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        DoExport(_accounts.ToList(), DashExportText.IsChecked == true, DashExportFolder.Text.Trim());
    }

    // ---------- Auto-update ----------
    private void ApplyUpdateTimerInterval()
    {
        _updateTimer.Interval = TimeSpan.FromHours(Math.Clamp(_settings.Current.UpdateCheckIntervalHours, 1, 24));
    }

    private async void CheckUpdatesBtn_Click(object s, RoutedEventArgs e)
    {
        UpdateStatusText.Text = "Check ho raha hai...";
        await CheckForUpdatesAsync(true);
        UpdateStatusText.Text = "Check complete.";
    }

    private async Task CheckForUpdatesAsync(bool force)
    {
        if (_updateCheckRunning) return;
        var s = _settings.Current;
        var interval = TimeSpan.FromHours(Math.Clamp(s.UpdateCheckIntervalHours, 1, 24));
        if (!force)
        {
            // Polite: never check more often than the interval, and never
            // re-prompt within the interval after the user said "Baad Mein".
            if (s.LastUpdateCheckUtc != default && DateTime.UtcNow - s.LastUpdateCheckUtc < interval) return;
            if (s.LastUpdateReminderUtc != default && DateTime.UtcNow - s.LastUpdateReminderUtc < interval) return;
        }
        _updateCheckRunning = true;
        try
        {
            var info = await _updates.CheckForUpdateAsync();
            s.LastUpdateCheckUtc = DateTime.UtcNow;
            try { _settings.Save(); } catch { }
            _logs.Log("Application Started", info.Available ? "Update available: v" + info.LatestVersion + "." : "Update check: no new version.");
            if (info.Available)
            {
                var win = new UpdateWindow(info, _updates, () =>
                {
                    _settings.Current.LastUpdateReminderUtc = DateTime.UtcNow;
                    try { _settings.Save(); } catch { }
                });
                win.Owner = this;
                win.ShowDialog();
            }
            else if (force)
            {
                System.Windows.MessageBox.Show("Aap latest version par hain (" + AppVersion.Display + ").", "Update Check", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            _logs.Log("Error Occurred", "Update check failed: " + ex.Message);
            if (force) System.Windows.MessageBox.Show("Update check nahi ho saka: " + ex.Message, "Update Check", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { _updateCheckRunning = false; }
    }
}
