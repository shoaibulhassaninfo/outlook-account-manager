using System;
using System.Windows;
using System.Windows.Threading;

namespace OutlookAccountManager.Views;

/// <summary>
/// Small non-modal toast (v0.10) for success/info confirmations — the
/// "saved" popups. Auto-dismisses after 3.5 s; click the ✕ (or the toast)
/// to dismiss sooner. Positioned by DialogService (bottom-right, stacked).
/// </summary>
public partial class AppToast : Window
{
    private readonly DispatcherTimer _timer;

    public AppToast(string message, string? title = null)
    {
        InitializeComponent();
        ToastMessage.Text = message;
        if (!string.IsNullOrWhiteSpace(title))
        {
            ToastTitle.Text = title;
            ToastTitle.Visibility = Visibility.Visible;
        }
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.5) };
        _timer.Tick += (_, _) => Close();
        _timer.Start();
        MouseLeftButtonUp += (_, _) => Close();
    }

    private void CloseText_MouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e) => Close();

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        base.OnClosed(e);
    }
}
