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
    private readonly Action<string>? _onFailed;
    private readonly Action<string>? _log;
    private readonly ResolvedProxy? _proxy;
    private string? _downloadedPath;
    private DispatcherTimer? _countdown;
    private int _secondsLeft;
    private CancellationTokenSource? _downloadCts;
    private bool _laterHandled;
    private bool _launched;

    public UpdateWindow(UpdateInfo info, UpdateService updates, Action onLater, ResolvedProxy? proxy = null,
        Action<string>? onFailed = null, Action<string>? log = null)
    {
        _info = info;
        _updates = updates;
        _onLater = onLater;
        _onFailed = onFailed;
        _log = log;
        _proxy = proxy;
        InitializeComponent();
        BodyText.Text = L.T("Upd_BodyFmt", info.LatestVersion, AppVersion.Current);
        NotesText.Text = string.IsNullOrWhiteSpace(info.Notes) ? "" : info.Notes;
        // v0.10 (Task 2): no empty notes area when there are no notes.
        NotesScroll.Visibility = string.IsNullOrWhiteSpace(info.Notes) ? Visibility.Collapsed : Visibility.Visible;
        // v0.10 (Task 1): closing with X counts as "Baad Mein" — the
        // reminder is recorded, so the timer does not re-prompt the same
        // version again in this interval.
        Closed += (_, _) =>
        {
            if (_launched) return;
            try { _downloadCts?.Cancel(); } catch { }
            MarkLaterHandled();
        };
    }

    private void MarkLaterHandled()
    {
        if (_laterHandled) return;
        _laterHandled = true;
        try { _onLater(); } catch { }
    }

    private void SetStatus(string text)
    {
        StatusText.Text = text;
        StatusText.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SetCountdown(string text)
    {
        CountdownText.Text = text;
        CountdownText.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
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
            SetStatus(L.T("Upd_Downloading"));
            _downloadCts = new CancellationTokenSource();
            try
            {
                // v0.15 (Task 6) — THREADING: Progress<T> captures the UI
                // SynchronizationContext HERE (this click handler runs on
                // the UI thread), so its handler below always runs on the
                // UI thread even though DownloadUpdateAsync calls
                // progress.Report from a thread-pool thread (every await
                // in it is ConfigureAwait(false)). The bar / % / size /
                // speed touches are therefore safe — this was NOT the
                // crash. The crash was the log callback: DownloadUpdateAsync
                // also invokes log from that pool thread, and the delegate
                // below forwards to LogService.Log, which marshals its
                // ObservableCollection mutation to the Dispatcher (see
                // LogService.MarshalToUi). Do NOT replace this Progress<T>
                // with a raw Action<IProgress> callback — a raw callback
                // would run on the pool thread and touching DownloadBar
                // from it would crash the same way the logs did in v0.14.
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
                _downloadedPath = await _updates.DownloadUpdateAsync(_info, progress, _proxy?.Arg, _downloadCts.Token,
                    msg => _log?.Invoke(msg), _proxy?.User, _proxy?.Pass);
                DownloadBar.Value = 100;
                PercentText.Text = "100%";
                CancelBtn.Visibility = Visibility.Collapsed;
                DownloadPanel.Visibility = Visibility.Collapsed;
                SetStatus(L.T("Upd_Downloaded"));
                PrimaryBtn.Content = L.T("Upd_InstallNow");
                PrimaryBtn.IsEnabled = true;
                LaterBtn.IsEnabled = true;
                StartCountdown();
            }
            catch (OperationCanceledException)
            {
                ResetDownloadUi();
                SetStatus(L.T("Upd_Cancelled"));
            }
            catch (Exception ex)
            {
                ResetDownloadUi();
                // v0.15 (Task 6): this catch runs on the UI thread — the
                // await above has no ConfigureAwait, so it resumes on the
                // captured UI context even though the download itself ran
                // on a pool thread. SetStatus + _log are therefore safe
                // here (and _log is Dispatcher-marshalled inside
                // LogService anyway). That is also why the v0.14 Logs
                // entry ("Update: download failed for v0.14 —
                // NotSupportedException: ...") EXISTS at all: the crash
                // happened earlier, inside the download, on a
                // background-thread log call — this UI-thread log of the
                // failure is the messenger, not the crash site.
                // v0.12: belt-and-braces — the service already throws
                // sanitized messages, but NO exception text is shown or
                // logged here without stripping proxy credentials first
                // (a proxy URL with user:pass must never reach the popup).
                var safe = UpdateService.SanitizeProxyMessage(ex.Message);
                SetStatus(L.T("Upd_FailedFmt", safe));
                _log?.Invoke("Update: download failed for v" + _info.LatestVersion + " — " + ex.GetType().Name + ": " + safe);
                // v0.10 (Task 1): a failed version is not re-prompted
                // again in this session.
                try { _onFailed?.Invoke(_info.LatestVersion); } catch { }
            }
            return;
        }

        // Stage 2: install now (countdown also ends here).
        StopCountdown();
        _launched = true;
        UpdateService.LaunchInstallerAndExit(_downloadedPath, msg => _log?.Invoke(msg));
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
        SetCountdown(L.T("Upd_CountdownFmt", 10));
        _countdown = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _countdown.Tick += (_, _) =>
        {
            _secondsLeft--;
            if (_secondsLeft <= 0)
            {
                StopCountdown();
                if (_downloadedPath != null)
                {
                    _launched = true;
                    UpdateService.LaunchInstallerAndExit(_downloadedPath, msg => _log?.Invoke(msg));
                }
            }
            else SetCountdown(L.T("Upd_CountdownFmt", _secondsLeft));
        };
        _countdown.Start();
    }

    private void StopCountdown()
    {
        _countdown?.Stop();
        _countdown = null;
        SetCountdown("");
    }

    private void LaterBtn_Click(object s, RoutedEventArgs e)
    {
        StopCountdown();
        try { _downloadCts?.Cancel(); } catch { }
        MarkLaterHandled();
        Close();
    }
}
