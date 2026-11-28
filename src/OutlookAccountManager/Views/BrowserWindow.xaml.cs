using System;
using System.Collections.Generic;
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

// Real built-in browser (WebView2). Each window gets its own user-data
// folder per account, so sessions stay isolated per account.
//
// ENGINE (v0.06, verified): WebView2 IS Microsoft Edge (Chromium) —
// the same Chromium engine Chrome uses. There is no separate "Chrome
// engine" to embed (Google ships no embeddable WebView; CEF would be a
// second, huge dependency for zero gain). WebView2's default
// user-agent is already Edge-on-Windows, so Microsoft's pages treat
// it like Edge — no user-agent override is set.
//
// AUTO-FILL ENGINE (v0.04): Microsoft's signup is a multi-step SPA — the
// steps change by DOM swap, NOT navigation, so NavigationCompleted alone
// can never fill past the first step (that is why 0.03 stopped after the
// email). A 2-second poll runs the step-aware script instead: it fills
// the CURRENT step's fields, verifies each value stuck (read-back), then
// auto-clicks that step's Next — email -> password -> first/last name ->
// date of birth -> done. It PAUSES only at CAPTCHA / phone / OTP (amber
// banner + Resume continues from the same step). A step advancing is
// NEVER a failure: page errors are shown as text only. A "username
// already taken" error triggers an automatic retry with a free variant
// (max 5 attempts), and the accepted variant is reported so the account
// record / queue entry is updated. Fill runs ONLY on Microsoft
// login/signup hosts, and NEVER throws: a failed fill just leaves the
// fields for the user to type. External browsers can never be filled
// (separate processes) — the extension covers Edge / Chrome.
public partial class BrowserWindow : Window
{
    private readonly Account _account;
    private readonly string _profileDir;
    private readonly BrowserFillData? _fill;
    private readonly string? _proxyArg;

    private DispatcherTimer? _fillTimer;
    private bool _filling;
    private bool _fillDone;
    private bool _fillPaused;
    private bool _challengePaused;
    private bool _manualTakenPause;
    private bool _adoptManualUsername;

    // Username taken-retry state (checklist item 4).
    private string _baseUsername;
    private readonly string _originalEmail;
    private string _currentUsername;
    private int _takenAttempts;
    private bool _takenReported;
    private string? _forceEmail;
    private (DateTime At, string Value)? _pendingTakenCheck;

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
    public event EventHandler<UsernameAcceptedEventArgs>? FillUsernameAccepted;
    public string AccountEmail => _account.Email;

    public BrowserWindow(Account account, string profileDir, string startUrl, BrowserFillData? fill = null, string? proxyArg = null)
    {
        InitializeComponent();
        _account = account; _profileDir = profileDir; _fill = fill; _proxyArg = proxyArg;
        _currentUsername = fill?.Username ?? "";
        if (string.IsNullOrEmpty(_currentUsername) && !string.IsNullOrEmpty(fill?.Email))
            _currentUsername = fill.Email.Split('@')[0];
        _baseUsername = _currentUsername;
        _originalEmail = fill?.Email ?? (_currentUsername + "@outlook.com");
        AccountLabel.Text = string.IsNullOrEmpty(_account.Email) ? L.T("Bw_Title") : _account.Email;
        Title = string.IsNullOrEmpty(_account.Email) ? L.T("Bw_Title") : "Outlook - " + _account.Email;
        SetFillState();
        AddTab(startUrl);
        if (_fill != null)
        {
            _fillTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _fillTimer.Tick += async (_, _) => await RunFillTickAsync();
            _fillTimer.Start();
        }
        Closed += (_, _) => { try { _fillTimer?.Stop(); } catch { } };
        StateChanged += (_, _) => UpdateMaximizeGlyph();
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
        // BrowserWindow.xaml) — update ITS text, don't replace the
        // Content with a bare string.
        try
        {
            var tb = MaxButton.Content as TextBlock ?? new TextBlock
            {
                FontFamily = new System.Windows.Media.FontFamily("Segoe MDL2 Assets"),
                FontSize = 14,
                Foreground = System.Windows.Media.Brushes.White
            };
            tb.Text = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
            MaxButton.Content = tb;
        }
        catch { }
    }

