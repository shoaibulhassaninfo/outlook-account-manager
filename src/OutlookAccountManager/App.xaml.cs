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
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
                ReportCrash("Unhandled exception (non-UI thread)", ex);
        };
        DispatcherUnhandledException += (_, args) =>
        {
            ReportCrash("Unhandled exception (UI thread)", args.Exception);
            // Dialog shown + crash.log written; keep the app alive when a
            // window is already open, so one bad event does not kill it.
            args.Handled = true;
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
            details = details.Substring(0, 2000) + "\n... (poori detail crash.log me hai)";
        System.Windows.MessageBox.Show(
            "App me ek ghalti aa gayi hai:\n\n" + details +
            "\n\nPoori detail is file me likh di gayi hai:\n" + CrashLog.LogPath +
            "\nAgar ye dobara ho to ye file bhej dein, is se asal wajah pata chalegi.",
            "Outlook Account Manager — Error", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
