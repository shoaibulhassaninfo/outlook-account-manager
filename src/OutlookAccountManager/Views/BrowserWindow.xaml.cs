using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Wpf;
using OutlookAccountManager.Models;

namespace OutlookAccountManager.Views;

// Real built-in browser (WebView2). Each window gets its own user-data
// folder per account, so sessions stay isolated per account.
//
// Auto-fill: when fill data is supplied (signup or login opened from the
// app), the fields of the CURRENT page step are filled with JavaScript
// after every navigation — Microsoft's signup is multi-step, so only the
// fields present on this step are filled, and the attempt is repeated
// once after 1.5s in case the page renders its fields late. Fill runs
// ONLY on Microsoft login/signup hosts, and NEVER throws: a failed fill
// just leaves the fields for the user to type. External browsers can
// never be filled (separate processes) — this is a Built-in-browser
// feature only. CAPTCHA / phone / OTP are never filled, by design.
public partial class BrowserWindow : Window
{
    private readonly Account _account;
    private readonly string _profileDir;
    private readonly BrowserFillData? _fill;
    private int _navToken;
    private WebView2? CurrentWebView => (Tabs.SelectedItem as TabItem)?.Content as WebView2;

    public BrowserWindow(Account account, string profileDir, string startUrl, BrowserFillData? fill = null)
    {
        InitializeComponent();
        _account = account; _profileDir = profileDir; _fill = fill;
        AccountLabel.Text = $"Built-in browser - {_account.Email}  |  Profile: {_account.BrowserProfile}";
        Title = $"Outlook - {_account.Email}";
        if (_fill == null)
        {
            FillStatusLabel.Text = "Auto-fill: off";
            FillStatusLabel.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x64, 0x74, 0x8B));
            FillPill.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF1, 0xF5, 0xF9));
        }
        AddTab(startUrl);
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

    private async void AddTab(string url)
    {
        var wv = new WebView2();
        var tab = new TabItem { Header = "Outlook", Content = wv };
        Tabs.Items.Add(tab); Tabs.SelectedItem = tab;
        var env = await Microsoft.Web.WebView2.Core.CoreWebView2Environment.CreateAsync(null, _profileDir);
        await wv.EnsureCoreWebView2Async(env);
        wv.CoreWebView2.NavigationStarting += (_, _) => { LoadingBar.Visibility = Visibility.Visible; StatusLabel.Text = "Loading..."; };
        wv.CoreWebView2.NavigationCompleted += async (_, _) =>
        {
            LoadingBar.Visibility = Visibility.Collapsed; StatusLabel.Text = "Ready";
            AddressBox.Text = wv.Source.ToString();
            tab.Header = string.IsNullOrWhiteSpace(wv.CoreWebView2.DocumentTitle) ? "Outlook" : wv.CoreWebView2.DocumentTitle;
            await TryAutoFillAsync(wv, ++_navToken, allowRetry: true);
        };
        wv.CoreWebView2.SourceChanged += (_, _) => AddressBox.Text = wv.Source.ToString();
        wv.Source = new Uri(url);
    }

    private void Navigate(string url)
    {
        if (CurrentWebView == null) return;
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) url = "https://" + url;
        try { CurrentWebView.Source = new Uri(url); }
        catch { System.Windows.MessageBox.Show("That address could not be opened. Check the address and try again.", "Browser", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    // Microsoft hosts only — never inject into any other page.
    private static readonly string[] FillHosts =
    {
        "signup.live.com", "login.live.com", "login.microsoftonline.com", "outlook.live.com"
    };

    private async Task TryAutoFillAsync(WebView2 wv, int token, bool allowRetry)
    {
        if (_fill == null) return;
        try
        {
            if (wv.CoreWebView2 == null) return;
            var host = new Uri(wv.Source.ToString()).Host.ToLowerInvariant();
            if (!FillHosts.Contains(host)) return;
            var data = new
            {
                email = _fill.Email ?? "",
                password = _fill.Password ?? "",
                first = _fill.FirstName ?? "",
                last = _fill.LastName ?? "",
                dob = _fill.Dob?.ToString("yyyy-MM-dd") ?? ""
            };
            var script = FillScript.Replace("__FILL_JSON__", JsonSerializer.Serialize(data));
            var raw = await wv.CoreWebView2.ExecuteScriptAsync(script);
            string? inner = null;
            try { inner = JsonSerializer.Deserialize<string>(raw); } catch { }
            if (inner != null)
            {
                try
                {
                    using var doc = JsonDocument.Parse(inner);
                    if (doc.RootElement.TryGetProperty("filled", out var filled)
                        && filled.ValueKind == JsonValueKind.Array && filled.GetArrayLength() > 0)
                    {
                        var names = string.Join(", ", filled.EnumerateArray().Select(e => e.GetString()));
                        FillStatusLabel.Text = "Auto-fill: filled " + names;
                    }
                }
                catch { }
            }
            if (allowRetry)
            {
                await Task.Delay(1500);
                if (token == _navToken && wv.CoreWebView2 != null)
                    await TryAutoFillAsync(wv, token, allowRetry: false);
            }
        }
        catch
        {
            // Auto-fill must never break the browser window.
        }
    }

    // Fills only the fields present (and empty) on the current step.
    // Uses the native value setter + input/change events so the page's
    // own framework notices the change. __FILL_JSON__ is replaced in C#
    // with the JSON-serialised fill data (a valid JS object literal).
    private const string FillScript = @"(function(){try{
var d=__FILL_JSON__;
var filled=[];
function vis(el){return el&&el.offsetParent!==null&&!el.disabled;}
function setVal(el,val){if(!vis(el)||!val)return false;if(el.value)return false;var p=el.tagName==='SELECT'?HTMLSelectElement.prototype:HTMLInputElement.prototype;var s=Object.getOwnPropertyDescriptor(p,'value').set;s.call(el,val);el.dispatchEvent(new Event('input',{bubbles:true}));el.dispatchEvent(new Event('change',{bubbles:true}));return true;}
function pick(a){for(var i=0;i<a.length;i++){var el=document.querySelector(a[i]);if(vis(el))return el;}return null;}
var em=pick(['input[name=""loginfmt""]','#MemberName','input[type=""email""]','#i0118']);
if(em&&em.type!=='password'&&setVal(em,d.email))filled.push('email');
var pw=pick(['input[type=""password""]']);
if(pw&&setVal(pw,d.password))filled.push('password');
var fn=pick(['#FirstName','input[name=""FirstName""]']);
if(fn&&setVal(fn,d.first))filled.push('first name');
var ln=pick(['#LastName','input[name=""LastName""]']);
if(ln&&setVal(ln,d.last))filled.push('last name');
if(d.dob){var pt=d.dob.split('-');var months=['','january','february','march','april','may','june','july','august','september','october','november','december'];
var mo=document.querySelector('#BirthMonth');
if(mo&&!mo.value){var mv=String(parseInt(pt[1],10));mo.value=mv;if(!mo.value){for(var k=0;k<mo.options.length;k++){if(mo.options[k].text.toLowerCase().indexOf(months[parseInt(pt[1],10)])===0){mo.value=mo.options[k].value;break;}}}mo.dispatchEvent(new Event('change',{bubbles:true}));filled.push('birth month');}
var dy=document.querySelector('#BirthDay');
if(dy&&!dy.value){dy.value=String(parseInt(pt[2],10));dy.dispatchEvent(new Event('change',{bubbles:true}));filled.push('birth day');}
var yr=document.querySelector('#BirthYear');
if(yr&&!yr.value){yr.value=pt[0];yr.dispatchEvent(new Event('change',{bubbles:true}));filled.push('birth year');}}
return JSON.stringify({filled:filled});
}catch(e){return JSON.stringify({error:String((e&&e.message)||e)});}})()";

    private void BackButton_Click(object s, RoutedEventArgs e) => CurrentWebView?.GoBack();
    private void ForwardButton_Click(object s, RoutedEventArgs e) => CurrentWebView?.GoForward();
    private void RefreshButton_Click(object s, RoutedEventArgs e) => CurrentWebView?.Reload();
    private void HomeButton_Click(object s, RoutedEventArgs e) => Navigate("https://outlook.live.com/mail/0/inbox");
    private void GoButton_Click(object s, RoutedEventArgs e) => Navigate(AddressBox.Text);
    private void NewTabButton_Click(object s, RoutedEventArgs e) => AddTab("https://outlook.live.com/mail/0/inbox");
    private void AddressBox_KeyDown(object s, System.Windows.Input.KeyEventArgs e) { if (e.Key == Key.Enter) Navigate(AddressBox.Text); }
}
