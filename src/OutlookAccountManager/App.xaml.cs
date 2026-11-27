using System;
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
        // Language (v0.04): apply the saved language before the main window
        // shows. Falls back to English if the setting or dictionary is missing.
        try
        {
            var settings = new SettingsService();
            LanguageService.Apply(LanguageService.CodeForDisplay(settings.Current.Language));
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
            // half-dead app running with no window.
            ReportCrash("Unhandled exception (UI thread)", args.Exception);
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            CrashLog.Write("Unobserved task exception", args.Exception);
            args.SetObserved();
        };
        base.OnStartup(e);
    }

    private static void ReportCrash(string context, Exception ex)
    {
        CrashLog.Write(context, ex);
        var details = CrashLog.FormatChain(ex);
        if (details.Length > 2000)
            details = details.Substring(0, 2000) + "\n" + L.T("Crash_Truncated");
        System.Windows.MessageBox.Show(
            L.T("Crash_BodyFmt", details, CrashLog.LogPath),
            L.T("Crash_Title"), MessageBoxButton.OK, MessageBoxImage.Error);
        // The process must NOT stay alive behind the dialog: on CI the
        // dialog is never dismissed, so a crashed app looked like a healthy
        // running one and the smoke test passed it. A crash is a crash —
        // exit non-zero once the user has seen the dialog.
        Environment.Exit(1);
    }
}
