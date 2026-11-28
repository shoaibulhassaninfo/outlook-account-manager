// CDP fill driver (v0.14, Task 2; v0.15 Tasks 8-9) — the extension-free route for
// external browsers.
//
// The app launches an installed Edge / Chrome / Firefox with a remote
// debugging port, attaches to it over the Chrome DevTools Protocol
// (HTTP /json discovery + WebSocket), and drives the SAME shared fill
// engine (extension/fill-engine.js) with the SAME per-tick driver as
// the built-in BrowserWindow — only the transport differs (CDP
// Runtime.evaluate instead of WebView2 ExecuteScriptAsync). No engine
// is rewritten here; no NuGet package is used (System.Net.Http +
// System.Net.WebSockets only).
//
// BOUNDARIES (standing):
// - NO fingerprint spoofing / randomization, NO user-agent override,
//   NO Emulation.* CDP domain, NO canvas/WebGL tricks. The browser
//   runs exactly as installed; only Page + Runtime are used.
// - Pause ONLY at CAPTCHA / phone / OTP (watch mode: the tick keeps
//   running and resumes by itself when the challenge is gone).
//   Nothing here automates a challenge.
// - HONEST LIMITS:
//   (a) Chrome/Edge show a "controlled by automated software"
//       infobar while a CDP client is attached. That is expected —
//       it is NOT hidden or suppressed.
//   (b) Firefox CDP support is partial: Page + Runtime (what this
//       driver uses) work in recent Firefox, but some domains are
//       missing and the /json endpoint may not answer at all — in
//       that case LaunchAsync retries once with a fresh port and
//       then fails with a clear message, and the caller
//       (MainWindow.OpenAccountAsync) falls back to the Extension
//       method for Firefox automatically (v0.15, Task 8). CDP is
//       never blocked in the UI for Firefox — the fix is tried
//       first, the fallback is the second line.
//   (c) A proxy can only be applied to Chromium here
//       (--proxy-server). Firefox has no such launch flag — same
//       documented limit as BrowserService.OpenAccount.
//   (d) v0.15 (Task 8) root cause, live-tested 2026-11-28 12:01 EST:
//       Firefox + CDP failed with "The browser closed before its
//       debugging port answered" while Edge + CDP worked. Cause:
//       the 0.14 launch had NO -no-remote, so a running Firefox
//       swallowed the launch via remoting (the new process handed
//       over and exited — the debugging port never opened). Fix:
//       Firefox now launches with -no-remote (always its own
//       instance on its own profile + port), a 60 s discovery
//       budget, and a 250 ms poll. See LaunchAsync.
//   (e) v0.15 (Task 9): two browsers at once — CORRECTION 12:11 EST:
//       BOTH were Edge, not Firefox (the "second browser was
//       Firefox" hypothesis is dropped). Root causes, checked in
//       code: (1) PORT: GetFreePort() released the port the moment
//       it was picked, so two near-simultaneous launches could
//       receive the SAME port and the second browser's debugging
//       server could not bind. Fixed: ports are reserved
//       in-process for the session's lifetime and allocate +
//       Process.Start run under one static lock. (2) PROFILE (most
//       likely): Chromium's single-instance lock is per
//       user-data-dir — a second launch against a dir another
//       process holds is silently absorbed (the new
//       --remote-debugging-port is ignored, a tab opens in the
//       existing process, the port never binds). Two CDP windows
//       for the same account would share ProfileDirFor(account) —
//       and windows never auto-close, so a create window left open
//       still holds its profile. Fixed: every CDP window reserves
//       its own profile dir (the requested one when free, else
//       "<dir>-2", "-3", ...). (3) HANDOFF: Edge sometimes exits
//       its spawned launcher (code 0) while a relaunched browser
//       takes over the same arguments + port — discovery now gives
//       the endpoint a 5 s grace window after the process exits
//       instead of failing at once. A still-running browser whose
//       endpoint never answers is killed and retried once with a
//       fresh port.
// - The extension path is untouched: this service never writes
//   pending-fill.json and never touches the native host. Settings >
//   Browser > "External browser fill method" picks Extension
//   (default) or CDP; the built-in browser ignores the setting.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OutlookAccountManager.Models;
using OutlookAccountManager.Views;

namespace OutlookAccountManager.Services;

public sealed class CdpBrowserService
{
    // Values of AppSettings.ExternalFillMethod.
    public const string FillMethodExtension = "Extension";
    public const string FillMethodCdp = "CDP";

    // Microsoft hosts only — never inject into any other page
    // (same list as BrowserWindow.FillHosts).
    private static readonly string[] FillHosts =
    {
        "signup.live.com", "login.live.com", "login.microsoftonline.com", "outlook.live.com"
    };

    // How long to wait for the browser's /json endpoint to answer
    // (v0.15, Task 8): Firefox gets 60 s — cold start on a fresh
    // profile is slower than Chromium's 30 s. Poll every 250 ms
    // (was 500 ms) so a fast answer attaches at once.
    private static readonly TimeSpan ChromiumDiscoveryTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan FirefoxDiscoveryTimeout = TimeSpan.FromSeconds(60);
    private const int DiscoveryPollMs = 250;