    // First open must land fully on screen: on a short screen (e.g.
    // 1366x768) a fixed 1100x750 window centered by the OS can start
    // with its title bar above the visible area.
    private void BrowserWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var wa = SystemParameters.WorkArea;
        var w = Math.Min(1100, wa.Width * 0.95);
        var h = Math.Min(750, wa.Height * 0.95);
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
        var closeBtn = new Button
        {
            Content = "\uE8BB", FontSize = 13, FontFamily = new System.Windows.Media.FontFamily("Segoe MDL2 Assets"),
            Padding = new Thickness(6, 0, 2, 0),
            Background = System.Windows.Media.Brushes.Transparent, BorderThickness = new Thickness(0),
            Foreground = (System.Windows.Media.Brush)FindResource("MutedBrush"),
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
            BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xD8, 0xE4, 0xF2)),
            BorderThickness = new Thickness(1, 1, 1, 0),
            Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xED, 0xF3, 0xFC)),
            Child = inner
        };
        chip.MouseLeftButtonUp += (_, _) => SelectTab(tab);
        tab.Chip = chip;
        _tabs.Add(tab);
        // The + button is the last child of the tab strip: insert the chip
        // right before it, so + always sits after the last tab.
        TabStrip.Children.Insert(Math.Max(0, TabStrip.Children.Count - 1), chip);
        WebViewHost.Children.Add(wv);
        SelectTab(tab);
        // Shared environment (v0.05): created once per window, so the
        // --proxy-server option is honoured for every tab, not just the
        // first. Each window still has its own profile folder.
        if (_sharedEnv == null)
        {
            var options = string.IsNullOrEmpty(_proxyArg)
                ? null
                : new Microsoft.Web.WebView2.Core.CoreWebView2EnvironmentOptions("--proxy-server=" + _proxyArg);
            try { _sharedEnv = await Microsoft.Web.WebView2.Core.CoreWebView2Environment.CreateAsync(null, _profileDir, options); }
            catch { /* WebView2 missing on this PC: the tab stays empty. */ }
        }
        if (_sharedEnv != null)
        {
            try { await wv.EnsureCoreWebView2Async(_sharedEnv); }
            catch { /* WebView2 missing on this PC: the tab stays empty. */ }
        }
        if (wv.CoreWebView2 == null) return;
        wv.CoreWebView2.NavigationStarting += (_, _) =>
        {
            if (_selectedTab != tab) return;
            LoadingBar.Visibility = Visibility.Visible;
            StatusLabel.Text = L.T("Bw_StepWaiting");
        };
        wv.CoreWebView2.NavigationCompleted += async (_, _) =>
        {
            if (_selectedTab == tab)
            {
                LoadingBar.Visibility = Visibility.Collapsed;
                AddressBox.Text = wv.Source.ToString();
                tab.TitleText.Text = string.IsNullOrWhiteSpace(wv.CoreWebView2.DocumentTitle) ? "Outlook" : wv.CoreWebView2.DocumentTitle;
            }
            await RunFillTickAsync();
        };
        wv.CoreWebView2.SourceChanged += (_, _) =>
        {
            if (_selectedTab == tab) AddressBox.Text = wv.Source.ToString();
        };
        wv.Source = new Uri(url);
    }

    private void SelectTab(TabView tab)
    {
        _selectedTab = tab;
        foreach (var t in _tabs)
        {
            t.View.Visibility = t == tab ? Visibility.Visible : Visibility.Collapsed;
            t.Chip.Background = t == tab
                ? System.Windows.Media.Brushes.White
                : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xED, 0xF3, 0xFC));
            t.TitleText.FontWeight = t == tab ? FontWeights.SemiBold : FontWeights.Normal;
            t.TitleText.Foreground = t == tab
                ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x17, 0x23, 0x3B))
                : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x5B, 0x6B, 0x84));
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

    private void Navigate(string url)
    {
        if (CurrentWebView == null) return;
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) url = "https://" + url;
        try { CurrentWebView.Source = new Uri(url); }
        catch { System.Windows.MessageBox.Show(L.T("Bw_BadAddress"), L.T("Bw_Title"), MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    // Microsoft hosts only — never inject into any other page.
    private static readonly string[] FillHosts =
    {
        "signup.live.com", "login.live.com", "login.microsoftonline.com", "outlook.live.com"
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
                FillStatusLabel.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x15, 0x80, 0x3D));
                FillPill.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xDC, 0xFC, 0xE7));
            }
            else
            {
                FillStatusLabel.Text = L.T("Bw_FillOff");
                FillStatusLabel.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x64, 0x74, 0x8B));
                FillPill.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF1, 0xF5, 0xF9));
            }
            FillPauseBtn.Content = L.T("Bw_Pause");
            return;
        }
        FillPauseBtn.IsEnabled = true;
        bool paused = _fillPaused || _challengePaused;
        FillStatusLabel.Text = paused ? L.T("Bw_FillPaused") : L.T("Bw_FillOn");
        FillStatusLabel.Foreground = paused
            ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xB4, 0x53, 0x09))
            : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x15, 0x80, 0x3D));
        FillPill.Background = paused
            ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFE, 0xF3, 0xC7))
            : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xDC, 0xFC, 0xE7));
        FillPauseBtn.Content = paused ? L.T("Bw_Resume") : L.T("Bw_Pause");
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

    public void ResumeAutoFill()
    {
        if (_manualTakenPause) _adoptManualUsername = true;
        _manualTakenPause = false;
        _fillPaused = false;
        _challengePaused = false;
        CaptchaBanner.Visibility = Visibility.Collapsed;
        SetFillState();
        SetStatus(L.T("Bw_Resumed"));
        if (_fill != null && !_fillDone)
        {
            _fillTimer?.Start();
            _ = RunFillTickAsync();
        }
    }

    private void PauseForChallenge(string kind)
    {
        _challengePaused = true;
        _fillTimer?.Stop();
        CaptchaBannerText.Text = kind switch
        {
            "phone" => L.T("Bw_PhoneBanner"),
            "otp" => L.T("Bw_OtpBanner"),
            _ => L.T("Bw_CaptchaBanner")
        };
        CaptchaBanner.Visibility = Visibility.Visible;
        SetFillState();
        SetStatus(CaptchaBannerText.Text);
        try { FillChallenge?.Invoke(this, new FillChallengeEventArgs(kind, _originalEmail)); } catch { }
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
    }

    private void FinishFill()
    {
        if (_fillDone) return;
        _fillDone = true;
        _fillTimer?.Stop();
        SetStatus(L.T("Bw_StepDone"));
        try { FillFinished?.Invoke(this, EventArgs.Empty); } catch { }
    }

    private async Task RunFillTickAsync()
    {
        if (_fill == null || _fillDone || _fillPaused || _challengePaused || _filling) return;
        _filling = true;
        try
        {
            var wv = CurrentWebView;
            if (wv?.CoreWebView2 == null) return;
            var host = new Uri(wv.Source.ToString()).Host.ToLowerInvariant();
            if (!FillHosts.Contains(host)) return;
            var data = new
            {
                username = _currentUsername,
                email = _fill.Email ?? "",
                password = _fill.Password ?? "",
                first = _fill.FirstName ?? "",
                last = _fill.LastName ?? "",
                dob = _fill.Dob?.ToString("yyyy-MM-dd") ?? "",
                forceEmail = _forceEmail ?? ""
            };
            var script = FillScript.Replace("__FILL_JSON__", JsonSerializer.Serialize(data));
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
            var done = Flag("done");
            var takenError = Flag("takenError");
            var clickedNext = Flag("clickedNext");
            var pageError = Text("pageError");
            var currentEmail = Text("currentEmailValue");

            if (done) { FinishFill(); return; }
            if (!string.IsNullOrEmpty(challenge)) { PauseForChallenge(challenge); return; }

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
                    _takenAttempts = 0;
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
            else if (step != "unknown")
                SetStatus(L.T("Bw_FillStepFmt", StepNumber(step), TotalSteps(), StepText(step)));
        }
        catch
        {
            // Auto-fill must never break the browser window.
        }
        finally { _filling = false; }
    }

    private int TotalSteps() => !string.IsNullOrEmpty(_fill?.FirstName) || !string.IsNullOrEmpty(_fill?.LastName) ? 4 : 2;

    private static int StepNumber(string step) => step switch
    {
        "email" => 1, "password" => 2, "name" => 3, "dob" => 4, _ => 1
    };

    private static string StepText(string step) => step switch
    {
        "email" => L.T("Bw_StepEmail"),
        "password" => L.T("Bw_StepPassword"),
        "name" => L.T("Bw_StepName"),
        "dob" => L.T("Bw_StepDob"),
        _ => L.T("Bw_StepWaiting")
    };

    // Username variant for a taken name: base + random digits / "." +
    // digits / "_" + digits / year — inside Outlook's rules (letters,
    // digits, . _ -, starts with a letter, max 64 chars).
    private string MakeVariant(string baseName, int attempt)
    {
        var rnd = Random.Shared;
        string suffix = attempt switch
        {
            1 => rnd.Next(100, 1000).ToString(),
            2 => "." + rnd.Next(100, 1000),
            3 => "_" + rnd.Next(10, 100),
            4 => DateTime.Now.Year.ToString(),
            _ => "." + rnd.Next(1000, 10000)
        };
        int maxBase = Math.Max(1, 64 - suffix.Length);
        var b = baseName.Length > maxBase ? baseName.Substring(0, maxBase) : baseName;
        b = b.TrimEnd('.');
        if (string.IsNullOrEmpty(b)) b = "user";
        return b + suffix;
    }

    private void RetryTaken()
    {
        _pendingTakenCheck = null;
        if (_takenAttempts >= 5)
        {
            PauseForManualUsername();
            return;
        }
        _takenAttempts++;
        var variant = MakeVariant(_baseUsername, _takenAttempts);
        _currentUsername = variant;
        if (_fill != null) { _fill.Username = variant; _fill.Email = variant + "@outlook.com"; }
        _forceEmail = variant;
        SetStatus(L.T("Bw_TakenFmt", variant, _takenAttempts));
    }

    // One script per tick: detects challenges/done, fills the current
    // step's fields (verifying each value stuck), auto-clicks Next, and
    // reports scoped page errors (taken / not available) — never throws.
    private const string FillScript = @"(function(){try{
