using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using OutlookAccountManager.Services;

namespace OutlookAccountManager.Views;

/// <summary>
/// Roman Urdu update prompt. "Baad Mein" never forces anything — the app
/// reminds again after the configured interval or on next startup.
/// Download progress lives inside this same window (big bar, %, MB down /
/// total, speed + ETA, Cancel) — no separate plain popup.
/// </summary>
public partial class UpdateWindow : Window
{
    private readonly UpdateInfo _info;
    private readonly UpdateService _updates;
    private readonly Action _onLater;
    private readonly string? _proxyArg;
    private string? _downloadedPath;
    private DispatcherTimer? _countdown;
    private int _secondsLeft;
    private CancellationTokenSource? _downloadCts;

    public UpdateWindow(UpdateInfo info, UpdateService updates, Action onLater, string? proxyArg = null)
    {
        _info = info;
        _updates = updates;
        _onLater = onLater;
        _proxyArg = proxyArg;
        InitializeComponent();
        BodyText.Text = L.T("Upd_BodyFmt", info.LatestVersion, AppVersion.Current);
        NotesText.Text = string.IsNullOrWhiteSpace(info.Notes) ? "" : info.Notes;
    }

    private async void PrimaryBtn_Click(object s, RoutedEventArgs e)
    {
        if (_downloadedPath == null)
        {
            // Stage 1: download the installer (in this same window).
            PrimaryBtn.IsEnabled = false;
            LaterBtn.IsEnabled = false;
            CancelBtn.Visibility = Visibility.Visible;
            DownloadPanel.Visibility = Visibility.Visible;
            DownloadBar.Value = 0;
            PercentText.Text = "0%";
            SizeText.Text = L.T("Upd_DownloadedFmt", FormatSize(0), "?");
            SpeedText.Text = "";
            StatusText.Text = L.T("Upd_Downloading");
            _downloadCts = new CancellationTokenSource();
            try
            {
                var progress = new Progress<DownloadProgress>(p =>
                {
                    DownloadBar.Value = p.Percent;
                    PercentText.Text = p.Percent + "%";
                    SizeText.Text = L.T("Upd_DownloadedFmt", FormatSize(p.BytesRead),
                        p.TotalBytes.HasValue ? FormatSize(p.TotalBytes.Value) : "?");
                    SpeedText.Text = p.SpeedBytesPerSec > 0
                        ? (p.Eta.HasValue
                            ? L.T("Upd_SpeedEtaFmt", FormatSpeed(p.SpeedBytesPerSec), FormatEta(p.Eta.Value))
                            : FormatSpeed(p.SpeedBytesPerSec))
                        : "";
                });
                _downloadedPath = await _updates.DownloadUpdateAsync(_info, progress, _proxyArg, _downloadCts.Token);
                DownloadBar.Value = 100;
                PercentText.Text = "100%";
                CancelBtn.Visibility = Visibility.Collapsed;
                DownloadPanel.Visibility = Visibility.Collapsed;
                StatusText.Text = L.T("Upd_Downloaded");
                PrimaryBtn.Content = L.T("Upd_InstallNow");
                PrimaryBtn.IsEnabled = true;
                LaterBtn.IsEnabled = true;
                StartCountdown();
            }
            catch (OperationCanceledException)
            {
                ResetDownloadUi();
                StatusText.Text = L.T("Upd_Cancelled");
            }
            catch (Exception ex)
            {
                ResetDownloadUi();
                StatusText.Text = L.T("Upd_FailedFmt", ex.Message);
            }
            return;
        }

        // Stage 2: install now (countdown also ends here).
        StopCountdown();
        UpdateService.LaunchInstallerAndExit(_downloadedPath);
    }

    private void ResetDownloadUi()
    {
        _downloadCts?.Dispose();
        _downloadCts = null;
        CancelBtn.Visibility = Visibility.Collapsed;
        DownloadPanel.Visibility = Visibility.Collapsed;
        PrimaryBtn.IsEnabled = true;
        LaterBtn.IsEnabled = true;
    }

    private void CancelBtn_Click(object s, RoutedEventArgs e)
    {
        try { _downloadCts?.Cancel(); } catch { }
    }

    private static string FormatSize(long bytes)
    {
        if (bytes >= 1024 * 1024)
            return (bytes / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        if (bytes >= 1024)
            return (bytes / 1024.0).ToString("0", CultureInfo.InvariantCulture) + " KB";
        return bytes + " B";
    }

    private static string FormatSpeed(double bytesPerSec)
    {
        if (bytesPerSec >= 1024 * 1024)
            return (bytesPerSec / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB/s";
        if (bytesPerSec >= 1024)
            return (bytesPerSec / 1024.0).ToString("0", CultureInfo.InvariantCulture) + " KB/s";
        return ((long)bytesPerSec) + " B/s";
    }

    private static string FormatEta(TimeSpan eta)
    {
        if (eta.TotalHours >= 1)
            return ((int)eta.TotalHours) + ":" + eta.Minutes.ToString("00", CultureInfo.InvariantCulture);
        return eta.Minutes.ToString("00", CultureInfo.InvariantCulture) + ":" + eta.Seconds.ToString("00", CultureInfo.InvariantCulture);
    }

    private void StartCountdown()
    {
        _secondsLeft = 10;
        CountdownText.Text = L.T("Upd_CountdownFmt", 10);
        _countdown = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _countdown.Tick += (_, _) =>
        {
            _secondsLeft--;
            if (_secondsLeft <= 0)
            {
                StopCountdown();
                if (_downloadedPath != null) UpdateService.LaunchInstallerAndExit(_downloadedPath);
            }
            else CountdownText.Text = L.T("Upd_CountdownFmt", _secondsLeft);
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
        try { _downloadCts?.Cancel(); } catch { }
        _onLater();
        Close();
    }
}
