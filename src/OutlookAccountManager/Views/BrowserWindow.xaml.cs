using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Wpf;
using OutlookAccountManager.Models;

namespace OutlookAccountManager.Views;

// Real built-in browser (WebView2). Each window gets its own user-data
// folder per account, so sessions stay isolated per account.
public partial class BrowserWindow : Window
{
    private readonly Account _account;
    private readonly string _profileDir;
    private WebView2? CurrentWebView => (Tabs.SelectedItem as TabItem)?.Content as WebView2;

    public BrowserWindow(Account account, string profileDir, string startUrl)
    {
        InitializeComponent();
        _account = account; _profileDir = profileDir;
        AccountLabel.Text = $"Built-in browser - {_account.Email}  |  Profile: {_account.BrowserProfile}";
        Title = $"Outlook - {_account.Email}";
        AddTab(startUrl);
    }

    private async void AddTab(string url)
    {
        var wv = new WebView2();
        var tab = new TabItem { Header = "Outlook", Content = wv };
        Tabs.Items.Add(tab); Tabs.SelectedItem = tab;
        var env = await Microsoft.Web.WebView2.Core.CoreWebView2Environment.CreateAsync(null, _profileDir);
        await wv.EnsureCoreWebView2Async(env);
        wv.CoreWebView2.NavigationStarting += (_, _) => { LoadingBar.Visibility = Visibility.Visible; StatusLabel.Text = "Loading..."; };
        wv.CoreWebView2.NavigationCompleted += (_, _) =>
        {
            LoadingBar.Visibility = Visibility.Collapsed; StatusLabel.Text = "Ready";
            AddressBox.Text = wv.Source.ToString();
            tab.Header = string.IsNullOrWhiteSpace(wv.CoreWebView2.DocumentTitle) ? "Outlook" : wv.CoreWebView2.DocumentTitle;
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

    private void BackButton_Click(object s, RoutedEventArgs e) => CurrentWebView?.GoBack();
    private void ForwardButton_Click(object s, RoutedEventArgs e) => CurrentWebView?.GoForward();
    private void RefreshButton_Click(object s, RoutedEventArgs e) => CurrentWebView?.Reload();
    private void HomeButton_Click(object s, RoutedEventArgs e) => Navigate("https://outlook.live.com/mail/0/inbox");
    private void GoButton_Click(object s, RoutedEventArgs e) => Navigate(AddressBox.Text);
    private void NewTabButton_Click(object s, RoutedEventArgs e) => AddTab("https://outlook.live.com/mail/0/inbox");
    private void AddressBox_KeyDown(object s, System.Windows.Input.KeyEventArgs e) { if (e.Key == Key.Enter) Navigate(AddressBox.Text); }
}
