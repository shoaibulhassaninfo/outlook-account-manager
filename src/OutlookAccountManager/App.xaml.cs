using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using OutlookAccountManager.Services;

namespace OutlookAccountManager;

// Crash reporting: the old handler showed only Exception.Message, which for
// a TargetInvocationException is generic ("Exception has been thrown by the
// target of an invocation.") while the real cause hides in InnerException.
// Now the dialog shows the FULL chain (type + message + inner exceptions +
// stack trace) and the same detail is appended to %LocalAppData%\
// OutlookAccountManager\crash.log — so the cause survives even when the
// SQLite log database itself is the thing that failed.
public partial class App : System.Windows.Application
{
    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        // Single instance (v0.10): a second launch only brings the
        // running window forward, never opens a second window. The
        // second instance signals through the pipe and exits BEFORE
        // any window is created — no flash, no popup.
        if (!SingleInstanceService.TryAcquire())
        {
            SingleInstanceService.SignalExistingInstance();
            Shutdown();
            return;
        }
        SingleInstanceService.ActivateRequested += () => SingleInstanceService.ActivateMainWindow();
        SingleInstanceService.StartPipeServer();
        Exit += (_, _) => SingleInstanceService.Release();
        // Language (v0.04): apply the saved language before the main window
        // shows. Falls back to English if the setting or dictionary is missing.
        // Appearance (v0.18 Item 8): apply the saved theme + fonts the same
        // way, before the main window shows, so the first paint is already
        // themed (resource replacement + DynamicResource fonts need no restart).
        try
        {
            var settings = new SettingsService();
            LanguageService.Apply(LanguageService.CodeForDisplay(settings.Current.Language));
            ThemeService.Apply(settings.Current.Theme);
            FontService.Apply(settings.Current.FontFamily, settings.Current.FontSize);
        }
        catch { LanguageService.Apply("en"); }
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
                ReportCrash("Unhandled exception (non-UI thread)", ex);
        };
        DispatcherUnhandledException += (_, args) =>
        {
            // ReportCrash shows the dialog and then exits the process
            // (non-zero) — marking the event handled would leave a
            // half-dead app running with no window. But when the SAME
            // layout exception re-fires (v0.05: every measure pass threw
            // again while the first dialog was still open), the dialog
            // must NOT open a second time — ReportCrash returns false
            // then, and we swallow the repeat so the first dialog's
            // exit is the single termination path.
            bool shown = ReportCrash("Unhandled exception (UI thread)", args.Exception);
            if (!shown) args.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            CrashLog.Write("Unobserved task exception", args.Exception);
            args.SetObserved();
        };
        base.OnStartup(e);
    }

    // Crash dialog guard (v0.06): the dialog is shown ONCE per run.
    // A layout exception re-fires on every measure pass while the first
    // dialog is still open (v0.05: dozens of stacked dialogs, then the
    // app closed). Repeats are only appended to crash.log — no second
    // dialog. Returns true when the dialog was shown, false when the
    // guard swallowed a repeat.
    private static int _crashDialogShown;
    private static bool ReportCrash(string context, Exception ex)
    {
        CrashLog.Write(context, ex);
        if (Interlocked.Exchange(ref _crashDialogShown, 1) == 1) return false;
        var details = CrashLog.FormatChain(ex);
        if (details.Length > 2000)
            details = details.Substring(0, 2000) + "\n" + L.T("Crash_Truncated");
        DialogService.Show(L.T("Crash_BodyFmt", details, CrashLog.LogPath), L.T("Crash_Title"), MessageBoxButton.OK, MessageBoxImage.Error);
        // The process must NOT stay alive behind the dialog: on CI the
        // dialog is never dismissed, so a crashed app looked like a healthy
        // running one and the smoke test passed it. A crash is a crash —
        // exit non-zero once the user has seen the dialog.
        Environment.Exit(1);
        return true; // unreachable — Exit terminates the process
    }
}
