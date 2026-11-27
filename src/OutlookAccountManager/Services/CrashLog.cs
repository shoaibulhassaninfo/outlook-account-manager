using System;
using System.IO;
using System.Text;

namespace OutlookAccountManager.Services;

// Plain-text crash log. Written BEFORE any database is touched, so a crash
// during DB init (or before it) still leaves evidence on disk.
// Location: %LocalAppData%\OutlookAccountManager\crash.log (append-only).
// Never contains passwords, OTPs, recovery codes or tokens: every line is
// scrubbed with LogService.Scrub before it is written.
public static class CrashLog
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
                    var dir = System.IO.Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "OutlookAccountManager");
                    Directory.CreateDirectory(dir);
                    _logPath = System.IO.Path.Combine(dir, "crash.log");
                }
                catch
                {
                    // Last resort: temp folder is almost always writable.
                    _logPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "OutlookAccountManager-crash.log");
                }
            }
            return _logPath;
        }
    }

    public static void Write(string context, Exception ex)
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {context}");
            AppendChain(sb, ex);
            sb.AppendLine("---");
            lock (_lock) { File.AppendAllText(LogPath, LogService.Scrub(sb.ToString())); }
        }
        catch { /* crash logging must never crash the app */ }
    }

    public static void WriteMessage(string context, string message)
    {
        try
        {
            lock (_lock) { File.AppendAllText(LogPath, LogService.Scrub($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {context}: {message}\n---\n")); }
        }
        catch { /* crash logging must never crash the app */ }
    }

    // Full chain: type + message for the exception and every InnerException,
    // plus each stack trace (first 2000 chars). A TargetInvocationException's
    // own message is generic — the real cause lives in its InnerException.
    public static string FormatChain(Exception ex)
    {
        var sb = new StringBuilder();
        AppendChain(sb, ex);
        return sb.ToString();
    }

    private static void AppendChain(StringBuilder sb, Exception? ex)
    {
        var depth = 0;
        while (ex != null && depth < 8)
        {
            sb.AppendLine($"[{depth}] {ex.GetType().FullName}: {ex.Message}");
            if (!string.IsNullOrEmpty(ex.StackTrace))
            {
                var trace = ex.StackTrace;
                if (trace.Length > 2000) trace = trace.Substring(0, 2000) + "\n... (stack trace truncated, full trace in crash.log)";
                sb.AppendLine(trace);
            }
            ex = ex.InnerException;
            depth++;
        }
    }
}
