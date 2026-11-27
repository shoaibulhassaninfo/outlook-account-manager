using System;
using System.IO;

namespace OutlookAccountManager.Services;

// Plain-text startup timing log (diagnostics only). Every MainWindow
// startup step is timed; steps slower than 2 seconds are recorded here so
// a slow start on a cold machine can be told apart from a stuck app.
// Location: %LocalAppData%\OutlookAccountManager\startup.log (append-only).
// Contains only step names and durations — never secrets or user data.
public static class StartupLog
{
    private static readonly object _lock = new();
    private static string? _logPath;

    public static string LogPath
    {
        get
        {
            if (_logPath == null)
            {
                try
                {
                    var dir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "OutlookAccountManager");
                    Directory.CreateDirectory(dir);
                    _logPath = Path.Combine(dir, "startup.log");
                }
                catch
                {
                    // Last resort: temp folder is almost always writable.
                    _logPath = Path.Combine(Path.GetTempPath(), "OutlookAccountManager-startup.log");
                }
            }
            return _logPath;
        }
    }

    public static void Write(string stepName, TimeSpan elapsed)
    {
        try
        {
            lock (_lock)
            {
                File.AppendAllText(LogPath,
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {stepName}: {elapsed.TotalSeconds:F1}s\n");
            }
        }
        catch { /* timing diagnostics must never break startup */ }
    }
}