    // Grace window after the spawned process exits (v0.15, Task 9):
    // Edge/Chrome sometimes hand off on startup — the launcher
    // exits (code 0) while a relaunched browser takes over the same
    // arguments + debugging port. Discovery waits this long for the
    // endpoint to answer before declaring the browser really gone.
    private static readonly TimeSpan LauncherHandoffGrace = TimeSpan.FromSeconds(5);

    // Max CDP launch attempts per window (v0.15, Task 9): one retry
    // when the browser is up but its endpoint never answered. An
    // early process exit is NOT retried (a profile-in-use / crash
    // exit would fail the same way again).
    private const int MaxLaunchAttempts = 2;

    // Ports handed out to CDP windows, held for the session's
    // lifetime (v0.15, Task 9). GetFreePort() used to release the
    // port the moment it was picked, so two near-simultaneous
    // launches could receive the SAME port (the OS re-issues a
    // just-freed ephemeral port) and the second browser's
    // debugging server could not bind. The set + LaunchLock close
    // that race inside the app; an outside process stealing a
    // port between release and browser bind is covered by the one
    // relaunch retry in LaunchAsync. AllocatePortLocked must be
    // called while holding LaunchLock.
    private static readonly object LaunchLock = new();
    private static readonly HashSet<int> ReservedPorts = new();

    // Profile dirs held by live CDP sessions (v0.15, Task 9 —
    // Edge+Edge). Chromium's single-instance lock is per
    // user-data-dir: a second launch against a dir another process
    // holds is silently absorbed (the new --remote-debugging-port
    // is ignored, a tab opens in the existing process, the port
    // never binds). Two CDP windows for the same account would
    // otherwise share ProfileDirFor(account) — and windows never
    // auto-close, so a create window left open still holds its
    // profile. Each window therefore reserves its own dir: the
    // requested one when free, else "<dir>-2", "-3", ... . The
    // suffixed dir is a one-off session dir; the account's real
    // dir is never moved or deleted.
    private static readonly HashSet<string> ReservedProfileDirs = new(StringComparer.OrdinalIgnoreCase);

    private static string ReserveProfileDirLocked(string profileDir)
    {
        var candidate = profileDir;
        var n = 2;
        while (!ReservedProfileDirs.Add(candidate))
            candidate = profileDir + "-" + n++;
        return candidate;
    }

    private static void ReleaseProfileDir(string profileDir)
    {
        if (string.IsNullOrEmpty(profileDir)) return;
        lock (LaunchLock) { ReservedProfileDirs.Remove(profileDir); }
    }