var d=__FILL_JSON__;
var R={filled:[],clickedNext:false,step:'unknown',challenge:'',pageError:'',takenError:false,done:false,currentEmailValue:''};
function vis(el){return !!el&&el.offsetParent!==null&&!el.disabled;}
function q(sel){var els=document.querySelectorAll(sel);for(var i=0;i<els.length;i++){if(vis(els[i]))return els[i];}return null;}
function qAll(sel){var out=[];var els=document.querySelectorAll(sel);for(var i=0;i<els.length;i++){if(vis(els[i]))out.push(els[i]);}return out;}
function setVal(el,val){if(!vis(el)||val==null||val==='')return false;if(el.value)return false;var p=el.tagName==='SELECT'?HTMLSelectElement.prototype:HTMLInputElement.prototype;try{var s=Object.getOwnPropertyDescriptor(p,'value').set;s.call(el,val);}catch(e){el.value=val;}el.dispatchEvent(new Event('input',{bubbles:true}));el.dispatchEvent(new Event('change',{bubbles:true}));return el.value===val;}
function clearVal(el){if(!vis(el))return;var p=el.tagName==='SELECT'?HTMLSelectElement.prototype:HTMLInputElement.prototype;try{var s=Object.getOwnPropertyDescriptor(p,'value').set;s.call(el,'');}catch(e){el.value='';}el.dispatchEvent(new Event('input',{bubbles:true}));el.dispatchEvent(new Event('change',{bubbles:true}));}
function isRecovery(el){var s=((el.name||'')+' '+(el.id||'')+' '+(el.placeholder||'')).toLowerCase();return s.indexOf('recover')>=0;}
function pickEmail(){var cands=qAll('input[name=""loginfmt""],#MemberName,input[type=""email""],#i0118,input[name*=""mail"" i],input[id*=""email"" i]');for(var i=0;i<cands.length;i++){if(!isRecovery(cands[i])&&cands[i].type!=='password')return cands[i];}return null;}
var cap=q('iframe[src*=""captcha"" i],iframe[src*=""recaptcha"" i],iframe[src*=""hcaptcha"" i]')||q('[id*=""captcha"" i],[class*=""captcha"" i]');
if(cap)R.challenge='captcha';
if(!R.challenge){var otp=q('input[name*=""otp"" i],input[id*=""otp"" i],input[name*=""verificationcode"" i],input[id*=""verificationcode"" i],input[name*=""securitycode"" i],input[placeholder*=""code"" i]');if(otp)R.challenge='otp';}
if(!R.challenge){var tel=q('input[type=""tel""],input[name*=""phone"" i],input[id*=""phone"" i]');if(tel)R.challenge='phone';}
var host=location.host.toLowerCase();
if(host==='outlook.live.com'&&(location.pathname.indexOf('/mail')===0||location.pathname.indexOf('/owa')===0)){R.done=true;return JSON.stringify(R);}
function errText(){var els=qAll('[role=""alert""],[aria-live=""assertive""],[id*=""error"" i],[class*=""error"" i]');for(var i=0;i<els.length;i++){var t=(els[i].innerText||'').trim();if(t)return t;}return '';}
var em=pickEmail();if(em)R.currentEmailValue=em.value||'';
var pw=q('input[type=""password""]');
var fn=q('#FirstName,input[name=""FirstName""]');
var ln=q('#LastName,input[name=""LastName""]');
var mo=q('#BirthMonth'),dy=q('#BirthDay'),yr=q('#BirthYear');
var step='unknown';
if(pw)step='password';else if(fn||ln)step='name';else if(mo||dy||yr)step='dob';else if(em)step='email';
R.step=step;
var pe=errText();if(pe)R.pageError=pe.substring(0,120);
if(/already|taken|not available|isn'?t available|try another|in use|already exists/i.test(pe))R.takenError=true;
if(R.challenge){return JSON.stringify(R);}
function clickNext(){var b=q('button[type=""submit""],#idSIButton9');if(!b){var btns=qAll('button');for(var i=0;i<btns.length;i++){var t=(btns[i].innerText||'').trim().toLowerCase();if(t==='next'||t==='continue'||t==='sign in'){b=btns[i];break;}}}if(!b||b.disabled)return false;var now=Date.now();if(!d.forceEmail&&window.__oamNextAt&&window.__oamNextStep===step&&(now-window.__oamNextAt)<4000)return false;b.click();window.__oamNextAt=now;window.__oamNextStep=step;return true;}
var expectEmail=(host==='signup.live.com')?d.username:d.email;
if(step==='email'&&em){var target=d.forceEmail||expectEmail;var ok=false;if(em.value===target)ok=true;else{if(d.forceEmail)clearVal(em);ok=setVal(em,target);}if(ok){R.filled.push('email');R.currentEmailValue=em.value||'';R.clickedNext=clickNext();}}
else if(step==='password'&&pw){if(pw.value===d.password||setVal(pw,d.password)){R.filled.push('password');R.clickedNext=clickNext();}}
else if(step==='name'){var okF=!fn||fn.value===d.first||setVal(fn,d.first);var okL=!ln||ln.value===d.last||setVal(ln,d.last);if(okF&&okL){if(fn)R.filled.push('first name');if(ln)R.filled.push('last name');R.clickedNext=clickNext();}}
else if(step==='dob'&&d.dob){var pt=d.dob.split('-');var months=['','january','february','march','april','may','june','july','august','september','october','november','december'];function setDob(el,val,txt){if(!el)return true;if(el.value===val)return true;if(el.tagName==='SELECT'){var v=String(parseInt(val,10));for(var k=0;k<el.options.length;k++){if(el.options[k].value===v||el.options[k].value===val){el.value=el.options[k].value;el.dispatchEvent(new Event('change',{bubbles:true}));return true;}}if(txt){for(var k2=0;k2<el.options.length;k2++){if((el.options[k2].text||'').toLowerCase().indexOf(txt)===0){el.value=el.options[k2].value;el.dispatchEvent(new Event('change',{bubbles:true}));return true;}}}return false;}return setVal(el,val);}var okM=setDob(mo,String(parseInt(pt[1],10)),months[parseInt(pt[1],10)]);var okD=setDob(dy,String(parseInt(pt[2],10)),'');var okY=setDob(yr,pt[0],'');if(okM&&okD&&okY){R.filled.push('date of birth');R.clickedNext=clickNext();}}
return JSON.stringify(R);
}catch(e){return JSON.stringify({filled:[],clickedNext:false,step:'unknown',challenge:'',pageError:'',takenError:false,done:false,currentEmailValue:'',error:String((e&&e.message)||e)});}})()";

    private void BackButton_Click(object s, RoutedEventArgs e) => CurrentWebView?.GoBack();
    private void ForwardButton_Click(object s, RoutedEventArgs e) => CurrentWebView?.GoForward();
    private void RefreshButton_Click(object s, RoutedEventArgs e) => CurrentWebView?.Reload();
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
