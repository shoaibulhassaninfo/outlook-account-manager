using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using OutlookAccountManager.Services;

namespace OutlookAccountManager.Views;

/// <summary>
/// Roman Urdu update prompt. "Baad Mein" never forces anything — the app
/// reminds again after the configured interval or on next startup.
/// </summary>
public partial class UpdateWindow : Window
{
    private readonly UpdateInfo _info;
    private readonly UpdateService _updates;
    private readonly Action _onLater;
    private string? _downloadedPath;
    private DispatcherTimer? _countdown;
    private int _secondsLeft;

    public UpdateWindow(UpdateInfo info, UpdateService updates, Action onLater)
    {
        _info = info;
        _updates = updates;
        _onLater = onLater;
        InitializeComponent();
        BodyText.Text = "Outlook Account Manager ka naya version v" + info.LatestVersion +
            " aa gaya hai (aap ke paas v" + AppVersion.Current + " hai). Update kar lein?";
        NotesText.Text = string.IsNullOrWhiteSpace(info.Notes) ? "" : info.Notes;
    }

    private async void PrimaryBtn_Click(object s, RoutedEventArgs e)
    {
        if (_downloadedPath == null)
        {
            // Stage 1: download the installer.
            PrimaryBtn.IsEnabled = false;
            LaterBtn.IsEnabled = false;
            DownloadBar.Visibility = Visibility.Visible;
            StatusText.Text = "Download ho raha hai...";
            try
            {
                var progress = new Progress<int>(p => DownloadBar.Value = p);
                _downloadedPath = await _updates.DownloadUpdateAsync(_info, progress);
                DownloadBar.Value = 100;
                StatusText.Text = "Download ho gaya. Install karne ke liye app band hogi aur installer khul jayega.";
                PrimaryBtn.Content = "Abhi Install Karo";
                PrimaryBtn.IsEnabled = true;
                LaterBtn.IsEnabled = true;
                StartCountdown();
            }
            catch (Exception ex)
            {
                StatusText.Text = "Update nahi ho saka: " + ex.Message;
                PrimaryBtn.IsEnabled = true;
                LaterBtn.IsEnabled = true;
            }
            return;
        }

        // Stage 2: install now (countdown also ends here).
        StopCountdown();
        UpdateService.LaunchInstallerAndExit(_downloadedPath);
    }

    private void StartCountdown()
    {
        _secondsLeft = 10;
        CountdownText.Text = "Installer 10 second mein khud khul jayega. Rokna ho to 'Baad Mein' dabayen.";
        _countdown = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _countdown.Tick += (_, _) =>
        {
            _secondsLeft--;
            if (_secondsLeft <= 0)
            {
                StopCountdown();
                if (_downloadedPath != null) UpdateService.LaunchInstallerAndExit(_downloadedPath);
            }
            else CountdownText.Text = "Installer " + _secondsLeft + " second mein khud khul jayega. Rokna ho to 'Baad Mein' dabayen.";
        };
        _countdown.Start();
    }

    private void StopCountdown()
    {
        _countdown?.Stop();
        _countdown = null;
        CountdownText.Text = "";
    }

    private void LaterBtn_Click(object s, RoutedEventArgs e)
    {
        StopCountdown();
        _onLater();
        Close();
    }
}
