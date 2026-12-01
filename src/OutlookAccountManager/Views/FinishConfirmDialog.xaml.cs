using System;
using System.Windows;
using System.Windows.Threading;
using OutlookAccountManager.Services;

namespace OutlookAccountManager.Views;

/// <summary>
/// v0.41 (Item F): the finish confirm dialog — replaces the silent
/// auto-close. The 2FA wizard is done and Outlook is open for the
/// user to verify; this dialog asks whether the browser should close.
/// A 15-second countdown ticks down; on expiry (or X, or Stay) the
/// dialog closes and the browser STAYS OPEN — only the Close button
/// closes it. Owner is the MainWindow + Topmost (DialogService), the
/// same freeze-proof placement as every other dialog (v0.40 Item 8).
/// </summary>
public partial class FinishConfirmDialog : Window
{
    public bool CloseChosen { get; private set; }

    private readonly DispatcherTimer _timer;
    private int _secondsLeft = 15;

    public FinishConfirmDialog(string email)
    {
        InitializeComponent();
        TitleText.Text = L.T("Finish_Title");
        MessageText.Text = L.T("Finish_MessageFmt", email);
        CloseBtn.Content = L.T("Finish_Close");
        StayBtn.Content = L.T("Finish_Stay");
        UpdateCountdown();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) =>
        {
            _secondsLeft--;
            if (_secondsLeft <= 0)
            {
                _timer.Stop();
                CloseChosen = false;
                Close();
                return;
            }
            UpdateCountdown();
        };
        _timer.Start();
    }

    private void UpdateCountdown() =>
        CountdownText.Text = L.T("Finish_CountdownFmt", _secondsLeft);

    private void CloseBtn_Click(object sender, RoutedEventArgs e)
    {
        _timer.Stop();
        CloseChosen = true;
        Close();
    }

    private void StayBtn_Click(object sender, RoutedEventArgs e)
    {
        _timer.Stop();
        CloseChosen = false;
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        base.OnClosed(e);
    }
}