    private static int AllocatePortLocked()
    {
        while (true)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            if (ReservedPorts.Add(port)) return port;
            // The OS re-issued a port this app already reserved —
            // try again for a different one.
        }
    }

    private static void ReleasePort(int port)
    {
        if (port <= 0) return;
        lock (LaunchLock) { ReservedPorts.Remove(port); }
    }

    // Thrown by one launch attempt. ProcessStillRunning tells the
    // caller whether the browser is up but its endpoint never
    // answered (retryable once with a fresh port) or the process
    // exited early (not retryable).
    private sealed class AttachFailedException : InvalidOperationException
    {
        public bool ProcessStillRunning { get; }
        public AttachFailedException(string message, bool processStillRunning, Exception? inner = null)
            : base(message, inner) { ProcessStillRunning = processStillRunning; }
    }

    // Human-like pacing (v0.13, Task 4): same jittered cadence as the
    // built-in driver and the extension driver — 1.7–2.6 s per tick.
    private const int TickMinMs = 1700;
    private const int TickJitterMs = 900;

    private static string? _fillEngineSource;

    private static string? LoadFillEngineSource()
    {
        if (_fillEngineSource != null) return _fillEngineSource;
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "extension", "fill-engine.js");
            if (!File.Exists(path)) return null;
            _fillEngineSource = File.ReadAllText(path);
            return _fillEngineSource;
        }
        catch { return null; }
    }

    // --- Session state -------------------------------------------------
    public Process? Process { get; private set; }
    public int Port { get; private set; }
    private string _profileDir = "";
    // The profile dir this session actually runs on (v0.15, Task 9):
    // the requested dir when it was free, else "<dir>-2", "-3", ...
    // — so two CDP windows for the same account never share one.
    public string EffectiveProfileDir => _profileDir;
    // Launch attempt counter: the Exited handler of an old attempt
    // must not release the retry's port/profile reservations (the
    // killed process's exit event can fire after the retry already
    // re-reserved the same port/dir).
    private int _attemptId;
    public string BrowserKind { get; private set; } = "";
    public bool IsRunning => Process is { HasExited: false };

    private ClientWebSocket? _ws;
    private HttpClient? _http;
    private CancellationTokenSource? _cts;
    private Task? _fillTask;
    private int _nextId;
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    // Fill state machine — mirrors BrowserWindow's tick state exactly
    // (taken-retry, challenge watch mode, recovery-skip reporting).
    private BrowserFillData? _fill;
    private string _originalEmail = "";
    private string _currentUsername = "";
    private string _baseUsername = "";
    private string? _forceEmail;
    private int _takenAttempts;
    private (DateTime At, string Email)? _pendingTakenCheck;
    private bool _takenReported;
    private bool _fillDone;
    private bool _challengePaused;
    private string _pausedKind = "";
    private bool _waitingRecoveryEmail;
    private bool _waitingRecoverySkip;
    private bool _manualTakenPause;
    private bool _adoptManualUsername;
    private bool _recoverySkippedReported;
    private bool _blockedReported;

    // Events — same names/shapes as BrowserWindow, so MainWindow hooks
    // this session exactly like a built-in window (FillFinished ->
    // AutoSaveSingleCreated for a single create, SaveBulkEntry /
    // CompleteBulkEntry for a bulk row). Raised on the UI thread that
    // called LaunchAsync (SynchronizationContext captured there).
    private SynchronizationContext? _uiCtx;
    public event EventHandler? FillFinished;
    public event EventHandler<FillChallengeEventArgs>? FillChallenge;
    public event EventHandler<FillBlockedEventArgs>? FillBlocked;
    public event EventHandler? FillRecoverySkipped;
    public event EventHandler<UsernameAcceptedEventArgs>? FillUsernameAccepted;
    // Raised once when the browser process exits (any cause).
    public event EventHandler? Exited;

    private void Raise(Action action)
    {
        try
        {
            if (_uiCtx != null) _uiCtx.Post(_ => { try { action(); } catch { } }, null);
            else action();
        }
        catch { /* events must never break the driver */ }
    }

    // Launches the installed browser (Edge / Chrome / Firefox) with a
    // remote debugging port on its own per-account profile dir, attaches
    // over CDP, navigates to the URL and starts the fill loop.
    // proxyArg is the clean "--proxy-server" value (Chromium only —
    // Firefox opens without one, same limit as BrowserService).
    // Throws InvalidOperationException with a plain message on failure;
    // the caller shows it (same as the extension launch path). For
    // Firefox the caller (MainWindow.OpenAccountAsync) falls back to
    // the Extension method automatically instead of failing (v0.15,
    // Task 8).
    public async Task LaunchAsync(string browserKind, string profileDir, string url,
        BrowserFillData fill, string originalEmail, string? proxyArg = null)
    {
        _uiCtx = SynchronizationContext.Current;
        var browsers = new BrowserService().DetectInstalled();
        var browser = browsers.FirstOrDefault(b => b.Kind.Equals(browserKind, StringComparison.OrdinalIgnoreCase))
                      ?? browsers.FirstOrDefault();
        if (browser == null)
            throw new InvalidOperationException("No supported browser is installed (Edge, Chrome or Firefox). Install one, or use the built-in browser.");
        BrowserKind = browser.Kind;
        _fill = fill;
        _originalEmail = originalEmail;
        _currentUsername = fill.Username ?? "";
        _baseUsername = _currentUsername;
        Directory.CreateDirectory(profileDir);

        // v0.15 (Task 9): one retry when the browser is up but its
        // endpoint never answered (port stolen by an outside
        // process, or a very slow start — the second start is warm).
        // An early process exit is NOT retried: a profile-in-use /
        // crash exit would fail the same way again.
        string? wsUrl = null;
        AttachFailedException? lastError = null;
        var retried = false;
        for (var attempt = 1; attempt <= MaxLaunchAttempts; attempt++)
        {
            try
            {
                wsUrl = await LaunchAttemptAsync(browser, profileDir, url, proxyArg);
                break;
            }
            catch (AttachFailedException ex)
            {
                lastError = ex;
                if (!ex.ProcessStillRunning || attempt == MaxLaunchAttempts) break;
                retried = true;
            }
        }
        if (wsUrl == null)
        {
            throw new InvalidOperationException("Could not attach to the browser's debugging port" +
                (browser.Kind.Equals("Firefox", StringComparison.OrdinalIgnoreCase)
                    ? " — Firefox CDP support is partial and this Firefox did not answer the debugging endpoint. Use the Extension method for Firefox."
                    : " — is another copy of the browser already running on this profile? Close it and try again.") +
                " (" + (retried ? "Tried twice with different ports. " : "") + lastError!.Message + ")", lastError);
        }

        _ws = new ClientWebSocket();
        try
        {
            await _ws.ConnectAsync(new Uri(wsUrl), CancellationToken.None);
            await SendCommandAsync("Page.enable", null);
            using var navDoc = JsonDocument.Parse(JsonSerializer.Serialize(new { url }));
            await SendCommandAsync("Page.navigate", navDoc.RootElement);
        }
        catch (Exception ex)
        {
            await StopAsync();
            throw new InvalidOperationException("Could not attach to the browser (CDP): " + ex.Message, ex);
        }

        _cts = new CancellationTokenSource();
        _fillTask = RunFillLoopAsync(_cts.Token);
    }

    // One launch attempt: allocate a reserved port and start the
    // browser under the port lock (v0.15, Task 9 — allocation and
    // start must not interleave across parallel windows), then
    // discover the page WebSocket URL. On failure the attempt
    // cleans up after itself (StopAsync) and throws
    // AttachFailedException so LaunchAsync can decide on a retry.
    private async Task<string> LaunchAttemptAsync(BrowserService.InstalledBrowser browser, string profileDir, string url, string? proxyArg)
    {
        var attemptId = ++_attemptId;
        var proxy = !string.IsNullOrEmpty(proxyArg) && !browser.Kind.Equals("Firefox", StringComparison.OrdinalIgnoreCase)
            ? $" --proxy-server=\"{proxyArg}\""
            : "";
        // NOTE: --remote-debugging-port makes Chrome/Edge show the
        // "controlled by automated software" infobar. Expected, not hidden.
        // v0.15 (Task 8): Firefox gets -no-remote FIRST. Without it,
        // a running Firefox swallows the launch via remoting — the
        // new process hands its command line to the running instance
        // and exits at once, so the debugging port never opens
        // (Mozilla: -no-remote means "Do not accept or send remote
        // commands", i.e. always start a separate instance). That
        // was the 2026-11-28 live-test failure: Edge + CDP worked,
        // Firefox + CDP died with "The browser closed before its
        // debugging port answered" because his Firefox was already
        // running. -no-remote lets the CDP Firefox run next to it.
        // The args are built inside the lock below: the port is only
        // known once allocated, and allocation + start must be one
        // atomic step across parallel windows (Task 9). The profile
        // dir is reserved in the same lock: every CDP window gets
        // its own dir (Task 9, Edge+Edge) — the requested one when
        // free, else "<dir>-2", "-3", ... — so a second window can
        // never be silently absorbed by the first one's
        // single-instance lock.
        Process proc;
        string attemptDir;
        lock (LaunchLock)
        {
            Port = AllocatePortLocked();
            attemptDir = ReserveProfileDirLocked(profileDir);
            _profileDir = attemptDir;
            var args = browser.Kind switch
            {
                "Firefox" => $"-no-remote -profile \"{attemptDir}\" --remote-debugging-port={Port} -new-window \"{url}\"",
                _ => $"--user-data-dir=\"{attemptDir}\" --remote-debugging-port={Port} --new-window \"{url}\"{proxy}"
            };
            var psi = new ProcessStartInfo(browser.ExePath, args) { UseShellExecute = false };
            try { proc = StartBrowserProcess(psi); }
            catch { ReleaseProfileDir(attemptDir); throw; }
        }
        Process = proc;
        // The port + profile dir belong to THIS attempt: capture them
        // for the exit handler — both are reassigned on a retry, so
        // the handler must not release the retry's reservations.
        // The attempt-id guard covers the same race from the other
        // side: a killed attempt's exit event can fire after the
        // retry already re-reserved the same port/dir.
        var attemptPort = Port;
        proc.EnableRaisingEvents = true;
        proc.Exited += (_, _) => { if (attemptId == _attemptId) { ReleasePort(attemptPort); ReleaseProfileDir(attemptDir); } try { _cts?.Cancel(); } catch { } Raise(() => Exited?.Invoke(this, EventArgs.Empty)); };

        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        try { return await DiscoverWebSocketUrlAsync(browser.Kind); }
        catch (Exception ex)
        {
            var alive = Process is { HasExited: false };
            await StopAsync();
            throw new AttachFailedException(ex.Message, alive, ex);
        }
    }

    // Starts the browser process for one attempt (called inside the
    // LaunchLock). On any start failure the reserved port is released
    // before the exception propagates, so a failed start never
    // leaks a reservation for the session's lifetime.
    private Process StartBrowserProcess(ProcessStartInfo psi)
    {
        Process? started = null;
        try
        {
            started = Process.Start(psi) ?? throw new InvalidOperationException("The browser process did not start.");
            return started;
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            throw new AttachFailedException("Browser launch failed: " + ex.Message, processStillRunning: false, ex);
        }
        finally
        {
            if (started == null) { ReleasePort(Port); Port = 0; }
        }
    }

    // Stops the fill loop, closes the CDP socket and kills the browser
    // process (whole tree) if it is still alive. Safe to call twice.
    // Releases this session's reserved debugging port + profile dir
    // (v0.15, Task 9) — after the kill, never before it.
    public async Task StopAsync()
    {
        try { _cts?.Cancel(); } catch { }
        try
        {
            if (_ws != null && _ws.State == WebSocketState.Open)
                await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "stop", CancellationToken.None);
        }
        catch { }
        try { _ws?.Dispose(); } catch { }
        _ws = null;
        try { _http?.Dispose(); } catch { }
        _http = null;
        // Kill FIRST, release second (v0.15, Task 9): releasing the
        // port/dir while the browser still holds them would let a
        // new session reserve the same ones and then fail to bind
        // (port) or be silently absorbed (profile). The kill is
        // issued before the release, so by the time another session
        // can reserve them the old browser is already dying.
        try
        {
            if (Process is { HasExited: false })
                Process.Kill(entireProcessTree: true);
        }
        catch { }
        ReleasePort(Port);
        ReleaseProfileDir(_profileDir);
        try { if (_fillTask != null) await _fillTask.WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
    }

    // --- CDP transport (minimal JSON-RPC over one WebSocket) -----------
    private async Task<string> DiscoverWebSocketUrlAsync(string kind)
    {
        var isFirefox = kind.Equals("Firefox", StringComparison.OrdinalIgnoreCase);
        var deadline = DateTime.UtcNow + (isFirefox ? FirefoxDiscoveryTimeout : ChromiumDiscoveryTimeout);
        Exception? last = null;
        DateTime? exitedNoticedAt = null;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                using var res = await _http!.GetAsync($"http://127.0.0.1:{Port}/json/list");
                res.EnsureSuccessStatusCode();
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
                foreach (var t in doc.RootElement.EnumerateArray())
                {
                    if (t.TryGetProperty("type", out var ty) && ty.GetString() != "page") continue;
                    if (!t.TryGetProperty("webSocketDebuggerUrl", out var w)) continue;
                    var wsUrl = w.GetString();
                    if (!string.IsNullOrEmpty(wsUrl)) return wsUrl;
                }
                last = new InvalidOperationException("No page target in the browser's target list yet.");
            }
            catch (Exception ex) { last = ex; }

            if (Process is { HasExited: true })
            {
                // v0.15 (Task 9): the spawned process is gone. Edge /
                // Chrome sometimes hand off on startup — the launcher
                // exits (code 0) while a relaunched browser takes over
                // the same arguments + debugging port. Give the
                // endpoint a short grace window; only when it stays
                // silent is the browser really gone (profile in use
                // by another window for this account, or a startup
                // crash). NOTE: on Windows there is NO SingletonLock
                // file to check (Chromium uses a named mutex there),
                // so the Chromium hint below is conditional, not a
                // file check.
                exitedNoticedAt ??= DateTime.UtcNow;
                if (DateTime.UtcNow - exitedNoticedAt.Value >= LauncherHandoffGrace)
                {
                    var hint = "";
                    if (isFirefox && !string.IsNullOrEmpty(_profileDir)
                        && File.Exists(Path.Combine(_profileDir, "parent.lock")))
                        hint = " This account's Firefox profile is already in use by another Firefox window — close that window and try again.";
                    else if (!isFirefox)
                        hint = " Another window for this account may already be using its browser profile — close that window and try again.";
                    throw new InvalidOperationException("The browser closed before its debugging port answered." + hint);
                }
            }
            else exitedNoticedAt = null;

            await Task.Delay(DiscoveryPollMs);
        }
        throw new InvalidOperationException("The browser's debugging endpoint did not answer on port " + Port +
            (isFirefox
                ? " (Firefox CDP is partial — see the CDP notes)."
                : "") + " Last error: " + (last?.Message ?? "?"));
    }

    // Sends one CDP command and returns its "result" object. Replies
    // are matched by id; unrelated events are skipped.
    private async Task<JsonElement> SendCommandAsync(string method, JsonElement? parameters)
    {
        if (_ws == null) throw new InvalidOperationException("CDP is not connected.");
        var id = Interlocked.Increment(ref _nextId);
        using var ms = new MemoryStream();
        await using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteNumber("id", id);
            w.WriteString("method", method);
            if (parameters.HasValue)
            {
                w.WritePropertyName("params");
                parameters.Value.WriteTo(w);
            }
            w.WriteEndObject();
        }
        var payload = ms.ToArray();
        await _sendLock.WaitAsync();
        try { await _ws.SendAsync(payload, WebSocketMessageType.Text, true, CancellationToken.None); }
        finally { _sendLock.Release(); }

        var buf = new byte[65536];
        using var acc = new MemoryStream();
        while (true)
        {
            acc.SetLength(0);
            WebSocketReceiveResult r;
            do
            {
                r = await _ws.ReceiveAsync(buf, CancellationToken.None);
                if (r.MessageType == WebSocketMessageType.Close) throw new InvalidOperationException("The browser closed the debugging connection.");
                acc.Write(buf, 0, r.Count);
            } while (!r.EndOfMessage);
            using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(acc.ToArray()));
            var root = doc.RootElement;
            if (!root.TryGetProperty("id", out var rid) || rid.GetInt32() != id) continue; // event, not our reply
            if (root.TryGetProperty("error", out var err))
                throw new InvalidOperationException("CDP " + method + " failed: " + err.GetRawText());
            return root.TryGetProperty("result", out var res) ? res.Clone() : default;
        }
    }

    // Evaluates JS in the page and returns the value as a string
    // (Runtime.evaluate, returnByValue). Returns null when the page
    // has no value / the call fails — the tick treats that as "not
    // ready yet", never as a crash.
    private async Task<string?> EvaluateAsync(string expression)
    {
        try
        {
            using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new
            {
                expression,
                returnByValue = true
            }));
            var result = await SendCommandAsync("Runtime.evaluate", doc.RootElement);
            if (!result.TryGetProperty("result", out var res)) return null;
            if (res.TryGetProperty("value", out var v))
                return v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText();
            return null;
        }
        catch { return null; }
    }

    private async Task<bool> EnsureFillEngineAsync()
    {
        try
        {
            var has = await EvaluateAsync("typeof window.OAMFillEngine");
            if (has == "object") return true;
        }
        catch { return false; }
        var src = LoadFillEngineSource();
        if (string.IsNullOrEmpty(src)) return false;
        try { await EvaluateAsync(src); return true; }
        catch { return false; }
    }

    // --- Fill loop (same state machine as BrowserWindow.RunFillTickAsync) ---
    private async Task RunFillLoopAsync(CancellationToken ct)
    {
        // Give the signup page a moment to load before the first tick.
        try { await Task.Delay(1500, ct); }
        catch (OperationCanceledException) { return; }
        while (!ct.IsCancellationRequested && !_fillDone)
        {
            try { await RunFillTickAsync(); }
            catch { /* a failed tick never breaks the session */ }
            if (_fillDone || ct.IsCancellationRequested) break;
            try { await Task.Delay(TickMinMs + Random.Shared.Next(0, TickJitterMs), ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task RunFillTickAsync()
    {
        if (_fill == null || _fillDone) return;
        var url = await EvaluateAsync("location.href");
        if (string.IsNullOrEmpty(url)) return;
        string host;
        try { host = new Uri(url).Host.ToLowerInvariant(); }
        catch { return; }
        if (!FillHosts.Contains(host)) return;
        if (!await EnsureFillEngineAsync()) return;

        var data = new
        {
            username = _currentUsername,
            email = _fill.Email ?? "",
            password = _fill.Password ?? "",
            firstName = _fill.FirstName ?? "",
            lastName = _fill.LastName ?? "",
            dob = _fill.Dob?.ToString("yyyy-MM-dd") ?? "",
            country = _fill.Country ?? "",
            recoveryEmail = _fill.RecoveryEmail ?? "",
            // v0.14 (Task 4): the recovery-step skip flag travels in the
            // CDP fill JSON exactly like the built-in fill JSON and the
            // extension pending fill — same engine, same behaviour.
            skipRecovery = _fill.SkipRecoveryEmail,
            forceEmail = _forceEmail ?? "",
            retryFill = _takenAttempts > 0,
            watch = _challengePaused
        };
        var script = FillDriverScript.Replace("__FILL_JSON__", JsonSerializer.Serialize(data));
        var raw = await EvaluateAsync(script);
        if (raw == null) return;
        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;
        string Step() => root.TryGetProperty("step", out var v) ? v.GetString() ?? "unknown" : "unknown";
        bool Flag(string n) => root.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
        string Text(string n) => root.TryGetProperty(n, out var v) ? v.GetString() ?? "" : "";
        var step = Step();
        var challenge = Text("challenge");
        var blocked = Text("blocked");
        var done = Flag("done");
        var takenError = Flag("takenError");
        var clickedNext = Flag("clickedNext");
        var recoverySkipped = Flag("recoverySkipped");
        var currentEmail = Text("currentEmailValue");

        if (done) { FinishFill(); return; }

        // Watch mode (v0.09, same as built-in): paused, but the tick
        // keeps running and resumes by itself when the challenge is
        // gone or the user typed what was missing. Resume is only a
        // manual fallback, never required.
        if (_challengePaused)
        {
            if (!string.IsNullOrEmpty(challenge))
            {
                if (challenge != _pausedKind) { _pausedKind = challenge; RaiseChallenge(challenge); }
                return;
            }
            if (_waitingRecoverySkip)
            {
                if (Flag("recoveryTyped")) { _waitingRecoverySkip = false; ResumeAutoFill(); return; }
                if (Flag("waitingRecoverySkip")) return;
                _waitingRecoverySkip = false;
                ResumeAutoFill();
                return;
            }
            if (_waitingRecoveryEmail)
            {
                if (Flag("needRecoveryEmail")) return;
                _waitingRecoveryEmail = false;
                ResumeAutoFill();
                return;
            }
            if (_manualTakenPause) return;
            ResumeAutoFill();
            return;
        }
        if (!string.IsNullOrEmpty(challenge)) { PauseForChallenge(challenge); return; }
        if (Flag("needRecoveryEmail")) { PauseForManualRecovery(); return; }
        // v0.14 (Task 4): skip is ON but the page offers no skip
        // control — pause with guidance instead of filling anything.
        if (Flag("needRecoverySkipManual")) { PauseForManualRecoverySkip(); return; }
        if (recoverySkipped && !_recoverySkippedReported)
        {
            _recoverySkippedReported = true;
            Raise(() => FillRecoverySkipped?.Invoke(this, EventArgs.Empty));
        }
        if (!string.IsNullOrEmpty(blocked) && !_blockedReported)
        {
            _blockedReported = true;
            _fillDone = true;
            Raise(() => FillBlocked?.Invoke(this, new FillBlockedEventArgs(_originalEmail, blocked)));
            return;
        }

        // Manual-username resume: adopt whatever username the user
        // typed into the page field.
        if (_adoptManualUsername && !string.IsNullOrEmpty(currentEmail))
        {
            _adoptManualUsername = false;
            var manual = currentEmail.Split('@')[0];
            if (!string.IsNullOrEmpty(manual) && manual != _currentUsername)
            {
                _currentUsername = manual;
                _baseUsername = manual;
                _takenAttempts = 0;
                _takenReported = false;
                if (_fill != null) { _fill.Username = manual; _fill.Email = manual + "@outlook.com"; }
            }
        }

        // The variant we forced into the field stuck: clear the force
        // flag so later ticks fill normally.
        if (!string.IsNullOrEmpty(_forceEmail) && currentEmail == _forceEmail)
            _forceEmail = null;

        // Taken-retry state machine (same as built-in).
        if (_pendingTakenCheck != null)
        {
            var (at, _) = _pendingTakenCheck.Value;
            if (step != "email")
            {
                _pendingTakenCheck = null;
                if (_takenAttempts > 0 && !_takenReported && _fill != null)
                {
                    _takenReported = true;
                    Raise(() => FillUsernameAccepted?.Invoke(this, new UsernameAcceptedEventArgs(_originalEmail, _currentUsername)));
                }
            }
            else if ((DateTime.UtcNow - at).TotalSeconds >= 1.5)
            {
                if (takenError) RetryTaken();
                else if ((DateTime.UtcNow - at).TotalSeconds > 6)
                    _pendingTakenCheck = null;
            }
        }
        else if (step == "email" && clickedNext)
        {
            _pendingTakenCheck = (DateTime.UtcNow, currentEmail);
        }
    }

    private void FinishFill()
    {
        if (_fillDone) return;
        _fillDone = true;
        Raise(() => FillFinished?.Invoke(this, EventArgs.Empty));
    }

    private void PauseForChallenge(string kind)
    {
        _challengePaused = true;
        _pausedKind = kind;
        RaiseChallenge(kind);
    }

    private void RaiseChallenge(string kind) =>
        Raise(() => FillChallenge?.Invoke(this, new FillChallengeEventArgs(kind, _originalEmail)));

    private void ResumeAutoFill()
    {
        _challengePaused = false;
        _pausedKind = "";
    }

    // No stored recovery email — pause so the user types it on the
    // page (never invented); watch mode resumes by itself.
    private void PauseForManualRecovery()
    {
        _waitingRecoveryEmail = true;
        _challengePaused = true;
        _pausedKind = "recovery";
        RaiseChallenge("recovery");
    }

    // v0.14 (Task 4): skip is ON but the page offers no skip control.
    private void PauseForManualRecoverySkip()
    {
        _waitingRecoverySkip = true;
        _challengePaused = true;
        _pausedKind = "recovery";
        RaiseChallenge("recovery");
    }

    private void RetryTaken()
    {
        _pendingTakenCheck = null;
        if (_takenAttempts >= 8)
        {
            _manualTakenPause = true;
            _adoptManualUsername = true;
            _challengePaused = true;
            _pausedKind = "taken";
            RaiseChallenge("taken");
            return;
        }
        _takenAttempts++;
        var variant = MakeVariant(_baseUsername, _takenAttempts, _fill?.FirstName, _fill?.LastName);
        _currentUsername = variant;
        if (_fill != null) { _fill.Username = variant; _fill.Email = variant + "@outlook.com"; }
        // v0.12: the forced value is the BARE username only (base + new
        // digits) — NO @outlook.com. The domain was already set by the
        // first FULL fill; refilling the full address confuses the
        // field/domain.
        _forceEmail = variant;
    }

    // Username variant for a taken name (v0.07 format — mirrors
    // fill-engine.js makeVariant exactly, same as BrowserWindow).
    // Sequence (v0.15, Task 10): attempts 1-3 PLAIN
    // (firstname+lastname + digits, no dot); attempts 4-8 DOTTED
    // (firstname.lastname + a fresh random 2-4 digit suffix every
    // time, e.g. emma.wilson47). Max 8 attempts; RetryTaken pauses
    // after that. No first/last names => attempts 4+ fall back to
    // the plain form with fresh digits rather than failing.
    private static string MakeVariant(string baseName, int attempt, string? firstName = null, string? lastName = null)
    {
        var rnd = Random.Shared;
        if (attempt >= 4)
        {
            var dotted = DottedUsernameBase(firstName, lastName);
            if (!string.IsNullOrEmpty(dotted))
            {
                var n = rnd.Next(2, 5); // 2, 3 or 4 digits
                var dsuffix = new string(Enumerable.Repeat(0, n).Select(_ => (char)('0' + rnd.Next(0, 10))).ToArray());
                var dmax = Math.Max(1, 64 - dsuffix.Length);
                var d = dotted;
                if (d.Length > dmax)
                {
                    // Truncate the LAST part first so the dot + first name survive.
                    var dotAt = d.IndexOf('.');
                    var head = d[..(dotAt + 1)];
                    var tail = d[(dotAt + 1)..];
                    tail = tail[..Math.Max(1, dmax - head.Length)];
                    d = head + tail;
                }
                return d + dsuffix;
            }
        }
        string suffix = attempt switch
        {
            1 => rnd.Next(0, 100).ToString("D2"),
            2 => rnd.Next(100, 1000).ToString(),
            3 => rnd.Next(0, 100).ToString("D2"),
            4 => DateTime.Now.Year.ToString(),
            _ => rnd.Next(1000, 10000).ToString()
        };
        var clean = new string((baseName ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        if (string.IsNullOrEmpty(clean) || !char.IsLetter(clean[0])) clean = "user" + clean;
        // v0.09 (Task 6): the suffix is 2-4 digits, NEVER 5+. Strip
        // trailing digits first, or a previous variant's digits stack.
        clean = clean.TrimEnd("0123456789".ToCharArray());
        if (string.IsNullOrEmpty(clean)) clean = "user";
        int maxBase = Math.Max(1, 64 - suffix.Length);
        var b = clean.Length > maxBase ? clean.Substring(0, maxBase) : clean;
        if (string.IsNullOrEmpty(b)) b = "user";
        return b + suffix;
    }

    // Dotted retry base (v0.15, Task 10 — mirrors fill-engine.js
    // dottedUsernameBase and BrowserWindow.DottedUsernameBase):
    // "firstname.lastname", both parts letters/digits only,
    // lowercased. "" when either name is missing.
    private static string DottedUsernameBase(string? firstName, string? lastName)
    {
        var f = new string((firstName ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        var l = new string((lastName ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        if (string.IsNullOrEmpty(f) || string.IsNullOrEmpty(l)) return "";
        if (!char.IsLetter(f[0])) f = "user" + f;
        return f + "." + l;
    }

    // Thin per-tick driver — MUST stay identical to
    // BrowserWindow.FillDriverScript (same driver, different transport:
    // CDP Runtime.evaluate here, WebView2 ExecuteScriptAsync there).
    // If the built-in driver changes, this copy changes with it.
    private const string FillDriverScript = @"(function(){try{
var E=window.OAMFillEngine;var R={filled:[],clickedNext:false,step:'unknown',challenge:'',pageError:'',takenError:false,blocked:'',done:false,currentEmailValue:'',newEmailClicked:false,waiting:false,needRecoveryEmail:false,recoveryClicked:false,recoverySkipped:false,needRecoverySkipManual:false,waitingRecoverySkip:false,recoveryTyped:false};
if(!E)return JSON.stringify(R);
var d=__FILL_JSON__;
var host=location.host.toLowerCase();
if(host==='outlook.live.com'&&(location.pathname.indexOf('/mail')===0||location.pathname.indexOf('/owa')===0)){R.done=true;return JSON.stringify(R);}
var ch=E.challengePresent();if(ch){R.challenge=ch;return JSON.stringify(R);}
var bl=E.findBlockError();if(bl){R.blocked=bl;return JSON.stringify(R);}
var step=E.detectStep();R.step=step;
if(step==='done'){R.done=true;return JSON.stringify(R);}
if(step==='unknown')return JSON.stringify(R);
var em=E.findEmail();if(em)R.currentEmailValue=em.value||'';
if(d.watch){if(step==='recovery'){var rf=E.findRecoveryEmailField();R.needRecoveryEmail=(!rf||!rf.value)&&!d.recoveryEmail;R.waitingRecoverySkip=!!d.skipRecovery;R.recoveryTyped=!!(rf&&rf.value);}return JSON.stringify(R);}
if(step==='email'&&d.forceEmail&&em&&em.value&&em.value!==d.forceEmail){E.setNativeValue(em,'');}
var res=E.fillStep(step,d);
R.newEmailClicked=!!res.newEmailClicked;R.waiting=!!res.waiting;R.needRecoveryEmail=!!res.needRecoveryEmail;R.recoveryClicked=!!res.recoveryClicked;R.recoverySkipped=!!res.recoverySkipped;R.needRecoverySkipManual=!!res.needRecoverySkipManual;R.filled=res.fields||[];
if(res.newEmailClicked||res.waiting)return JSON.stringify(R);
if(res.needRecoveryEmail)return JSON.stringify(R);
if(res.needRecoverySkipManual)return JSON.stringify(R);
if(step==='email'&&em){var tk=E.findTakenError(em);if(tk){R.takenError=true;R.pageError=tk.substring(0,120);}}
if(!R.pageError){try{var al=document.querySelectorAll('[role=""alert""],[aria-live=""assertive""]');for(var i=0;i<al.length;i++){var t=(al[i].innerText||'').trim();if(t){R.pageError=t.substring(0,120);break;}}}catch(e){}}
if(res.filled&&E.allStepFieldsFilled(step,d)){R.clickedNext=E.clickNext();}
return JSON.stringify(R);
}catch(e){return JSON.stringify({filled:[],clickedNext:false,step:'unknown',challenge:'',pageError:'',takenError:false,blocked:'',done:false,currentEmailValue:'',newEmailClicked:false,waiting:false,error:String((e&&e.message)||e)});}})()";
}
