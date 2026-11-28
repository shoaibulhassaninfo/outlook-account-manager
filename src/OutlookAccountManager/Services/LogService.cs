using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Threading;
using OutlookAccountManager.Models;

namespace OutlookAccountManager.Services;

// Logs events. NEVER logs passwords, OTPs, recovery codes or tokens:
// every message is scrubbed before it is stored or shown.
//
// v0.15 (Task 6) — THREADING: Entries is an ObservableCollection bound
// to the UI (MainWindow binds LogsList + DashLogsList ItemsSource to it),
// so it may ONLY be mutated on the Dispatcher (UI) thread. WPF throws
// NotSupportedException ("This type of CollectionView does not support
// changes to its SourceCollection from a thread different from the
// Dispatcher thread") the moment a background thread Adds to it.
//
// That is exactly what the v0.14 updater crash was: UpdateService.
// DownloadUpdateAsync awaits everything with ConfigureAwait(false), so
// after the first await its continuations run on a thread-pool thread —
// and its log callbacks (log?.Invoke("Update: download writing to ..."),
// "Update: download complete ...", the proxy-fallback line, the hash
// lines) run on that pool thread. The MainWindow log delegate forwards
// them to LogService.Log, which did a bare Entries.Add — boom, mid
// download, and the download died with NotSupportedException. The
// failure line the user then saw in Logs ("Update: download failed for
// v0.14 — NotSupportedException: ...") was only the messenger: it was
// logged from UpdateWindow's catch, which runs on the UI thread (the
// await there has no ConfigureAwait), so THAT Add succeeded — the
// crash itself had already happened inside the download, on the first
// background-thread log call.
//
// Fix (single choke point, so no caller can get it wrong again): the
// Dispatcher is captured once in the constructor (LogService is built
// on the UI thread in MainWindow) and EVERY Entries mutation goes
// through MarshalToUi. On the UI thread it runs inline (same behaviour
// and ordering as before); from any other thread it is queued with
// BeginInvoke (async — never blocks the calling thread, so a download
// thread can never deadlock against a UI thread that is waiting on it).
// The SQLite write stays on the CALLING thread (InsertLog opens its own
// connection per call) — only the UI-bound collection is marshalled.
// With no Application yet (unit-test / non-WPF use) the dispatcher is
// null and Log falls back to a direct Add — nothing is bound then, so
// that is safe. Logging must never crash the app: a marshal failure
// (e.g. shutdown) is swallowed after a best-effort direct Add.
public sealed class LogService
{
    private static readonly Regex SecretPattern = new(
        @"(?i)(password\s*[:=]\s*)\S+|(otp\s*[:=]\s*)\S+|(code\s*[:=]\s*)\d{4,8}|(token\s*[:=]\s*)\S+|(recovery\s*code\s*[:=]\s*)\S+",
        RegexOptions.Compiled);
    private readonly DatabaseService _db;
    private readonly Dispatcher? _dispatcher;
    public ObservableCollection<LogEntry> Entries { get; } = new();

    public LogService(DatabaseService db)
    {
        _db = db;
        // Captured on the constructing (UI) thread. Application.Current
        // is set by then — MainWindow builds LogService in its ctor.
        // Deliberately NOT Dispatcher.CurrentDispatcher: on a background
        // thread that would CREATE a dispatcher that never pumps.
        _dispatcher = Application.Current?.Dispatcher;
    }

    /// <summary>
    /// Runs <paramref name="action"/> on the UI thread. Inline when
    /// already there; queued (BeginInvoke, never blocking) otherwise.
    /// Safe to call from ANY thread, including thread-pool threads
    /// inside UpdateService.DownloadUpdateAsync.
    /// </summary>
    private void MarshalToUi(Action action)
    {
        if (_dispatcher == null || _dispatcher.CheckAccess())
        {
            action();
            return;
        }
        try
        {
            _dispatcher.BeginInvoke(action);
        }
        catch
        {
            // Dispatcher shutting down (or gone): best effort — try the
            // direct mutation once, and never let logging crash the app.
            try { action(); } catch { /* logging must never crash the app */ }
        }
    }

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

    // v0.16 (Task 2): the level is decided HERE, once, from the EXACT
    // category — never by substring matching on the category text.
    // The old derivation ("Started" contains... -> Success) painted
    // plain progress green. Only the categories below are verdicts;
    // everything else is Info, including every "... Started" line.
    public static LogLevel ClassifyLevel(string category) => category switch
    {
        "Error Occurred" or "Login Failed" or "Account Creation Blocked" => LogLevel.Error,
        "Login Successful" or "Account Creation Completed" or "Export Completed" => LogLevel.Success,
        "Verification Required" => LogLevel.Warning,
        _ => LogLevel.Info
    };

    public void Log(string category, string message)
    {
        var entry = new LogEntry { Time = DateTime.Now, Category = category, Message = Scrub(message), LevelValue = ClassifyLevel(category) };
        // v0.15 (Task 6): the ONLY Entries mutation in Log — marshalled
        // to the UI thread. Background callers (updater download /
        // proxy fallback / hash lines, all on a thread-pool thread after
        // ConfigureAwait(false)) used to crash here with
        // NotSupportedException.
        MarshalToUi(() => Entries.Add(entry));
        try { _db.InsertLog(entry); } catch { /* logging must never crash the app */ }
    }

    public void LoadRecent(int days = 30)
    {
        // DB read stays on the calling thread; the Clear + re-fill is
        // ONE marshalled action, so the list is never half-empty on
        // screen and a background caller cannot touch the collection.
        List<LogEntry> rows;
        try { rows = _db.GetLogs(days); }
        catch { rows = new List<LogEntry>(); /* empty list is the degraded state */ }
        MarshalToUi(() =>
        {
            Entries.Clear();
            // DB down (or not initialised yet): show an empty log list
            // instead of crashing the window that is trying to open.
            foreach (var e in rows) Entries.Add(e);
        });
    }
}
