using System;
using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using OutlookAccountManager.Models;

namespace OutlookAccountManager.Services;

// Logs events. NEVER logs passwords, OTPs, recovery codes or tokens:
// every message is scrubbed before it is stored or shown.
public sealed class LogService
{
    private static readonly Regex SecretPattern = new(
        @"(?i)(password\s*[:=]\s*)\S+|(otp\s*[:=]\s*)\S+|(code\s*[:=]\s*)\d{4,8}|(token\s*[:=]\s*)\S+|(recovery\s*code\s*[:=]\s*)\S+",
        RegexOptions.Compiled);
    private readonly DatabaseService _db;
    public ObservableCollection<LogEntry> Entries { get; } = new();

    public LogService(DatabaseService db) { _db = db; }

    public static string Scrub(string message)
    {
        if (string.IsNullOrEmpty(message)) return message ?? "";
        var s = SecretPattern.Replace(message, m =>
            m.Groups[1].Success ? m.Groups[1].Value + "[hidden]" :
            m.Groups[2].Success ? m.Groups[2].Value + "[hidden]" :
            m.Groups[3].Success ? m.Groups[3].Value + "[hidden]" :
            m.Groups[4].Success ? m.Groups[4].Value + "[hidden]" :
            m.Groups[5].Success ? m.Groups[5].Value + "[hidden]" : "[hidden]");
        return s;
    }

    public void Log(string category, string message)
    {
        var entry = new LogEntry { Time = DateTime.Now, Category = category, Message = Scrub(message) };
        Entries.Add(entry);
        try { _db.InsertLog(entry); } catch { /* logging must never crash the app */ }
    }

    public void LoadRecent(int days = 30)
    {
        Entries.Clear();
        // DB down (or not initialised yet): show an empty log list instead
        // of crashing the window that is trying to open.
        try { foreach (var e in _db.GetLogs(days)) Entries.Add(e); }
        catch { /* empty list is the degraded state */ }
    }
}
