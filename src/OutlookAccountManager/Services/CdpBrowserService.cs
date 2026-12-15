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
//   (b) Firefox has NO CDP at all since Firefox 141 (June 2025):
//       the /json/* discovery endpoints return HTTP 404 and the
//       protocol was removed from Mozilla's remote-protocols docs
//       — only Marionette + WebDriver BiDi remain. Firefox is
//       therefore discovered and driven over WebDriver BiDi ONLY:
//       the BiDi websocket lives at ws://127.0.0.1:{port}/session
//       on the SAME port as --remote-debugging-port (NOT a
//       separate Firefox-owned port — the v0.27 comment claiming
//       that was wrong), /json/list is never polled for Firefox,
//       and a deadline failure names the BidiSession stage with
//       what was actually seen (port silent / BiDi never
//       announced / session.new never answered). The 2026-11-30
//       screenshot proves the old shape: "WebDriver BiDi
//       listening on ws://127.0.0.1:53833" while /json stayed
//       silent — the pre-0.41 code connected to the BARE stderr
//       URL (no /session path), so the websocket handshake
//       failed and both launch attempts burned the whole 60 s
//       on a /json endpoint that no longer exists. On a BiDi
//       failure the caller (MainWindow.OpenAccountAsync) still
//       falls back to the Extension method for Firefox
//       automatically (v0.15, Task 8). The BiDi transport drives
//       the SAME FillDriverScript and parses the SAME result
//       JSON as the CDP path (script.evaluate). Firefox launches
//       use a FRESH temp profile per launch (never the account's
//       persistent dir), so no lock conflict and no absorption
//       by an already-running Firefox.
//   (c) A proxy can only be applied to Chromium here
//       (--proxy-server). Firefox has no such launch flag — same
//       documented limit as BrowserService.OpenAccount.
//       v0.27 (Item 4-CDP): Chromium + authenticated proxy — the
//       CDP path now answers the proxy-auth challenge itself
//       (Fetch domain, handleAuthRequests, Fetch.continueWithAuth
//       ProvideCredentials) instead of leaving Chrome's own
//       "Sign in" dialog. That needs the persistent WebSocket
//       receive loop below (pending-request map + event dispatch).
//       Firefox + auth proxy: BiDi has NO proxy-auth challenge
//       API — the launch logs plain guidance to use the Extension
//       method instead (routing unchanged).
//   (d) v0.27 (Item 3a): Chrome blocks more than Edge/Firefox, so
//       the CDP tick is SLOWER on Chrome only (~3.0–4.2 s per
//       tick vs 1.7–2.6 s elsewhere) — TickPacingFor.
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
//   (f) v0.17 (Task 3): the 0.16 Firefox failure came back as a
//       generic "could not be attached" — nobody could tell whether
//       the process died, the port never listened, /json/list stayed
//       silent, the target list was empty / wrongly shaped, or the
//       WebSocket failed. Every stage of the attach is now named
//       (AttachStage below) and written to the log AND the fallback
//       dialog, so the next failure says exactly where it stopped.
//       Discovery now waits for the TCP port FIRST, then /json/list;
//       Firefox's /json shape is tolerated (object with a "targets"
//       array, page targets without a "type"); a fresh-profile
//       first-run stall (port open, endpoint silent) is its own
//       stage; and the fallback dialog shows once per session.
//   (g) v0.38 (DuckDuckGo CDP — live-tested 2026-11-30 16:00 EST):
//       "Could not attach to the browser's debugging port — is
//       another copy of the browser already running on this
//       profile?" with Trace "0.0s Launch: process started (pid
//       18968, port 64979)" — TWICE, browsers CLOSED. Root cause:
//       DuckDuckGo is a Store (MSIX) app, launched ONLY through
//       its execution alias — and the alias process exits code 0
//       at once BY DESIGN (it activates the app and returns), so
//       the old code declared ProcessExited inside the 5 s grace
//       before the real browser could ever answer. The fix is NOT
//       a profile-lock probe (that theory was checked and dropped
//       the same day): the alias FORWARDS its args to the real app
//       (Microsoft: "Any command-line arguments are forwarded to
//       the application"), and DuckDuckGo for Windows is CEF-based
//       (DDG help: "We migrated our Windows browser from using
//       WebView2 to CEF") — CEF honours --remote-debugging-port
//       from the command line by default. So DuckDuckGo IS driven
//       over CDP through the alias: the launcher exit is ignored
//       and the port is polled until the full 30 s deadline. The
//       ONE case that still cannot work is a DuckDuckGo that was
//       ALREADY running when the launch started — it was started
//       without a debugging port, so the activation is handed to
//       it and no port ever opens; that is detected at launch
//       (CountRunningDuckDuckGoProcesses) and fails fast with its
//       own message (close all DuckDuckGo windows, including a
//       background DDG.exe). HONEST LIMITS: (1) DDG's code is
//       proprietary — the switch cannot be verified in source, the
//       live launch on his PC is the proof. (2) CEF does not know
//       --user-data-dir / --new-window, so DuckDuckGo runs on its
//       OWN single profile — no per-account profile isolation on
//       this browser (cookies are shared across accounts created
//       through it). (3) The tool cannot kill the real DuckDuckGo
//       process on stop — Process is the dead alias; the window
//       stays open until the user closes it (or Browser.close
//       over the CDP socket, not implemented here).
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
using System.Text.RegularExpressions;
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

    // Transports this service can drive (v0.27, Item 1): "CDP" for
    // Edge/Chrome (and Firefox when its /json answers), "BiDi" for
    // Firefox's native WebDriver BiDi protocol. Same fill driver,
    // same result JSON — only the wire calls differ.
    public const string TransportCdp = "CDP";
    public const string TransportBidi = "BiDi";

    // Microsoft hosts only — never inject into any other page
    // (same list as BrowserWindow.FillHosts).
    // v0.25 (Item 10): account.microsoft.com was missing here —
    // BrowserWindow has it (the 2FA wizard host), CDP did not, so a
    // CDP session on the wizard pages never ticked at all. Added for
    // parity; the signup driver returns 'unknown' there, and the
    // account-home page counts as done (engine + driver script).
    // v0.37 (Item 3 + Item 4): account.live.com was missing — the
    // post-creation Protect page and the EnableTfa wizard live there,
    // so the signup tick AND the 2FA tick both stopped dead after
    // creation (same list as BrowserWindow.FillHosts).
    private static readonly string[] FillHosts =
    {
        "signup.live.com", "login.live.com", "login.microsoftonline.com", "outlook.live.com",
        "account.microsoft.com", "account.live.com"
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

    // v0.38: same length, different meaning — for an alias launch
    // (DuckDuckGo) whose browser was ALREADY running before this
    // launch started. A running DuckDuckGo swallows the activation
    // (single instance, started without a debugging port), so the
    // port can never open; once it has stayed silent this long
    // after the alias exited, discovery fails fast with the
    // already-running reason instead of burning the whole 30 s
    // deadline. Only consulted when the port never listened at all
    // (AliasLaunchShouldFailFast) — a port that opens in time
    // attaches normally.
    private static readonly TimeSpan AliasRunningInstanceGrace = TimeSpan.FromSeconds(5);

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

    // v0.18 (Item 1): pre-launch profile-dir resolution. The 0.17
    // hint guessed "already in use" from a bare File.Exists on
    // parent.lock — but a lock file ALSO survives a killed process
    // (StopAsync kills the tree; Firefox only deletes its lock on
    // a CLEAN exit), so a stale file blocked every later launch
    // for that account. Probe the lock for real before launching:
    //   Windows: try to DELETE the file — Firefox opens parent.lock
    //     WITHOUT FILE_SHARE_DELETE, so a live holder blocks the
    //     delete (failure = live); a delete that succeeds proves no
    //     live holder (stale) and the file is already gone.
    //   Linux/macOS: Firefox flock()s .parentlock — try an exclusive
    //     open (FileShare.None); opens = stale (delete it); a
    //     sharing violation = live.
    // Live => a fresh suffixed dir ("<dir>-2", "-3", ...); the
    // account's real dir is never moved or deleted. The hint in the
    // ProcessExited detail now names only what the probe PROVED.
    public static readonly string[] FirefoxLockFileNames = { "parent.lock", ".parentlock" };

    // True when a lock file exists AND a live process holds it.
    // False when no lock file exists, or the file proves stale
    // (Windows: the delete probe succeeded; Unix: the exclusive
    // open succeeded). lockFile is the file that was probed, ""
    // when none exists. NOTE (Windows): a successful delete is the
    // probe itself — the stale file is already gone when this
    // returns false.
    public static bool IsProfileLockLive(string profileDir, out string lockFile)
    {
        lockFile = "";
        if (string.IsNullOrEmpty(profileDir)) return false;
        foreach (var name in FirefoxLockFileNames)
        {
            var path = Path.Combine(profileDir, name);
            if (!File.Exists(path)) continue;
            lockFile = path;
            if (OperatingSystem.IsWindows())
            {
                try { File.Delete(path); return false; }
                catch (FileNotFoundException) { return false; }
                catch (DirectoryNotFoundException) { return false; }
                catch { return true; }
            }
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                return false;
            }
            catch (IOException) { return true; }
            catch (UnauthorizedAccessException) { return true; }
            catch { return false; }
        }
        return false;
    }

    // Deletes both lock files when no live holder exists. Returns
    // false when a live holder blocks it (nothing deleted) — the
    // caller must then use a fresh dir. True when a stale lock
    // file existed and is now gone (on Windows the probe above
    // already deleted it; on Unix it is deleted here).
    public static bool TryClearStaleProfileLock(string profileDir)
    {
        if (string.IsNullOrEmpty(profileDir)) return false;
        var hadLock = FirefoxLockFileNames.Any(name => File.Exists(Path.Combine(profileDir, name)));
        if (IsProfileLockLive(profileDir, out _)) return false;
        foreach (var name in FirefoxLockFileNames)
        {
            try
            {
                var path = Path.Combine(profileDir, name);
                if (File.Exists(path)) File.Delete(path);
            }
            catch { /* a file that will not delete is the launch's problem, not a crash */ }
        }
        return hadLock;
    }

    // v0.27 (Item 1b): Firefox launches NEVER use the account's
    // persistent profile dir — a FRESH temp dir per launch
    // (Path.GetTempPath()/OAM-Firefox-<guid>). No lock conflicts, no
    // stale parent.lock, no absorption by a running Firefox. The
    // account profile dir stays for the Extension method — untouched.
    // The temp dir is best-effort deleted on StopAsync (and when the
    // process exits). TryDelete... refuses anything that is not an
    // OAM-Firefox- dir under the temp path, so a wrong path can
    // never delete user data.
    public const string FirefoxTempProfilePrefix = "OAM-Firefox-";

    public static string CreateFirefoxTempProfileDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), FirefoxTempProfilePrefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static bool TryDeleteFirefoxTempProfileDir(string? dir)
    {
        if (string.IsNullOrEmpty(dir)) return false;
        try
        {
            var trimmed = dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var name = Path.GetFileName(trimmed);
            if (!name.StartsWith(FirefoxTempProfilePrefix, StringComparison.Ordinal)) return false;
            var temp = Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var full = Path.GetFullPath(trimmed);
            if (!full.StartsWith(temp, StringComparison.OrdinalIgnoreCase)) return false;
            if (!Directory.Exists(full)) return true;
            Directory.Delete(full, true);
            return true;
        }
        catch { return false; }
    }

    // v0.27 (Item 1a): how many firefox.exe processes are already
    // running when a Firefox launch starts. A count only — no
    // paths, no usernames, nothing sensitive. 0 when the probe
    // itself fails (never a launch blocker).
    public static int CountRunningFirefoxProcesses()
    {
        try { return Process.GetProcessesByName("firefox").Length; }
        catch { return 0; }
    }

    // v0.38: how many DDG.exe processes are running right now (a
    // count only — no paths). Mirror of CountRunningFirefoxProcesses.
    // A DuckDuckGo that is already running swallows the alias
    // activation, so this is read BEFORE the launch.
    // v0.43 (Item 12): count BOTH "DDG" and "DuckDuckGo" — v0.38
    // counted "DDG" only, and the 2026-12-01 live dialog showed the
    // generic branch with a launch-time count of 0, so the real
    // Store-app process may be named "DuckDuckGo" and the detect
    // never fired. No other common process uses either name.
    public static int CountRunningDuckDuckGoProcesses()
    {
        try { return Process.GetProcessesByName("DDG").Length + Process.GetProcessesByName("DuckDuckGo").Length; }
        catch { return 0; }
    }

    // v0.38: the DuckDuckGo launch args, pure + public so the
    // attach-stage test can prove them without a browser. ONLY the
    // switches DuckDuckGo's CEF engine knows: the debugging port,
    // the mobile window size, the first-run suppressions, the bare
    // URL arg (what the Store app opens), and --proxy-server when
    // a proxy is set. Chrome switches CEF does not know are NEVER
    // here: no --user-data-dir (no per-account profile exists for
    // DDG — one shared DDG profile), no --new-window, no
    // --load-extension.
    public static string BuildDuckDuckGoLaunchArgs(int port, string url, string? proxyArg)
    {
        var proxy = !string.IsNullOrEmpty(proxyArg) ? $" --proxy-server=\"{proxyArg}\"" : "";
        return $"--remote-debugging-port={port}{BrowserService.ChromiumMobileSizeFlags}{BrowserService.ChromiumFirstRunFlags} \"{url}\"{proxy}";
    }

    // v0.38: the per-browser attach-failure text, extracted from
    // LaunchAsync so the attach-stage test can prove it without a
    // browser. v0.41: Firefox keeps NO CDP text — CDP was removed
    // in Firefox 141, so the failure names WebDriver BiDi; an
    // alias-launched browser (DuckDuckGo) NEVER gets the
    // "another copy already running on this profile" line — its
    // launcher exits at once by design, so that guess is always
    // wrong for it; the message names the alias + the real reason
    // (no debugging port opened) + the already-running close-out.
    // Every other Chromium browser keeps the profile text.
    public static string BuildAttachFailureMessage(string browserKind, string attachDetail, bool retried)
    {
        var reason = browserKind.Equals("Firefox", StringComparison.OrdinalIgnoreCase)
            ? " — Firefox no longer speaks CDP (removed in Firefox 141); this Firefox did not answer its WebDriver BiDi endpoint. Use the Extension method for Firefox."
            : BrowserService.IsAliasLaunchedBrowser(browserKind)
                ? " — DuckDuckGo is a Store app launched through its execution alias: the alias exits at once by design, and the browser never opened a debugging port. If DuckDuckGo is already running, close all its windows (and any background DDG.exe in Task Manager) and try again."
                : " — is another copy of the browser already running on this profile? Close it and try again.";
        return "Could not attach to the browser's debugging port" + reason +
            " (" + (retried ? "Tried twice with different ports. " : "") + attachDetail + ")";
    }

    // v0.38: fail-fast decision for an alias launch (DuckDuckGo),
    // pure + public so the test can prove it. TRUE only when the
    // browser was ALREADY running at launch AND the port has stayed
    // silent past the grace — the running copy has no debugging
    // port, so waiting out the deadline would only waste 30 s.
    // A fresh launch (not already running) NEVER fails fast: the
    // port gets the whole deadline.
    public static bool AliasLaunchShouldFailFast(bool alreadyRunning, TimeSpan silentFor) =>
        alreadyRunning && silentFor >= AliasRunningInstanceGrace;

    // v0.41: Firefox's WebDriver BiDi websocket lives at
    // ws://127.0.0.1:{port}/session — the SAME port as
    // --remote-debugging-port, with the /session path. Pure +
    // public so the attach-stage test can prove it. The /session
    // path is the whole fix: the pre-0.41 code connected to the
    // bare URL (no path) and the handshake failed, so BiDi never
    // won and discovery burned the deadline on /json (HTTP 404
    // since Firefox 141).
    public static string BuildFirefoxBidiUrl(int port) =>
        "ws://127.0.0.1:" + port + "/session";

    // v0.41: normalize any BiDi URL to the /session path. A bare
    // ws://host:port (what Firefox prints on stderr) gets
    // /session appended; a URL that already carries /session is
    // left alone; http(s):// is rewritten to ws(s)://. A URL
    // with some OTHER path is left alone, never guessed at.
    // Pure + public, test-driven.
    public static string NormalizeBidiUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return url;
        var u = url.Trim();
        if (!Uri.TryCreate(u, UriKind.Absolute, out var uri)) return u;
        var scheme = uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) ? "ws"
            : uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) ? "wss"
            : uri.Scheme;
        var path = uri.AbsolutePath.TrimEnd('/');
        if (string.IsNullOrEmpty(path)) path = "/session";
        else if (!path.Equals("/session", StringComparison.OrdinalIgnoreCase)) return u;
        var portPart = uri.IsDefaultPort ? "" : ":" + uri.Port;
        return scheme + "://" + uri.Host + portPart + path;
    }

    // v0.27 (Item 1): parse the "WebDriver BiDi listening on
    // ws://..." line out of Firefox's stderr. Pure + public so the
    // test can drive it against the exact 2026-11-30 screenshot
    // line. v0.41: the returned URL is NORMALIZED to the /session
    // path (NormalizeBidiUrl) — the bare URL Firefox prints is
    // only an HTTP server root; the real BiDi websocket is at
    // ws://<port>/session, on the SAME port as
    // --remote-debugging-port (the v0.27 "own port" claim was
    // wrong — every Mozilla doc puts BiDi on the debugging port).
    public static bool TryParseBidiUrl(string? stderrLine, out string? webSocketUrl)
    {
        webSocketUrl = null;
        if (string.IsNullOrEmpty(stderrLine)) return false;
        const string marker = "WebDriver BiDi listening on ";
        var i = stderrLine.IndexOf(marker, StringComparison.Ordinal);
        if (i < 0) return false;
        var rest = stderrLine[(i + marker.Length)..].Trim();
        if (!rest.StartsWith("ws://", StringComparison.OrdinalIgnoreCase)) return false;
        var end = rest.IndexOfAny(new[] { ' ', '\t', '\r', '\n' });
        webSocketUrl = end >= 0 ? rest[..end] : rest;
        // The screenshot line runs the URL straight into a comma
        // ("...53833, [ERROR ...") — strip trailing punctuation.
        webSocketUrl = webSocketUrl.TrimEnd(',', ';', ']');
        // v0.41: the BiDi websocket is at the /session path —
        // the bare printed URL never handshakes.
        webSocketUrl = NormalizeBidiUrl(webSocketUrl);
        return webSocketUrl.Length > "ws://".Length;
    }

    // v0.27 (Item 1): pick the page browsing context out of a BiDi
    // browsingContext.getTree result. Pure + public so the test can
    // drive it without a browser. Depth-first, first context whose
    // URL is a real page (not about:blank) wins; otherwise the first
    // context at all. False + detail when there is no usable context.
    public static bool TryPickBidiContext(JsonElement getTreeResult, out string? contextId, out string detail)
    {
        contextId = null;
        detail = "";
        if (getTreeResult.ValueKind != JsonValueKind.Object
            || !getTreeResult.TryGetProperty("contexts", out var contexts)
            || contexts.ValueKind != JsonValueKind.Array)
        {
            detail = "browsingContext.getTree returned no \"contexts\" array";
            return false;
        }
        var flat = new List<(string Id, string Url)>();
        void Walk(JsonElement arr)
        {
            foreach (var ctx in arr.EnumerateArray())
            {
                if (ctx.ValueKind != JsonValueKind.Object) continue;
                if (ctx.TryGetProperty("context", out var idEl) && idEl.ValueKind == JsonValueKind.String)
                {
                    var url = ctx.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String
                        ? u.GetString() ?? "" : "";
                    flat.Add((idEl.GetString()!, url));
                }
                if (ctx.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
                    Walk(children);
            }
        }
        Walk(contexts);
        foreach (var (id, url) in flat)
        {
            if (!string.IsNullOrEmpty(url) && !url.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
            {
                contextId = id;
                detail = flat.Count + " browsing context(s), page context " + id;
                return true;
            }
        }
        if (flat.Count > 0)
        {
            contextId = flat[0].Id;
            detail = flat.Count + " browsing context(s), first context " + flat[0].Id;
            return true;
        }
        detail = "browsingContext.getTree returned 0 contexts";
        return false;
    }

    // v0.27 (Item 4-CDP): Firefox + an authenticated proxy has NO
    // working route over CDP/BiDi — BiDi has no proxy-auth challenge
    // API. Pure + public so the test can prove the routing note:
    // true means "log the guidance, use the Extension method".
    // Routing itself is unchanged (the caller still decides).
    public static bool FirefoxAuthProxyNeedsExtensionFor(string? browserKind, string? proxyUser, string? proxyPass)
        => string.Equals(browserKind, "Firefox", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(proxyUser) && proxyPass != null;

    // v0.27 (Item 4-CDP): the params object for
    // Fetch.continueWithAuth answering a proxy challenge. Pure +
    // public so the test can prove the shape (ProvideCredentials +
    // the supplied login) without a browser. The credentials live
    // ONLY in this object, on its way to the browser — never in a
    // log, detail or exception (see RedactProxyCredentials).
    public static JsonElement BuildFetchContinueWithAuthParams(string requestId, string username, string password)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            requestId,
            authChallengeResponse = new { response = "ProvideCredentials", username, password }
        }));
        return doc.RootElement.Clone();
    }

    // v0.27 (Item 4-CDP): answer ONLY proxy challenges. A site's own
    // basic-auth prompt (source "Server") must NEVER receive the
    // proxy login — the browser shows its own dialog instead.
    public static bool ShouldAnswerProxyAuth(string? authChallengeSource)
        => string.Equals(authChallengeSource, "Proxy", StringComparison.OrdinalIgnoreCase);

    // v0.27 (Item 4-CDP): strip proxy credentials from any text
    // before it reaches a log, detail or exception — same rule as
    // UpdateService.SanitizeProxyMessage (userinfo in a URI) PLUS
    // the stored user/pass themselves, in case a CDP error ever
    // echoes a param back. Local copy (not a call into
    // UpdateService) so the attach-stage test project — which links
    // only this file + TotpService — still compiles.
    public static string RedactProxyCredentials(string? text, string? proxyUser, string? proxyPass)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        var clean = Regex.Replace(text, @"://[^/\s@]+@", "://");
        if (!string.IsNullOrEmpty(proxyUser)) clean = clean.Replace(proxyUser, "***");
        if (!string.IsNullOrEmpty(proxyPass)) clean = clean.Replace(proxyPass, "***");
        return clean;
    }

    private string RedactProxyCredentials(string? text) => RedactProxyCredentials(text, _proxyUser, _proxyPass);

    // Resolves the dir to launch in — call while holding
    // LaunchLock. The requested dir when it is free (in-process
    // reservation + on-disk probe), else the first suffixed dir
    // that is free. liveLocked is set when ANY candidate was
    // live-locked (for the failure detail); staleCleared when a
    // stale lock was cleared on the chosen dir. When every
    // candidate is busy, throws an honest Launch-stage failure
    // instead of launching into a dir a live Firefox holds.
    private static string ResolveLaunchProfileDirLocked(string profileDir, out bool liveLocked, out bool staleCleared)
    {
        liveLocked = false;
        staleCleared = false;
        var candidate = profileDir;
        var n = 2;
        for (var tries = 0; tries < 10; tries++)
        {
            if (ReservedProfileDirs.Add(candidate))
            {
                if (IsProfileLockLive(candidate, out _))
                {
                    liveLocked = true;
                    ReservedProfileDirs.Remove(candidate);
                }
                else
                {
                    if (TryClearStaleProfileLock(candidate)) staleCleared = true;
                    return candidate;
                }
            }
            candidate = profileDir + "-" + n++;
        }
        throw new AttachFailedException(AttachStage.Launch,
            "Every profile dir for this account is in use by a live Firefox window — close one of those windows and try again.",
            "", processStillRunning: false);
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

    // How long the debugging port may be open while /json/list stays
    // silent before the attach names it a fresh-profile first-run
    // stall (v0.17, Task 3): Firefox on a fresh profile can sit on
    // its first-run page for a while before its debugging server
    // answers — that is a stall, not a dead port, and it is reported
    // as its own stage instead of a generic timeout.
    private static readonly TimeSpan FirstRunStallAfter = TimeSpan.FromSeconds(15);

    // Attach stages (v0.17, Task 3). Every step of a CDP attach has
    // a name, so a failure reports WHERE it stopped — no more
    // guessing between a dead process, a silent port, an empty /
    // wrongly shaped /json/list, or a failed WebSocket. The names
    // are diagnostic identifiers: they appear in the log and in the
    // fallback dialog exactly as written here (not localized).
    public static class AttachStage
    {
        public const string Launch = "Launch";
        public const string ProcessAlive = "ProcessAlive";
        public const string PortListening = "PortListening";
        public const string JsonEndpoint = "JsonEndpoint";
        public const string JsonTargets = "JsonTargets";
        public const string FirstRunStall = "FirstRunStall";
        public const string ProcessExited = "ProcessExited";
        public const string WebSocket = "WebSocket";
        public const string Attached = "Attached";
        // v0.27 (Item 1): Firefox WebDriver BiDi stages — the BiDi
        // websocket announced itself in stderr (BidiListening) and
        // answered session.new (BidiSession). They appear in the
        // discovery trace/detail, not in ClassifyAttachStage (its
        // signature is pinned by the gate — BiDi is a discovery
        // WIN, not a deadline stage).
        public const string BidiListening = "BidiListening";
        public const string BidiSession = "BidiSession";
    }

    // Thrown by one launch attempt. ProcessStillRunning tells the
    // caller whether the browser is up but its endpoint never
    // answered (retryable once with a fresh port) or the process
    // exited early (not retryable). Stage / Detail / Trace name
    // exactly where the attempt stopped (v0.17, Task 3) — the
    // message carries "Stage: <stage> — <detail>" plus the trace,
    // so the log line and the fallback dialog both say it.
    private sealed class AttachFailedException : InvalidOperationException
    {
        public bool ProcessStillRunning { get; }
        public string Stage { get; }
        public string Detail { get; }
        public string Trace { get; }
        public AttachFailedException(string stage, string detail, string trace, bool processStillRunning, Exception? inner = null)
            : base("Stage: " + stage + " — " + detail + (string.IsNullOrEmpty(trace) ? "" : " Trace: " + trace), inner)
        {
            ProcessStillRunning = processStillRunning;
            Stage = stage;
            Detail = detail;
            Trace = trace;
        }
    }

    // One-line stage report for any failure from this service
    // (v0.17, Task 3): walks the inner-exception chain for an
    // AttachFailedException, or finds a "Stage: ..." line already
    // inside the message (the WebSocket stage). "" when the failure
    // carries no stage (e.g. no browser installed at all).
    public static string DescribeFailure(Exception ex)
    {
        for (var e = ex; e != null; e = e.InnerException)
            if (e is AttachFailedException a)
                return "Stage: " + a.Stage + " — " + a.Detail;
        var i = ex.Message.IndexOf("Stage: ", StringComparison.Ordinal);
        return i >= 0 ? ex.Message.Substring(i) : "";
    }

    // Human-like pacing (v0.13, Task 4): same jittered cadence as the
    // built-in driver and the extension driver — 1.7–2.6 s per tick.
    // v0.27 (Item 3a): Chrome blocks more than Edge/Firefox, so the
    // CDP tick is SLOWER on Chrome only — ~3.0–4.2 s per tick.
    // Edge/Firefox keep the 1.7–2.6 s cadence. TickPacingFor is the
    // single place that decides; RunFillLoopAsync uses TickDelayMs.
    private const int TickMinMs = 1700;
    private const int TickJitterMs = 900;
    private const int ChromeTickMinMs = 3000;
    private const int ChromeTickJitterMs = 1200;

    // Pure + public so the attach-stage test can prove the pacing
    // without a browser: Chrome is slower, everything else keeps
    // the original 1700–2600 ms range.
    public static (int MinMs, int JitterMs) TickPacingFor(string? browserKind)
    {
        if (string.Equals(browserKind, "Chrome", StringComparison.OrdinalIgnoreCase))
            return (ChromeTickMinMs, ChromeTickJitterMs);
        return (TickMinMs, TickJitterMs);
    }

    private int TickDelayMs()
    {
        var (min, jitter) = TickPacingFor(BrowserKind);
        return min + Random.Shared.Next(0, jitter);
    }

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
    // v0.18 (Item 1): what the pre-launch profile probe proved for
    // THIS attempt — read by the ProcessExited detail so the hint
    // names a proven fact, never a guess. Set inside LaunchLock on
    // every attempt (a retry re-probes and overwrites them).
    private bool _profileDirWasLiveLocked;
    private bool _profileDirStaleCleared;
    // v0.18 (Item 1): the launched browser's stderr (capped), for
    // the failure detail — Firefox may print its own reason there.
    // Appended on a thread-pool thread; _stderrLock guards it.
    // v0.27 (Item 1): the same stderr line that carries the BiDi URL
    // is also parsed here (TryParseBidiUrl) into _bidiWsUrl.
    private StringBuilder _lastStderr = new();
    private readonly object _stderrLock = new();
    // v0.27 (Item 1): which transport this attempt discovered —
    // TransportCdp (default) or TransportBidi (Firefox's BiDi
    // websocket answered first). Set by DiscoverWebSocketUrlAsync,
    // read by ConnectAndNavigateAsync.
    private string _discoveredTransport = TransportCdp;
    public string TransportKind => _discoveredTransport;
    // v0.27 (Item 1): the BiDi websocket URL parsed out of stderr
    // (normalized to ws://127.0.0.1:{port}/session — the SAME port
    // as --remote-debugging-port, v0.41), the probed-open socket +
    // session id (session.new already done by the discovery probe),
    // and the page browsing context id.
    private string? _bidiWsUrl;
    private ClientWebSocket? _bidiWs;
    private string _bidiSessionId = "";
    private string? _bidiContextId;
    private bool _bidiListeningNoted;
    private DateTime _lastBidiProbe = DateTime.MinValue;
    // v0.41: a DEFINITIVE BiDi handshake rejection (HTTP 404/403
    // on the websocket connect — the path does not exist on this
    // port) is a proven fact, not a timeout: the probe records it
    // here so discovery fails fast with the BidiSession stage
    // instead of re-probing a dead path until the deadline.
    // Reset per attempt in LaunchAttemptAsync.
    private bool _bidiHandshakeRejected;
    private string _bidiHandshakeRejectDetail = "";
    // v0.27 (Item 1a): what the launch-time firefox.exe probe found
    // (a count only — no paths). Read by the ProcessExited hint so
    // it names a proven fact, never a guess.
    private bool _firefoxAlreadyRunning;
    private int _firefoxAlreadyRunningCount;
    // v0.38: same pattern for DuckDuckGo — what the launch-time
    // DDG.exe probe found (a count only — no paths). A running
    // DuckDuckGo was started WITHOUT a debugging port, so the alias
    // activation is handed to it and no port will open; the
    // discovery hint + fast-fail name this proven fact instead of
    // guessing a profile conflict.
    private bool _duckDuckGoAlreadyRunning;
    private int _duckDuckGoAlreadyRunningCount;
    // v0.43 (Item 12): the exact args LaunchAttemptAsync passed to
    // the alias, kept for the discovery trace (AliasArgs note).
    private string _lastLaunchArgs = "";
    // v0.27 (Item 1b): the throwaway profile this Firefox launch ran
    // on ("" for Chromium, which keeps its resolved dir). v0.41: this
    // is always false now — Firefox runs on the persistent dir.
    private bool _isFirefoxTempProfile;
    private string _firefoxTempProfileDir = "";
    // v0.27 (Item 4-CDP): proxy login for the Fetch auth answer.
    // Stored ONLY for the session's lifetime, cleared on StopAsync,
    // NEVER written to a log/detail/exception (Redact... above).
    private string? _proxyUser;
    private string? _proxyPass;
    private bool HasProxyCredentials => !string.IsNullOrWhiteSpace(_proxyUser) && _proxyPass != null;
    // v0.27 (Item 1): Firefox + auth proxy has no CDP/BiDi route —
    // the launch logs the Extension-method guidance instead.
    public bool FirefoxAuthProxyNeedsExtension { get; private set; }
    // v0.27 (Item 4-CDP): the persistent WebSocket receive loop.
    // One reader owns the socket: replies complete their pending
    // TaskCompletionSource by id, Fetch.authRequired events are
    // dispatched to the proxy-auth handler, everything else is
    // ignored. Without this loop the Fetch domain could never
    // answer a challenge (the old SendCommandAsync read inline
    // and skipped every event).
    private readonly Dictionary<int, (TaskCompletionSource<JsonElement> Tcs, string Method)> _pendingCommands = new();
    private readonly object _pendingLock = new();
    private Task? _receiveTask;
    private CancellationTokenSource? _receiveCts;
    // Launch attempt counter: the Exited handler of an old attempt
    // must not release the retry's port/profile reservations (the
    // killed process's exit event can fire after the retry already
    // re-reserved the same port/dir).
    private int _attemptId;
    public string BrowserKind { get; private set; } = "";
    public bool IsRunning => Process is { HasExited: false };

    // Last attach attempt's stage report (v0.17, Task 3): the stage
    // the attach stopped at, what it means, and the timed trace of
    // the stages it passed. Set on failure (and "Attached" on
    // success) so the caller can log it and show it in the dialog.
    public string LastAttachStage { get; private set; } = "";
    public string LastAttachDetail { get; private set; } = "";
    public string LastAttachTrace { get; private set; } = "";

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
    // v0.25 (Item 11): outcome signal — mirror of BrowserWindow's
    // fields. The last fill step the engine reported + the block
    // reason, so Outcome (below) can say what this session DID
    // when the browser exits. NOTE: the blocked branch below sets
    // _fillDone = true, so Outcome MUST check the block first.
    private string _lastFillStep = "";
    private string _blockedReason = "";
    // v0.18 (Item 2): DOB failure streak — mirror the extension
    // (content.js dobFailStreak): 3 straight failure ticks => report
    // once (FillDobFailed event). The tick keeps running (watch mode
    // resumes by itself when the user types the DOB).
    private int _dobFailStreak;
    private bool _dobFailedReported;
    // v0.50 (Item 10 — MANUAL DOB): the driver pauses once per
    // DOB episode (_dobNextStuckReported — name kept, now the
    // manual-DOB pause latch) with the "dobnext" kind, and
    // _waitingDobNext latches the pause until the page advances.
    // The old retry-cap trigger (dobNextStuck) is DELETED with the
    // auto-fill. _loadingReported fires the FillLoading event once
    // per Loading episode.
    private bool _waitingDobNext;
    private bool _dobNextStuckReported;
    // v0.50 (Item 10 — MANUAL DOB): the DOB the user typed on the
    // page, so the driver reports it once per DOB page (the record
    // matches the page); _noticeNoButtonReported fires the
    // NoticeNoButton event once per notice episode (item 9).
    private string _dobTypedReported = "";
    private bool _noticeNoButtonReported;
    // v0.51 (Item 1): notice-click reporting — once per notice
    // episode (reset when the step leaves notice/passkey/staysignedin).
    private bool _noticeClickedReported;
    // v0.51 (Item 1): done-confirmation — the first 'done' tick only
    // arms the finish; the loop finishes on the SECOND consecutive
    // 'done' tick, so a notice that renders a tick late is still seen.
    private int _doneConfirmTicks;
    // v0.51 (Item 3): still-waiting reminder — the clock for the 90 s
    // reminder while paused on one challenge kind (set in
    // PauseForChallenge, refreshed on each reminder).
    private DateTime _lastStillWaitingUtc = DateTime.MinValue;
    private bool _loadingReported;
    // v0.29 (Item 7): write-failure streak — mirror the dobFailure
    // one above: 3 straight failure ticks => report once
    // (FillWriteFailed event). The tick keeps running (watch mode
    // resumes by itself when the user types the field).
    private int _writeFailStreak;
    private bool _writeFailedReported;
    // v0.21 (Item 2): browser startup-setup screen reporting — once
    // per window, like _recoverySkippedReported above.
    private bool _setupReported;
    private bool _setupStuckReported;
    // v0.25 (Item 10): two-step-verification setup mode — mirror of
    // BrowserWindow's fields. BeginTwoFactorSetupAsync switches a
    // CREATION session (same profile, same cookies) into 2FA mode
    // after FillFinished, instead of opening a new unsigned-in window.
    // CDP had NO twoFactor support at all before this — that is why
    // the CDP path stopped dead at 2FA. _twoFactorRecoveryReportedCode
    // remembers which recovery code was already reported, so a code
    // that stays visible across ticks is saved once, not every tick.
    private bool _twoFactorMode;
    private string? _twoFactorKey;
    private bool _twoFactorKeyReported;
    private bool _twoFactorRecoveryUnreadableLogged;
    // v0.50 (Item 11): fires the TwoFactorKeyUnreadable event once
    // per wizard (the key page shows but the key cannot be read).
    private bool _twoFactorKeyUnreadableLogged;
    private bool _twoFactorCompleted;
    private string? _twoFactorRecoveryReportedCode;
    private int _twoFactorCodeAttempts;
    private DateTime _twoFactorCodeAt = DateTime.MinValue;
    // v0.25 (Item 10, Update 2): EnableTfa fallback — the Additional
    // security page, tried once after 30 s with no wizard step.
    private string? _twoFactorFallbackUrl;
    private bool _twoFactorFallbackTried;
    private bool _twoFactorProgressSeen;
    private DateTime _twoFactorStartedAt = DateTime.MinValue;
    // v0.41 (Item H): post-Finish completion — the Finish click was
    // seen, and the page after it shows no wizard step at all.
    private bool _twoFactorFinishClicked;
    private int _twoFactorUnknownTicks;
    // v0.51 (Item 1): the 2FA driver already logged a notice click
    // for this episode (reset when a wizard step is seen again).
    private bool _twoFactorNoticeLogged;
    // v0.51 (Item 2): unknown-stall watchdog — the last tick on which
    // the wizard showed a real (non-'unknown') step; a stall is
    // logged once after 90 s of 'unknown' with progress seen.
    private DateTime _twoFactorLastProgressUtc = DateTime.MinValue;
    private bool _twoFactorStalledLogged;
    // v0.52 (Items 3-4): the recovery/finishing no-button episode and
    // the last stuck-tick diag reported (a new diag logs once).
    private bool _twoFactorNoAdvanceButtonLogged;
    private string _twoFactorLastDiag = "";
    // v0.53 (Item 2): the engine's 60 s settling clock was started
    // on the first 2FA tick (the engine is guaranteed injected then).
    private bool _twoFactorSessionStartNotified;
    // v0.54 (Item 1): 2FA re-auth — the wizard's entry URL (EnableTfa,
    // for the post-sign-in return), whether a re-auth sign-in click
    // happened, whether the return was tried, and how many sign-in
    // attempts failed (2 failures = pause, never loop on a wrong
    // password).
    private string? _twoFactorEntryUrl;
    private bool _twoFactorReauthDone;
    private bool _twoFactorReauthReturnTried;
    // v0.55 (Item 2): when the re-auth sign-in click happened — the
    // return-to-EnableTfa timer runs from HERE, not from wizard start.
    private DateTime _twoFactorReauthAt = DateTime.MinValue;
    private int _twoFactorSignInAttempts;

    // Events — same names/shapes as BrowserWindow, so MainWindow hooks
    // this session exactly like a built-in window (FillFinished ->
    // AutoSaveSingleCreated for a single create, SaveBulkEntry /
    // CompleteBulkEntry for a bulk row). Raised on the UI thread that
    // called LaunchAsync (SynchronizationContext captured there).
    private SynchronizationContext? _uiCtx;
    public event EventHandler? FillFinished;
    public event EventHandler<FillChallengeEventArgs>? FillChallenge;
    public event EventHandler<FillBlockedEventArgs>? FillBlocked;
    /// <summary>v0.18 (Item 2): the DOB would not fill (3 straight
    /// failure ticks) — the engine's dobFailure reason. Fired once per
    /// failure episode; the main window logs it like the extension's
    /// dobFailed marker. NOT terminal.</summary>
    public event EventHandler<FillDobFailedEventArgs>? FillDobFailed;
    /// <summary>v0.50 (Item 10 — MANUAL DOB): the user typed the DOB
    /// on the page. Fired once per DOB page; the main window sets the
    /// account record to the typed DOB.</summary>
    public event EventHandler<FillDobTypedEventArgs>? FillDobTyped;
    /// <summary>v0.50 (Item 9): the notice is showing but its OK
    /// button could not be found. Fired once per notice episode; the
    /// main window logs what the engine saw (loud).</summary>
    public event EventHandler<NoticeNoButtonEventArgs>? NoticeNoButton;
    /// <summary>v0.51 (Item 1): the notice / passkey / stay-signed-in
    /// step was seen and its button clicked. Fired once per episode
    /// (creation driver AND 2FA driver); the main window logs it, so a
    /// working notice click is visible in the Logs at last.</summary>
    public event EventHandler<NoticeClickedEventArgs>? FillNoticeClicked;
    /// <summary>v0.51 (Item 3): still paused on the same challenge
    /// kind after 90 s — waiting, not stuck. Fired at most once per
    /// 90 s per pause; the main window logs the reminder.</summary>
    public event EventHandler<FillStillWaitingEventArgs>? FillStillWaiting;
    /// <summary>v0.51 (Item 2): a TOTP code was put into the wizard's
    /// code box (Ok) or the put failed (Ok=false). Fired per attempt;
    /// the main window logs the outcome, so a silent code-put failure
    /// is visible.</summary>
    public event EventHandler<TwoFactorCodePutEventArgs>? TwoFactorCodePut;
    /// <summary>v0.51 (Item 2): the 2FA wizard sat on an 'unknown'
    /// page with no progress for 90 s. Fired once per stall; the main
    /// window logs it loud with the URL.</summary>
    public event EventHandler<TwoFactorStalledEventArgs>? TwoFactorStalled;
    /// <summary>v0.52 (Item 3): the 2FA wizard's recovery / finishing
    /// page shows but its Next/Finish button cannot be found. Fired
    /// once per episode; the main window logs it loud.</summary>
    public event EventHandler<TwoFactorNoAdvanceButtonEventArgs>? TwoFactorNoAdvanceButton;
    /// <summary>v0.52 (Item 4): one-line diagnosis from a stuck 2FA
    /// tick (step + URL + key reason + frames). Fired once per
    /// distinct diag; the main window logs it.</summary>
    public event EventHandler<TwoFactorDiagEventArgs>? TwoFactorDiag;
    /// <summary>v0.54 (Item 1): the 2FA wizard hit Microsoft's
    /// sign-in page (re-auth) and the driver signed back in with the
    /// account's own password. Fired per sign-in click; the main
    /// window logs it.</summary>
    public event EventHandler<TwoFactorReauthEventArgs>? TwoFactorReauth;
    /// <summary>v0.43 (Item 10): Microsoft's Loading interstitial is
    /// showing — the drivers wait patiently. Fired once per loading
    /// episode; the main window logs the wait.</summary>
    public event EventHandler<FillLoadingEventArgs>? FillLoading;
    /// <summary>v0.29 (Item 7): a main text field would not fill in
    /// 3 verify+retry attempts — the engine's writeFailure reason.
    /// Fired once per failure episode; the main window logs it like
    /// the extension's writeFailed marker. NOT terminal.</summary>
    public event EventHandler<FillWriteFailedEventArgs>? FillWriteFailed;
    public event EventHandler? FillRecoverySkipped;
    // v0.21 (Item 2): the browser's own startup-setup screen was
    // handled by the engine — Handled = a Continue/Skip was clicked
    // (once per window); Stuck = 3 clicks (or 3 button-less ticks)
    // and the setup page is still there, so the user clicks by hand.
    // Plain events like FillRecoverySkipped — no args, once each.
    public event EventHandler? FillSetupHandled;
    public event EventHandler? FillSetupStuck;
    public event EventHandler<UsernameAcceptedEventArgs>? FillUsernameAccepted;
    /// <summary>v0.25 (Item 10): the 2FA wizard showed the manual secret
    /// KEY (once only — Microsoft never shows it again). Fired once per
    /// session, the moment the key is read; the main window saves it to
    /// Windows Credential Manager immediately, before the wizard can
    /// move on or fail. Same shape as BrowserWindow's event.</summary>
    public event EventHandler<TwoFactorKeyEventArgs>? TwoFactorKeyFound;
    /// <summary>v0.25 (Item 10, Update 6 step 3): the wizard's recovery
    /// code, reported the moment it is readable (once per code). The
    /// main window saves it to Credential Manager immediately; the
    /// wizard continues to Next, Next, Finish — this event does NOT
    /// complete anything. Same shape as BrowserWindow's event.</summary>
    public event EventHandler<TwoFactorRecoveryCodeEventArgs>? TwoFactorRecoveryCodeFound;
    /// <summary>v0.25 (Item 10): two-step verification is ON (the wizard
    /// reached its done screen). Fired once per session; the main window
    /// marks the account 2FA-enabled. The recovery code arrives
    /// separately via TwoFactorRecoveryCodeFound — this event's
    /// RecoveryCode is always null from a CDP session. Same shape as
    /// BrowserWindow's event.</summary>
    public event EventHandler<TwoFactorCompletedEventArgs>? TwoFactorCompleted;
    // v0.41 (Item E): raised once when the wizard's recovery-code page
    // shows but the code cannot be read — the wizard stalls silently
    // without it. MainWindow logs it (loud) with the account's email.
    public event EventHandler? TwoFactorRecoveryUnreadable;
    // v0.50 (Item 11): raised once when the wizard's key page shows
    // but the secret key cannot be read. MainWindow logs it (loud)
    // with the reason, instead of stalling silently.
    public event EventHandler<TwoFactorKeyUnreadableEventArgs>? TwoFactorKeyUnreadable;
    // Raised once when the browser process exits (any cause).
    public event EventHandler? Exited;

    // v0.50 (Items 9/10): the shared tick block calls these — the
    // BrowserWindow driver has the same two helpers (direct-invoke there).
    private void RaiseDobTyped(string dob)
    {
        Raise(() => FillDobTyped?.Invoke(this, new FillDobTypedEventArgs(_originalEmail, dob)));
    }

    private void RaiseNoticeNoButton(string diag)
    {
        Raise(() => NoticeNoButton?.Invoke(this, new NoticeNoButtonEventArgs(_originalEmail, diag)));
    }

    // v0.53 (Item 3): the notice click carries the page's actual
    // words (capture) — the v0.52 log had no notice line at all.
    // diag is "" for the fill loop's notice (the driver script does
    // not report one there) and the capture for the 2FA path.
    private void RaiseNoticeClicked(string step, string diag = "")
    {
        Raise(() => FillNoticeClicked?.Invoke(this, new NoticeClickedEventArgs(_originalEmail, step, diag)));
    }

    private void RaiseStillWaiting(string kind, string step)
    {
        Raise(() => FillStillWaiting?.Invoke(this, new FillStillWaitingEventArgs(_originalEmail, kind, step)));
    }

    private void RaiseCodePut(bool ok, int attempt)
    {
        Raise(() => TwoFactorCodePut?.Invoke(this, new TwoFactorCodePutEventArgs(_originalEmail, ok, attempt)));
    }

    private void RaiseTwoFactorStalled(string url)
    {
        Raise(() => TwoFactorStalled?.Invoke(this, new TwoFactorStalledEventArgs(_originalEmail, url)));
    }

    private void RaiseTwoFactorNoAdvanceButton(string step)
    {
        Raise(() => TwoFactorNoAdvanceButton?.Invoke(this, new TwoFactorNoAdvanceButtonEventArgs(_originalEmail, step)));
    }

    private void RaiseTwoFactorDiag(string diag)
    {
        Raise(() => TwoFactorDiag?.Invoke(this, new TwoFactorDiagEventArgs(_originalEmail, diag)));
    }

    private void RaiseTwoFactorReauth(string action)
    {
        Raise(() => TwoFactorReauth?.Invoke(this, new TwoFactorReauthEventArgs(_originalEmail, action)));
    }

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
    // proxyUser/proxyPass (v0.27, Item 4-CDP, optional): when
    // supplied on a Chromium launch, the CDP Fetch domain answers
    // the proxy-auth challenge itself (no Chrome "Sign in" dialog).
    // On Firefox they are stored only so the launch can log the
    // guidance that BiDi cannot answer proxy auth — use the
    // Extension method for Firefox + auth proxy. The credentials
    // NEVER appear in a log, detail or exception.
    // Firefox (v0.27, Item 1): launches on a FRESH temp profile
    // (never the account's persistent dir) and attaches over BiDi
    // when it answers first, else CDP /json as before.
    // Throws InvalidOperationException with a plain message on failure;
    // the caller shows it (same as the extension launch path). For
    // Firefox the caller (MainWindow.OpenAccountAsync) falls back to
    // the Extension method automatically instead of failing (v0.15,
    // Task 8).
    // v0.44 (Item 10 — export 2FA Key / Recovery Code empty after a
    // taken retry): _originalEmail is the email this session was
    // LAUNCHED with, but a taken username retried with a free variant
    // changes the real account — the account is saved, the 2FA wizard
    // is queued and the export reads under the EFFECTIVE email, while
    // every event this driver raised (TwoFactorKeyFound,
    // TwoFactorRecoveryCodeFound, TwoFactorCompleted) still carried
    // the ORIGINAL email. The key / recovery code were saved under a
    // Credential Manager target no export ever reads, so the columns
    // came out empty even when the wizard HAD captured both secrets.
    // Call this the moment the rename is known (FillUsernameAccepted)
    // and again when the 2FA wizard is wired (the target email there
    // is authoritative) — after that, every event carries the email
    // the account + export use. Empty / whitespace is ignored: the
    // launch email is never blanked out by a bad call.
    public void UpdateEmail(string email)
    {
        if (!string.IsNullOrWhiteSpace(email)) _originalEmail = email.Trim();
    }

    public async Task LaunchAsync(string browserKind, string profileDir, string url,
        BrowserFillData fill, string originalEmail, string? proxyArg = null,
        string? proxyUser = null, string? proxyPass = null)
    {
        _uiCtx = SynchronizationContext.Current;
        _proxyUser = proxyUser;
        _proxyPass = proxyPass;
        var browsers = new BrowserService().DetectInstalled();
        var browser = browsers.FirstOrDefault(b => b.Kind.Equals(browserKind, StringComparison.OrdinalIgnoreCase)
                      || b.Name.Equals(browserKind, StringComparison.OrdinalIgnoreCase))
                      ?? browsers.FirstOrDefault();
        if (browser == null)
            throw new InvalidOperationException("No browser is installed. Install one, or use the built-in browser.");
        BrowserKind = browser.Kind;
        _fill = fill;
        _originalEmail = originalEmail;
        _currentUsername = fill.Username ?? "";
        _baseUsername = _currentUsername;
        // v0.37 (Item 2): a bulk row retried after taken-exhaustion
        // restarts in retry mode — a FRESH bare variant (attempt 1 of
        // a new budget), never the known-taken username FULL again.
        if (fill.TakenAttempts > 0)
        {
            _takenAttempts = 1;
            var seedVariant = MakeVariant(_baseUsername, 1, fill.FirstName, fill.LastName);
            _currentUsername = seedVariant;
            _forceEmail = seedVariant;
            fill.Username = seedVariant;
            fill.Email = seedVariant + "@outlook.com";
        }
        // v0.27 (Item 1b): Firefox never touches the account's
        // persistent profile dir — its temp dir is created per
        // launch inside LaunchAttemptAsync. Creating the account
        // dir here would leave an empty dir behind for nothing.
        // v0.38: same for an alias launch (DuckDuckGo) — its CEF
        // engine ignores --user-data-dir, so the account dir would
        // stay empty forever.
        if (!browser.Kind.Equals("Firefox", StringComparison.OrdinalIgnoreCase)
            && !BrowserService.IsAliasLaunchedBrowser(browser.Kind))
            Directory.CreateDirectory(profileDir);
        FirefoxAuthProxyNeedsExtension = FirefoxAuthProxyNeedsExtensionFor(browser.Kind, proxyUser, proxyPass);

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
                wsUrl = await LaunchAttemptAsync(browser, profileDir, url, proxyArg, proxyUser, proxyPass);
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
            if (lastError != null)
            {
                LastAttachStage = lastError.Stage;
                LastAttachDetail = lastError.Detail;
                LastAttachTrace = lastError.Trace;
            }
            // v0.38: per-browser failure text (BuildAttachFailureMessage)
            // — DuckDuckGo never gets the "another copy already
            // running" guess; its launcher exits by design.
            throw new InvalidOperationException(BuildAttachFailureMessage(browser.Kind, lastError!.Message, retried), lastError);
        }

        try
        {
            await ConnectAndNavigateAsync(wsUrl, url);
        }
        catch (Exception ex)
        {
            await StopAsync();
            throw new InvalidOperationException("Could not attach to the browser (CDP): " + ex.Message, ex);
        }

        _cts = new CancellationTokenSource();
        _fillTask = RunFillLoopAsync(_cts.Token);
    }

    // Connects the CDP WebSocket and runs Page.enable + Page.navigate.
    // Split out of LaunchAsync (v0.17, Task 3) so the WebSocket stage
    // has its own named failure — and so the attach-stage test can
    // drive it against a dead endpoint on Linux (no browser needed).
    // v0.27 (Item 1): when discovery answered over BiDi, this
    // branches to ConnectBidiAsync instead (same stages, same
    // Attached outcome). v0.27 (Item 4-CDP): the persistent receive
    // loop starts BEFORE the first command, so Fetch.authRequired
    // events can be answered while commands are in flight.
    private async Task ConnectAndNavigateAsync(string wsUrl, string url)
    {
        if (string.Equals(_discoveredTransport, TransportBidi, StringComparison.OrdinalIgnoreCase))
        {
            await ConnectBidiAsync(wsUrl, url);
            return;
        }
        // v0.56 (Vivaldi live error 2026-12-15): the handshake walks
        // page-target CANDIDATES instead of betting the launch on
        // one target. Discovery's pick goes first, then a fresh
        // /json/list re-read adds any other real page targets
        // (internal browser-UI pages are never candidates — see
        // PickPageTargetCandidates). Page.enable gets 5 s, not
        // 30 s: a target that never answers it (Vivaldi's UI page
        // did exactly that) falls through to the next candidate in
        // seconds. If every candidate's Page.enable stays silent
        // but a WebSocket did connect, one degraded attempt attaches
        // WITHOUT Page.enable — it only turns on Page events, and
        // DispatchMessage ignores those; Page.navigate +
        // Runtime.evaluate (the fill engine) do not need it.
        var candidates = new List<string> { wsUrl };
        foreach (var fresh in await FetchFreshPageCandidatesAsync())
            if (!candidates.Contains(fresh)) candidates.Add(fresh);
        if (candidates.Count > 3) candidates = candidates.Take(3).ToList();

        string? firstConnectError = null;
        string? lastHandshakeError = null;
        string? firstConnectedCandidate = null;
        foreach (var candidate in candidates)
        {
            var (ok, error, connected) = await TryHandshakeCandidateAsync(candidate, url, requirePageEnable: true);
            if (ok)
            {
                LastAttachStage = AttachStage.Attached;
                LastAttachDetail = candidates.IndexOf(candidate) == 0
                    ? "attached over CDP"
                    : "attached over CDP (page target " + (candidates.IndexOf(candidate) + 1) + " of " + candidates.Count + " — earlier target(s) never answered Page.enable)";
                LastAttachTrace = "";
                return;
            }
            if (connected)
            {
                firstConnectedCandidate ??= candidate;
                lastHandshakeError = error;
            }
            else firstConnectError ??= error;
        }
        if (firstConnectedCandidate != null)
        {
            var (ok, error, _) = await TryHandshakeCandidateAsync(firstConnectedCandidate, url, requirePageEnable: false);
            if (ok)
            {
                LastAttachStage = AttachStage.Attached;
                LastAttachDetail = "attached over CDP without Page.enable (the browser never answered it — Page events are not used by the fill engine)";
                LastAttachTrace = "";
                return;
            }
            lastHandshakeError = error;
        }
        LastAttachStage = AttachStage.WebSocket;
        if (firstConnectedCandidate == null)
        {
            // No candidate's WebSocket even connected — keep the
            // exact pre-v0.56 wording for this failure.
            LastAttachDetail = "WebSocket connect to " + wsUrl + " failed: " + RedactProxyCredentials(firstConnectError ?? "unknown error");
            throw new InvalidOperationException("Stage: " + AttachStage.WebSocket + " — " + LastAttachDetail);
        }
        LastAttachDetail = "CDP handshake failed after the WebSocket connected: "
            + RedactProxyCredentials(lastHandshakeError ?? "unknown error")
            + " (tried " + candidates.Count + " page target(s))";
        throw new InvalidOperationException("Stage: " + AttachStage.WebSocket + " — " + LastAttachDetail);
    }

    // v0.56: one handshake attempt against one page target —
    // connect (10 s cap; the old code waited forever), Page.enable
    // (5 s, unless degraded), Fetch.enable for proxy auth,
    // Page.navigate (10 s). Returns (attached, error, wsConnected)
    // and NEVER throws: the caller decides between the next
    // candidate, the degraded attempt, and the failure dialog. On
    // failure the socket + receive loop are fully torn down so the
    // next candidate starts clean (StartReceiveLoop no-ops while a
    // previous loop still runs, and a late loop exit faults ALL
    // pending commands — teardown awaits it first).
    private async Task<(bool Ok, string? Error, bool Connected)> TryHandshakeCandidateAsync(
        string candidateWsUrl, string url, bool requirePageEnable)
    {
        _ws = new ClientWebSocket();
        try
        {
            using var connectCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await _ws.ConnectAsync(new Uri(candidateWsUrl), connectCts.Token);
        }
        catch (Exception ex)
        {
            await TeardownCandidateSocketAsync();
            return (false, ex.Message, false);
        }
        StartReceiveLoop();
        try
        {
            if (requirePageEnable)
                await SendCommandAsync("Page.enable", null, timeoutSeconds: 5);
            // v0.27 (Item 4-CDP): Chromium + proxy credentials — the
            // Fetch domain answers the proxy-auth challenge itself
            // (Fetch.continueWithAuth, ProvideCredentials) instead
            // of Chrome showing its own "Sign in" dialog. No
            // patterns: only auth challenges are reported, normal
            // requests are never paused by this.
            if (HasProxyCredentials && !BrowserKind.Equals("Firefox", StringComparison.OrdinalIgnoreCase))
            {
                using var fetchDoc = JsonDocument.Parse(JsonSerializer.Serialize(new { handleAuthRequests = true }));
                await SendCommandAsync("Fetch.enable", fetchDoc.RootElement, timeoutSeconds: 5);
            }
            using var navDoc = JsonDocument.Parse(JsonSerializer.Serialize(new { url }));
            await SendCommandAsync("Page.navigate", navDoc.RootElement, timeoutSeconds: 10);
            return (true, null, true);
        }
        catch (Exception ex)
        {
            await TeardownCandidateSocketAsync();
            return (false, ex.Message, true);
        }
    }

    // v0.56: full socket teardown between handshake candidates —
    // cancel + await the receive loop (its finally faults pending
    // commands; that must land BEFORE the next candidate registers
    // any), then dispose the socket.
    private async Task TeardownCandidateSocketAsync()
    {
        try { _receiveCts?.Cancel(); } catch { }
        try { if (_receiveTask != null) await _receiveTask.WaitAsync(TimeSpan.FromSeconds(1)); } catch { }
        _receiveTask = null;
        FaultPendingCommands(new InvalidOperationException("The browser session was stopped."));
        try { _ws?.Dispose(); } catch { }
        _ws = null;
    }

    // v0.56: fresh usable page-target candidates from /json/list
    // for the handshake fallback. Best-effort: any failure (port
    // gone, bad shape) yields an empty list and the handshake
    // simply tries discovery's pick alone, as before.
    private async Task<List<string>> FetchFreshPageCandidatesAsync()
    {
        try
        {
            if (_http == null || Port <= 0) return new List<string>();
            using var res = await _http.GetAsync($"http://127.0.0.1:{Port}/json/list");
            if (!res.IsSuccessStatusCode) return new List<string>();
            var body = await res.Content.ReadAsStringAsync();
            return PickPageTargetCandidates(body, out _);
        }
        catch { return new List<string>(); }
    }

    // v0.27 (Item 1): the BiDi connect — reuses the socket + session
    // the discovery probe already opened (session.new done there),
    // starts the receive loop, finds the page browsing context with
    // browsingContext.getTree and navigates it with
    // browsingContext.navigate. The fill driver then runs over
    // script.evaluate (see EvaluateAsync) — the SAME script and the
    // SAME result JSON as the CDP path.
    private async Task ConnectBidiAsync(string wsUrl, string url)
    {
        if (_bidiWs == null)
        {
            var probed = await TryProbeBidiAsync(wsUrl);
            if (probed == null)
            {
                LastAttachStage = AttachStage.WebSocket;
                LastAttachDetail = "WebDriver BiDi websocket at " + wsUrl + " did not answer session.new.";
                throw new InvalidOperationException("Stage: " + AttachStage.WebSocket + " — " + LastAttachDetail);
            }
            _bidiWs = probed.Value.Ws;
            _bidiSessionId = probed.Value.SessionId;
        }
        _ws = _bidiWs;
        _bidiWs = null;
        StartReceiveLoop();
        try
        {
            using var treeDoc = JsonDocument.Parse("{}");
            var tree = await SendBidiCommandAsync("browsingContext.getTree", treeDoc.RootElement);
            if (!TryPickBidiContext(tree, out var contextId, out var ctxDetail))
                throw new InvalidOperationException("BiDi browsingContext.getTree returned no page context: " + ctxDetail);
            _bidiContextId = contextId;
            using var navDoc = JsonDocument.Parse(JsonSerializer.Serialize(new { context = contextId, url, wait = "none" }));
            await SendBidiCommandAsync("browsingContext.navigate", navDoc.RootElement);
        }
        catch (Exception ex)
        {
            LastAttachStage = AttachStage.WebSocket;
            LastAttachDetail = "BiDi handshake failed after the WebSocket connected: " + RedactProxyCredentials(ex.Message);
            throw new InvalidOperationException("Stage: " + AttachStage.WebSocket + " — " + LastAttachDetail, ex);
        }
        LastAttachStage = AttachStage.Attached;
        LastAttachDetail = "attached over WebDriver BiDi";
        LastAttachTrace = "";
    }

    // v0.27 (Item 1): one BiDi probe — connect to the websocket URL
    // Firefox announced in stderr and run session.new against it.
    // Returns the open socket + session id when BiDi answers, null
    // when it does not (connect refused, timeout, error reply).
    // The socket is left OPEN for ConnectBidiAsync to reuse; the
    // caller disposes it on failure. Inline receive here — the
    // persistent loop has not started yet.
    // v0.41: the URL is normalized to the /session path first
    // (however it reached us), and a definitive handshake
    // rejection (HTTP 404/403) is recorded in
    // _bidiHandshakeRejected so discovery fails fast instead of
    // re-probing a dead path for 60 s.
    private async Task<(ClientWebSocket Ws, string SessionId)?> TryProbeBidiAsync(string bidiUrl)
    {
        bidiUrl = NormalizeBidiUrl(bidiUrl);
        var ws = new ClientWebSocket();
        try
        {
            using var connectCts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await ws.ConnectAsync(new Uri(bidiUrl), connectCts.Token);
            var id = Interlocked.Increment(ref _nextId);
            var payload = Encoding.UTF8.GetBytes("{\"id\":" + id + ",\"method\":\"session.new\",\"params\":{\"capabilities\":{}}}");
            await ws.SendAsync(payload, WebSocketMessageType.Text, true, CancellationToken.None);
            using var recvCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var text = await ReceiveOneTextMessageAsync(ws, recvCts.Token);
            if (text == null) { ws.Dispose(); return null; }
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String && t.GetString() == "error")
            { ws.Dispose(); return null; }
            if (!root.TryGetProperty("result", out var res)
                || !res.TryGetProperty("sessionId", out var sid)
                || sid.ValueKind != JsonValueKind.String
                || string.IsNullOrEmpty(sid.GetString()))
            { ws.Dispose(); return null; }
            return (ws, sid.GetString()!);
        }
        catch (Exception ex)
        {
            var msg = ex.Message ?? "";
            if (msg.Contains("404", StringComparison.Ordinal) || msg.Contains("403", StringComparison.Ordinal))
            {
                _bidiHandshakeRejected = true;
                _bidiHandshakeRejectDetail = "WebSocket handshake rejected (" + (msg.Contains("404", StringComparison.Ordinal) ? "HTTP 404" : "HTTP 403") + ") at " + bidiUrl;
            }
            try { ws.Dispose(); } catch { } return null;
        }
    }

    // Reads ONE complete text message off a websocket (fragmented
    // frames joined). Null on close / timeout / cancellation — the
    // caller treats that as "did not answer".
    private static async Task<string?> ReceiveOneTextMessageAsync(ClientWebSocket ws, CancellationToken ct)
    {
        try
        {
            var buf = new byte[65536];
            using var acc = new MemoryStream();
            WebSocketReceiveResult r;
            do
            {
                r = await ws.ReceiveAsync(buf, ct);
                if (r.MessageType == WebSocketMessageType.Close) return null;
                if (r.MessageType == WebSocketMessageType.Text) acc.Write(buf, 0, r.Count);
            } while (!r.EndOfMessage);
            return Encoding.UTF8.GetString(acc.ToArray());
        }
        catch { return null; }
    }

    // One launch attempt: allocate a reserved port and start the
    // browser under the port lock (v0.15, Task 9 — allocation and
    // start must not interleave across parallel windows), then
    // discover the page WebSocket URL. On failure the attempt
    // cleans up after itself (StopAsync) and throws
    // AttachFailedException so LaunchAsync can decide on a retry.
    private async Task<string> LaunchAttemptAsync(BrowserService.InstalledBrowser browser, string profileDir, string url, string? proxyArg, string? proxyUser = null, string? proxyPass = null)
    {
        var attemptId = ++_attemptId;
        _discoveredTransport = TransportCdp;
        _bidiWsUrl = null;
        _bidiSessionId = "";
        _bidiContextId = null;
        _bidiListeningNoted = false;
        _lastBidiProbe = DateTime.MinValue;
        _bidiHandshakeRejected = false;
        _bidiHandshakeRejectDetail = "";
        _isFirefoxTempProfile = false;
        _firefoxTempProfileDir = "";
        var isFirefox = browser.Kind.Equals("Firefox", StringComparison.OrdinalIgnoreCase);
        // v0.27 (Item 1a): detect an already-running Firefox BEFORE
        // the launch — a count only, logged in the discovery trace.
        // The launch itself can never be swallowed: temp profile
        // (below) + -no-remote.
        if (isFirefox)
        {
            _firefoxAlreadyRunningCount = CountRunningFirefoxProcesses();
            _firefoxAlreadyRunning = _firefoxAlreadyRunningCount > 0;
        }
        else
        {
            _firefoxAlreadyRunning = false;
            _firefoxAlreadyRunningCount = 0;
        }
        // v0.38: detect an already-running DuckDuckGo BEFORE the
        // launch — same pattern, same reason: a running DuckDuckGo
        // was started WITHOUT a debugging port, so the alias
        // activation is handed to it and no port will open. The
        // count is logged in the discovery trace and drives the
        // fast-fail there.
        var isAliasLaunch = BrowserService.IsAliasLaunchedBrowser(browser.Kind);
        if (isAliasLaunch)
        {
            _duckDuckGoAlreadyRunningCount = CountRunningDuckDuckGoProcesses();
            _duckDuckGoAlreadyRunning = _duckDuckGoAlreadyRunningCount > 0;
        }
        else
        {
            _duckDuckGoAlreadyRunning = false;
            _duckDuckGoAlreadyRunningCount = 0;
        }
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
            // v0.41 (Item G): Firefox launches run on the account's
            // PERSISTENT profile dir (same lock-probe resolution as
            // Chromium) — the old throwaway profile per launch
            // DELETED the sign-in on stop. A live holder gets a
            // suffixed dir from the resolver, never a temp dir.
            // The first-run + proxy prefs go into the resolved dir.
            // Chromium keeps the resolved per-window dir as before.
            if (isFirefox)
            {
                // v0.41 (Item G): Firefox creation runs on the
                // account's PERSISTENT profile dir (same as Chromium).
                // The old temp profile (%TEMP%\OAM-Firefox-<guid>)
                // was DELETED on stop, so the sign-in made during
                // creation was destroyed with it and the dashboard
                // reopen asked for login again. The lock probe below
                // resolves a live holder to a suffixed dir, exactly
                // like Chromium — the persistent dir is OAM-owned,
                // never the user's default Firefox profile, so no
                // conflict with their own Firefox.
                attemptDir = ResolveLaunchProfileDirLocked(profileDir, out var liveLocked, out var staleCleared);
                _isFirefoxTempProfile = false;
                _firefoxTempProfileDir = "";
                _profileDirWasLiveLocked = liveLocked;
                _profileDirStaleCleared = staleCleared;
                _profileDir = attemptDir;
            }
            else if (isAliasLaunch)
            {
                // v0.38: DuckDuckGo has NO per-account profile dir to
                // reserve — its CEF engine ignores --user-data-dir
                // and always runs on its own single profile. No lock
                // probe, no suffixed dir; the requested dir is kept
                // only so EffectiveProfileDir / logging stay sane.
                attemptDir = profileDir;
                _profileDirWasLiveLocked = false;
                _profileDirStaleCleared = false;
                _profileDir = attemptDir;
            }
            else
            {
                // v0.18 (Item 1): resolve the dir with a real lock probe —
                // a stale parent.lock (killed process) is cleared and the
                // launch goes ahead; a LIVE holder gets a fresh dir. The
                // probe outcome is kept for the failure detail.
                attemptDir = ResolveLaunchProfileDirLocked(profileDir, out var liveLocked, out var staleCleared);
                _profileDirWasLiveLocked = liveLocked;
                _profileDirStaleCleared = staleCleared;
                _profileDir = attemptDir;
            }
            // v0.21 (Item 2): Firefox first-run prefs (user.js) in the
            // reserved dir before the launch — same suppression as the
            // extension path. Chromium gets the first-run flags in
            // its args below (between --user-data-dir and the port,
            // so the pinned substrings in check-cdp.ps1 still match).
            // v0.25 (Item 12): Firefox proxy prefs too (user.js) —
            // Firefox has no --proxy-server flag.
            if (browser.Kind.Equals("Firefox", StringComparison.OrdinalIgnoreCase)) { BrowserService.WriteFirefoxFirstRunPrefs(attemptDir); BrowserService.WriteFirefoxProxyPrefs(attemptDir, proxyArg); }
            var args = browser.Kind switch
            {
                "Firefox" => $"-no-remote -profile \"{attemptDir}\" --remote-debugging-port={Port}{BrowserService.FirefoxMobileSizeFlags} -new-window \"{url}\"",
                // v0.38: DuckDuckGo — ONLY what its CEF engine knows
                // (BuildDuckDuckGoLaunchArgs: debugging port + bare
                // URL + proxy; NO --user-data-dir / --new-window).
                _ when isAliasLaunch => BuildDuckDuckGoLaunchArgs(Port, url, proxyArg),
                _ => $"--user-data-dir=\"{attemptDir}\"{BrowserService.ChromiumMobileSizeFlags}{BrowserService.ChromiumFirstRunFlags} --remote-debugging-port={Port} --new-window \"{url}\"{proxy}"
            };
            // v0.43 (Item 12): keep the exact args for the trace.
            _lastLaunchArgs = args;
            // v0.18 (Item 1): capture stderr — Firefox may print its
            // own reason for an early exit there. Diagnostic only.
            var psi = new ProcessStartInfo(browser.ExePath, args) { UseShellExecute = false, RedirectStandardError = true };
            try { proc = StartBrowserProcess(psi); }
            catch { ReleaseProfileDir(attemptDir); throw; }
        }
        Process = proc;
        // v0.18 (Item 1): drain stderr (capped) for the failure detail.
        var attemptStderr = new StringBuilder();
        try
        {
            proc.ErrorDataReceived += (_, e) =>
            {
                if (e.Data == null) return;
                // v0.27 (Item 1): Firefox announces its BiDi websocket
                // on stderr ("WebDriver BiDi listening on ws://...") —
                // parse it out here so discovery can poll it directly.
                if (TryParseBidiUrl(e.Data, out var bidiUrl))
                {
                    lock (_stderrLock) { _bidiWsUrl ??= bidiUrl; }
                }
                lock (_stderrLock) { if (attemptStderr.Length < 2000) attemptStderr.AppendLine(e.Data); }
            };
            proc.BeginErrorReadLine();
        }
        catch { /* stderr is diagnostic only — never break the launch */ }
        _lastStderr = attemptStderr;
        // The port + profile dir belong to THIS attempt: capture them
        // for the exit handler — both are reassigned on a retry, so
        // the handler must not release the retry's reservations.
        // The attempt-id guard covers the same race from the other
        // side: a killed attempt's exit event can fire after the
        // retry already re-reserved the same port/dir.
        var attemptPort = Port;
        proc.EnableRaisingEvents = true;
        proc.Exited += (_, _) => { if (attemptId == _attemptId) { ReleasePort(attemptPort); ReleaseProfileDir(attemptDir); if (_isFirefoxTempProfile) TryDeleteFirefoxTempProfileDir(_firefoxTempProfileDir); } try { _cts?.Cancel(); } catch { } Raise(() => Exited?.Invoke(this, EventArgs.Empty)); };

        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        try { return await DiscoverWebSocketUrlAsync(browser.Kind); }
        catch (AttachFailedException)
        {
            // Already carries its stage + detail + trace — pass it
            // through untouched so LaunchAsync can report it.
            await StopAsync();
            throw;
        }
        catch (Exception ex)
        {
            var alive = Process is { HasExited: false };
            await StopAsync();
            throw new AttachFailedException(AttachStage.JsonEndpoint, ex.Message, "", alive, ex);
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
            // A null start is a Launch-stage failure too (not a
            // discovery failure) — throw the staged exception
            // directly so the attempt catch passes it through.
            started = Process.Start(psi) ?? throw new AttachFailedException(AttachStage.Launch, "The browser process did not start.", "", processStillRunning: false);
            return started;
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            throw new AttachFailedException(AttachStage.Launch, "Browser launch failed: " + ex.Message, "", processStillRunning: false, ex);
        }
        finally
        {
            if (started == null) { ReleasePort(Port); Port = 0; }
        }
    }

    // True when something is listening on the loopback port (v0.17,
    // Task 3): a bare TCP connect, no HTTP. Discovery waits for this
    // FIRST and only then asks /json/list — so "port never opened"
    // and "port open but the endpoint never answered" are different
    // stages instead of one generic timeout.
    private static async Task<bool> IsPortListeningAsync(int port)
    {
        try
        {
            using var client = new TcpClient();
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
            await client.ConnectAsync(IPAddress.Loopback, port, cts.Token);
            return true;
        }
        catch { return false; }
    }

    // v0.56 (Vivaldi live error 2026-12-15): is this target URL one
    // of the browser's OWN internal pages, never a real web tab?
    // Vivaldi's whole UI is an HTML page (vivaldi:// / a
    // chrome-extension:// UI page) listed as type "page" — often
    // FIRST in /json/list. The old picker took the first page
    // target, attached to the Vivaldi UI, and Page.enable never
    // replied there: 30 s dead wait, then "Browser launch failed".
    // Internal pages are never attach candidates. about:blank IS a
    // real navigable tab (the usual fresh-profile first tab) and
    // stays usable; a missing/empty URL (Firefox tolerance shape)
    // is not internal either. Pure + public for the attach test.
    public static bool IsInternalPageUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        var u = url.Trim();
        if (u.Equals("about:blank", StringComparison.OrdinalIgnoreCase)) return false;
        foreach (var scheme in new[]
        {
            "vivaldi:", "chrome:", "chrome-untrusted:", "chrome-extension:",
            "devtools:", "edge:", "brave:", "opera:", "about:", "view-source:",
        })
        {
            if (u.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    // All usable page-target WebSocket URLs in a /json/list body,
    // in list order, internal browser-UI pages excluded (v0.56).
    // The connect handshake walks this list: a target that never
    // answers Page.enable falls through to the next candidate
    // instead of killing the launch. Detail names the shape/counts
    // exactly like TryPickPageTarget always has. Pure + public.
    public static List<string> PickPageTargetCandidates(string jsonBody, out string detail)
    {
        var candidates = new List<string>();
        if (string.IsNullOrWhiteSpace(jsonBody))
        {
            detail = "/json/list answered with an empty body";
            return candidates;
        }
        JsonElement root;
        try
        {
            using var doc = JsonDocument.Parse(jsonBody);
            root = doc.RootElement.Clone();
        }
        catch (JsonException ex)
        {
            detail = "/json/list answered with an unparsable body (" + ex.Message + ")";
            return candidates;
        }
        JsonElement targets = default;
        var isArray = false;
        if (root.ValueKind == JsonValueKind.Array) { targets = root; isArray = true; }
        else if (root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty("targets", out var t) && t.ValueKind == JsonValueKind.Array)
        {
            targets = t; isArray = true;
        }
        if (!isArray)
        {
            detail = "/json/list answered with an unexpected shape (" + root.ValueKind + " — expected an array, or an object with a \"targets\" array)";
            return candidates;
        }
        var targetCount = 0;
        var pageCount = 0;
        var internalCount = 0;
        foreach (var target in targets.EnumerateArray())
        {
            targetCount++;
            var hasType = target.TryGetProperty("type", out var ty);
            var isPage = (hasType && ty.ValueKind == JsonValueKind.String && ty.GetString() == "page")
                || (!hasType && target.TryGetProperty("webSocketDebuggerUrl", out _));
            if (!isPage) continue;
            pageCount++;
            var url = target.TryGetProperty("url", out var uu) && uu.ValueKind == JsonValueKind.String
                ? uu.GetString() : null;
            if (IsInternalPageUrl(url)) { internalCount++; continue; }
            if (target.TryGetProperty("webSocketDebuggerUrl", out var w)
                && w.ValueKind == JsonValueKind.String
                && !string.IsNullOrEmpty(w.GetString()))
            {
                candidates.Add(w.GetString()!);
            }
        }
        detail = candidates.Count > 0
            ? targetCount + " target(s), " + pageCount + " page target(s)"
                + (internalCount > 0 ? ", " + internalCount + " internal page(s) skipped" : "")
            : targetCount == 0
                ? "/json/list answered with 0 targets"
                : pageCount == 0
                    ? "/json/list answered with " + targetCount + " target(s), 0 page targets"
                    : internalCount == pageCount
                        ? "/json/list answered with " + pageCount + " page target(s), all internal browser pages (e.g. vivaldi://) — no real web page target yet"
                        : "/json/list answered with " + pageCount + " page target(s), none with a webSocketDebuggerUrl";
        return candidates;
    }

    // Picks the page target out of a /json/list body. Pure + public
    // so the attach-stage test can drive it against stub bodies on
    // Linux (no browser needed). Firefox's /json shape is tolerated:
    // the body may be a bare array (Chrome/Edge) or an object with a
    // "targets" array, and a target counts as a page when its type
    // is "page" OR when it has no "type" but carries a
    // webSocketDebuggerUrl. Returns false with a detail naming the
    // shape when nothing usable is there — never throws on a bad
    // shape, so a wrong shape is a reported stage, not a crash.
    // v0.56: the FIRST USABLE candidate wins — internal browser-UI
    // pages (Vivaldi) are skipped, never attached (see
    // IsInternalPageUrl); only-internal lists report false so
    // discovery keeps polling / creates a real tab.
    public static bool TryPickPageTarget(string jsonBody, out string? webSocketUrl, out string detail)
    {
        var candidates = PickPageTargetCandidates(jsonBody, out detail);
        webSocketUrl = candidates.Count > 0 ? candidates[0] : null;
        return webSocketUrl != null;
    }

    // Discovers the page WebSocket URL, naming the exact stage it
    // stops at (v0.17, Task 3). Order: process alive? -> TCP port
    // listening? -> /json/list answers? -> targets usable? Each
    // transition is timed into the trace, so the failure message
    // reads like "3.2s PortListening ... 15.0s FirstRunStall" and
    // the next Firefox report needs no guessing.
    private async Task<string> DiscoverWebSocketUrlAsync(string kind)
    {
        var isFirefox = kind.Equals("Firefox", StringComparison.OrdinalIgnoreCase);
        // v0.38: an alias launch (DuckDuckGo) — the Store alias exits
        // at once by design, so the discovery loop must never treat
        // its exit as the browser closing.
        var isAliasLaunch = BrowserService.IsAliasLaunchedBrowser(kind);
        var timeout = isFirefox ? FirefoxDiscoveryTimeout : ChromiumDiscoveryTimeout;
        var deadline = DateTime.UtcNow + timeout;
        var startedAt = DateTime.UtcNow;
        var trace = new List<string>();
        void Note(string stage) => trace.Add($"{(DateTime.UtcNow - startedAt).TotalSeconds:0.0}s {stage}");
        Note(AttachStage.Launch + ": process started (pid " + (Process?.Id.ToString() ?? "?") + ", port " + Port + ")");
        // v0.27 (Item 1a): an already-running Firefox is a proven
        // fact in the trace — and the launch cannot be swallowed by
        // it (persistent profile + -no-remote, see LaunchAttempt;
        // v0.42: the temp-profile wording was stale since v0.41).
        if (isFirefox && _firefoxAlreadyRunning)
            Note("FirefoxAlreadyRunning: " + _firefoxAlreadyRunningCount + " firefox.exe process(es) already running — launch uses a persistent profile + -no-remote, so it cannot be swallowed");
        // v0.38: the alias fact belongs in the trace too — the alias
        // exit is NOT a failure, and an already-running DuckDuckGo
        // is the one case where no port can ever open.
        if (isAliasLaunch)
            Note("AliasLauncher: DuckDuckGo is launched through its Store execution alias — the alias exits at once by design and forwards its args to the real browser; the debugging port is polled until the deadline, the launcher exit is NOT a failure");
        // v0.43 (Item 12): the exact args the alias got — so the next
        // live report shows what was actually passed (port, URL,
        // proxy). No credentials: the proxy arg carries host:port
        // only (credentials live in Windows Credential Manager).
        if (isAliasLaunch && !string.IsNullOrEmpty(_lastLaunchArgs))
            Note("AliasArgs: " + _lastLaunchArgs);
        if (isAliasLaunch && _duckDuckGoAlreadyRunning)
            Note("DuckDuckGoAlreadyRunning: " + _duckDuckGoAlreadyRunningCount + " DDG/DuckDuckGo process(es) already running — a running DuckDuckGo was started without a debugging port, so this launch is handed to it and no port will open unless it closes first");
        // v0.27 (Item 4-CDP): Firefox + auth proxy has no BiDi/CDP
        // answer for the challenge — plain guidance in the trace.
        if (isFirefox && FirefoxAuthProxyNeedsExtension)
            Note("FirefoxAuthProxy: BiDi has no proxy-auth challenge API — Firefox + an authenticated proxy should use the Extension method");
        var portListening = false;
        var jsonAnswered = false;
        var lastTargetsDetail = "";
        // v0.56 (Vivaldi): /json/list answering with ONLY internal
        // browser-UI page targets means the browser is up but no
        // real tab exists yet (Vivaldi start page / welcome, or the
        // --new-window tab never materialised). After a short grace
        // for the real tab to appear on its own, ask the browser to
        // create one (PUT /json/new) instead of polling a list that
        // can never yield a usable target until the deadline.
        var internalOnlySince = (DateTime?)null;
        var createTargetAttempts = 0;
        var lastCreateTargetAttempt = DateTime.MinValue;
        string? lastError = null;
        DateTime? exitedNoticedAt = null;
        var stallNoted = false;
        while (DateTime.UtcNow < deadline)
        {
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
                if (isAliasLaunch)
                {
                    // v0.38: the alias launcher exits at once BY
                    // DESIGN — its exit proves nothing about the real
                    // browser, so discovery NEVER fails on it here;
                    // the port keeps being polled until the deadline.
                    // EXCEPTION: a DuckDuckGo that was ALREADY
                    // running swallows the activation (single
                    // instance, started without a debugging port) —
                    // if the port stays silent past the short grace,
                    // fail fast with that exact reason instead of
                    // burning the whole 30 s. A port that opens in
                    // time still attaches (portListening guard).
                    if (!portListening && AliasLaunchShouldFailFast(_duckDuckGoAlreadyRunning, DateTime.UtcNow - exitedNoticedAt.Value))
                    {
                        var ddgHint = " DuckDuckGo was already running when this launch started (" + _duckDuckGoAlreadyRunningCount + " DDG/DuckDuckGo process(es)) — the running copy was started without a debugging port, so this launch was handed to it and no port opened. Close all DuckDuckGo windows (and any background DDG.exe in Task Manager) and try again.";
                        var ddgDetail = "The browser closed (exit code " + Process.ExitCode + ") before its debugging port answered." + ddgHint;
                        throw new AttachFailedException(AttachStage.ProcessExited, ddgDetail, string.Join(" -> ", trace), processStillRunning: false);
                    }
                    // Otherwise: not a failure yet — fall through
                    // and keep polling the port.
                }
                else if (DateTime.UtcNow - exitedNoticedAt.Value >= LauncherHandoffGrace)
                {
                    // v0.18 (Item 1): the hint names only what the
                    // pre-launch probe PROVED. The old text guessed
                    // "already in use" from a bare parent.lock file
                    // that a killed process leaves behind — and a
                    // launch that used a FRESH dir (live-locked
                    // requested profile) still showed it, blaming
                    // the wrong cause.
                    var hint = "";
                    if (isFirefox && _firefoxAlreadyRunning)
                        hint = " A Firefox window was already running when this launch started (" + _firefoxAlreadyRunningCount + " process(es)) — this launch used a persistent profile + -no-remote, so the running copy did not swallow it; the exit has another cause.";
                    else if (isFirefox && _profileDirWasLiveLocked)
                        hint = " The requested profile was already in use by a live Firefox window, so this launch used a fresh profile dir — the browser still closed, so the profile was not the cause.";
                    else if (isFirefox && _profileDirStaleCleared)
                        hint = " A stale profile lock from a killed Firefox was cleared before launch, so the profile itself was not the cause.";
                    else if (!isFirefox)
                        hint = " Another window for this account may already be using its browser profile — close that window and try again.";
                    // v0.27 (Item 1): BiDi announced itself but the
                    // session never answered — that is a proven
                    // fact, not a guess, and it belongs in the hint.
                    if (isFirefox && _bidiWsUrl != null)
                        hint += " WebDriver BiDi announced itself (" + _bidiWsUrl + ") but the session did not answer before the process exited.";
                    string stderrText;
                    lock (_stderrLock) { stderrText = _lastStderr.ToString().Trim(); }
                    if (!string.IsNullOrEmpty(stderrText))
                    {
                        if (stderrText.Length > 300) stderrText = stderrText.Substring(0, 300) + "…";
                        hint += " Browser stderr: " + stderrText;
                    }
                    var exitDetail = "The browser closed (exit code " + Process.ExitCode + ") before its debugging port answered." + hint;
                    throw new AttachFailedException(AttachStage.ProcessExited, exitDetail, string.Join(" -> ", trace), processStillRunning: false);
                }
            }
            else exitedNoticedAt = null;

            // v0.41: Firefox BiDi discovery — BiDi-first, /json
            // never polled (removed in Firefox 141, HTTP 404).
            // Two candidates, both normalized to the /session
            // path: (1) the DERIVED URL
            // ws://127.0.0.1:{Port}/session — probed as soon as
            // the TCP port listens, so discovery no longer depends
            // on stderr at all; (2) the URL Firefox announced on
            // stderr (same port, same path). Probed at most once
            // a second so a slow BiDi start does not spin the loop.
            string? bidiUrl = null;
            lock (_stderrLock) { bidiUrl = _bidiWsUrl; }
            if (isFirefox && bidiUrl != null && !_bidiListeningNoted)
            {
                _bidiListeningNoted = true;
                Note(AttachStage.BidiListening + ": " + bidiUrl);
            }

            // Stage 1: the TCP port must listen before anything is
            // asked — a refused connect and a silent endpoint are
            // not the same failure. (Firefox's BiDi server and
            // Chromium's /json server both live on this port.)
            if (!portListening && await IsPortListeningAsync(Port))
            {
                portListening = true;
                Note(AttachStage.PortListening + ": TCP port " + Port + " open");
            }

            if (isFirefox && portListening
                && DateTime.UtcNow - _lastBidiProbe >= TimeSpan.FromSeconds(1))
            {
                _lastBidiProbe = DateTime.UtcNow;
                // Candidate 1: the derived URL on our own port.
                var derivedBidiUrl = BuildFirefoxBidiUrl(Port);
                var probed = await TryProbeBidiAsync(derivedBidiUrl);
                var triedUrl = derivedBidiUrl;
                // Candidate 2: the stderr-announced URL, when it
                // differs (a duplicate announcement is not probed
                // twice in the same round).
                if (probed == null && bidiUrl != null
                    && !string.Equals(NormalizeBidiUrl(bidiUrl), derivedBidiUrl, StringComparison.OrdinalIgnoreCase))
                {
                    triedUrl = bidiUrl;
                    probed = await TryProbeBidiAsync(bidiUrl);
                }
                if (probed != null)
                {
                    _bidiWs = probed.Value.Ws;
                    _bidiSessionId = probed.Value.SessionId;
                    _discoveredTransport = TransportBidi;
                    Note(AttachStage.BidiSession + ": session.new answered on " + triedUrl);
                    return NormalizeBidiUrl(triedUrl);
                }
                // v0.41: a definitive handshake rejection is a
                // proven fact — fail fast with the BidiSession
                // stage instead of re-probing a dead path until
                // the deadline.
                if (_bidiHandshakeRejected)
                {
                    var rejectDetail = _bidiHandshakeRejectDetail + " — Firefox's WebDriver BiDi websocket lives at ws://127.0.0.1:" + Port + "/session; a 404 here means the remote agent is not serving BiDi on this port (wrong port, or a Firefox build without the remote agent).";
                    throw new AttachFailedException(AttachStage.BidiSession, rejectDetail, string.Join(" -> ", trace), Process is { HasExited: false });
                }
                lastError = "BiDi probe to " + triedUrl + " did not answer yet";
            }

            if (portListening)
            {
                // v0.41: Firefox NEVER polls /json/list — removed
                // in Firefox 141 (HTTP 404). Chromium only.
                if (!isFirefox)
                {
                    try
                    {
                        using var res = await _http!.GetAsync($"http://127.0.0.1:{Port}/json/list");
                        if (!res.IsSuccessStatusCode)
                        {
                            lastError = "HTTP " + (int)res.StatusCode + " " + res.StatusCode;
                        }
                        else
                        {
                            var body = await res.Content.ReadAsStringAsync();
                            if (!jsonAnswered)
                            {
                                jsonAnswered = true;
                                Note(AttachStage.JsonEndpoint + ": /json/list answered HTTP 200");
                            }
                            if (TryPickPageTarget(body, out var wsUrl, out var targetsDetail))
                                return wsUrl!;
                            lastTargetsDetail = targetsDetail;
                            // v0.56 (Vivaldi): only internal UI page
                            // targets — give the real tab a 2 s
                            // grace to appear, then create one via
                            // PUT /json/new (Chromium requires PUT;
                            // GET is 405 since Chrome 111). Capped
                            // at 3 attempts, 3 s apart, so a browser
                            // that refuses cannot tab-spam. The
                            // next poll picks the created tab up.
                            if (targetsDetail.Contains("all internal browser pages"))
                            {
                                internalOnlySince ??= DateTime.UtcNow;
                                if (createTargetAttempts < 3
                                    && DateTime.UtcNow - internalOnlySince.Value >= TimeSpan.FromSeconds(2)
                                    && DateTime.UtcNow - lastCreateTargetAttempt >= TimeSpan.FromSeconds(3))
                                {
                                    createTargetAttempts++;
                                    lastCreateTargetAttempt = DateTime.UtcNow;
                                    try
                                    {
                                        using var createRes = await _http!.PutAsync(
                                            $"http://127.0.0.1:{Port}/json/new?about:blank", null);
                                        Note(AttachStage.JsonTargets + ": only internal page target(s) — asked the browser to create a real tab via /json/new (HTTP "
                                            + (int)createRes.StatusCode + ", attempt " + createTargetAttempts + ")");
                                    }
                                    catch (Exception cex)
                                    {
                                        Note(AttachStage.JsonTargets + ": /json/new create-tab request failed (" + cex.Message + ", attempt " + createTargetAttempts + ")");
                                    }
                                }
                            }
                            else internalOnlySince = null;
                        }
                    }
                    catch (Exception ex) { lastError = ex.Message; }
                }
            }

            // Fresh-profile first-run stall (v0.17, Task 3): the port
            // is open and the process is alive, but the endpoint
            // stays silent — Firefox on a fresh profile can sit on its
            // first-run page before its debugging server answers.
            // Named as its own stage so it stops looking like a dead
            // port; the loop keeps waiting until the deadline.
            // v0.41: for Firefox the stalled endpoint is BiDi
            // session.new, never /json/list (that endpoint does not
            // exist in Firefox 141+).
            if (portListening && !jsonAnswered && !stallNoted
                && DateTime.UtcNow - startedAt >= FirstRunStallAfter)
            {
                stallNoted = true;
                if (isFirefox)
                    Note(AttachStage.BidiSession + ": port open but WebDriver BiDi session.new silent for " + (int)FirstRunStallAfter.TotalSeconds + " s (BiDi URL " + (bidiUrl ?? "not announced on stderr yet") + ")");
                else
                    Note(AttachStage.FirstRunStall + ": port open but /json/list silent for " + (int)FirstRunStallAfter.TotalSeconds + " s (fresh-profile first run?)");
            }

            await Task.Delay(DiscoveryPollMs);
        }
        // Deadline — name the stage actually stopped at, with the
        // trace of the stages that were passed.
        // v0.41: Firefox never reaches the /json stages — its
        // deadline failure names the BidiSession stage with what
        // was actually seen, never "/json/list never answered"
        // (that endpoint does not exist in Firefox 141+).
        if (isFirefox)
        {
            string bidiDetail;
            if (!portListening)
                bidiDetail = "TCP port " + Port + " never started listening within " + (int)timeout.TotalSeconds + " s (process alive, pid " + (Process?.Id.ToString() ?? "?") + ")" +
                    (lastError != null ? " Last error: " + lastError : "");
            else if (_bidiWsUrl == null)
                bidiDetail = "WebDriver BiDi never announced itself within " + (int)timeout.TotalSeconds + " s (port " + Port + " open, process alive) — Firefox printed no \"WebDriver BiDi listening on\" line on stderr, and session.new on ws://127.0.0.1:" + Port + "/session never answered." +
                    (lastError != null ? " Last error: " + lastError : "");
            else
                bidiDetail = "WebDriver BiDi announced itself (" + _bidiWsUrl + ") but session.new never answered within " + (int)timeout.TotalSeconds + " s (port " + Port + " open, process alive)" +
                    (lastError != null ? " Last error: " + lastError : "");
            throw new AttachFailedException(AttachStage.BidiSession, bidiDetail, string.Join(" -> ", trace), Process is { HasExited: false });
        }
        // v0.43 (Item 12): re-count at failure time — the launch-time
        // count can be 0 while a DuckDuckGo started meanwhile (or by
        // this launch) is the one holding the port closed. The count
        // goes in the trace AND in the ProcessExited detail below.
        var ddgRunningNow = isAliasLaunch ? CountRunningDuckDuckGoProcesses() : 0;
        if (isAliasLaunch)
            Note("DuckDuckGoRunningAtFailure: " + ddgRunningNow + " DDG/DuckDuckGo process(es) running when the attach failed (launch-time count was " + _duckDuckGoAlreadyRunningCount + ")");
        var traceText = string.Join(" -> ", trace);
        var stage = ClassifyAttachStage(Process is { HasExited: true }, portListening, jsonAnswered, stallNoted);
        var detail = stage switch
        {
            // v0.38: the alias-launch deadline detail never blames a
            // profile conflict — the alias exits by design, so the
            // only named causes are the port never opening (fresh
            // start too slow, or the CEF switch not honoured) and an
            // already-running DuckDuckGo swallowing the activation.
            AttachStage.ProcessExited => isAliasLaunch
                ? "DuckDuckGo's Store-alias launcher exits at once by design, and the browser never opened its debugging port within " + (int)timeout.TotalSeconds + " s." + (_duckDuckGoAlreadyRunning
                    ? " DuckDuckGo was already running (" + _duckDuckGoAlreadyRunningCount + " DDG/DuckDuckGo process(es)) — the running copy was started without a debugging port, so this launch was handed to it. Close all DuckDuckGo windows (and any background DDG.exe in Task Manager) and try again."
                    : ddgRunningNow > 0
                        ? " DuckDuckGo is running now (" + ddgRunningNow + " DDG/DuckDuckGo process(es)) although none was running at launch — this copy started from this launch (or meanwhile) and still opened no debugging port. Close all DuckDuckGo windows (and any background DDG.exe in Task Manager) and try again."
                        : " If DuckDuckGo is already running, close all its windows first — a running copy has no debugging port, so a new launch is handed to it.")
                : "The browser closed before its debugging port answered.",
            AttachStage.PortListening => "TCP port " + Port + " never started listening within " + (int)timeout.TotalSeconds + " s (process alive, pid " + (Process?.Id.ToString() ?? "?") + ")" +
                (lastError != null ? " Last error: " + lastError : ""),
            AttachStage.FirstRunStall or AttachStage.JsonEndpoint => "/json/list never answered within " + (int)timeout.TotalSeconds + " s (port open, process alive)" +
                (lastError != null ? " Last error: " + lastError : ""),
            _ => lastTargetsDetail + " within " + (int)timeout.TotalSeconds + " s"
        };
        throw new AttachFailedException(stage, detail, traceText, Process is { HasExited: false });
    }

    // Pure stage decision (v0.17, Task 3): given the discovery state
    // at the deadline, which stage stopped the attach? Public + pure
    // so the attach-stage test can prove the mapping without a
    // browser or a socket (the live stub-endpoint run happens on
    // Windows — this Linux sandbox blocks loopback TCP from .NET
    // processes, so it cannot run here).
    public static string ClassifyAttachStage(bool processExited, bool portListening, bool jsonAnswered, bool stallNoted)
    {
        if (processExited) return AttachStage.ProcessExited;
        if (!portListening) return AttachStage.PortListening;
        if (!jsonAnswered) return stallNoted ? AttachStage.FirstRunStall : AttachStage.JsonEndpoint;
        return AttachStage.JsonTargets;
    }

    // v0.41 (Item G): close GRACEFULLY first — a killed Chromium
    // does not flush its in-memory cookies to the profile, so the
    // sign-in session made during creation was lost and a dashboard
    // reopen asked for login again. Browser.close (CDP) / browser.close
    // (BiDi) lets it shut down cleanly (cookies flushed); the kill in
    // StopAsync is only the fallback for a browser that will not die.
    // Never throws; never waits more than ~6 s (3 s for the reply +
    // 3 s for the process to exit). A close that worked but whose
    // reply never came still counts — the exit poll decides.
    private async Task<bool> TryCloseBrowserGracefullyAsync()
    {
        try
        {
            var proc = Process;
            if (proc == null || proc.HasExited) return true;
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                Task<JsonElement> closeTask;
                if (string.Equals(_discoveredTransport, TransportBidi, StringComparison.OrdinalIgnoreCase))
                    closeTask = SendBidiCommandAsync("browser.close", null);
                else
                    closeTask = SendCommandAsync("Browser.close", null);
                await closeTask.WaitAsync(cts.Token);
            }
            catch { /* the close may have worked even if the reply never came — the wait below decides */ }
            for (var i = 0; i < 12 && !proc.HasExited; i++)
                await Task.Delay(250);
            return proc.HasExited;
        }
        catch { return false; }
    }

    // Stops the fill loop, closes the CDP socket and kills the browser
    // process (whole tree) if it is still alive. Safe to call twice.
    // Releases this session's reserved debugging port + profile dir
    // (v0.15, Task 9) — after the kill, never before it.
    public async Task StopAsync()
    {
        // v0.41 (Item G): graceful close FIRST — it needs the
        // transport alive, so it runs before the cancel/fault/teardown
        // below. A browser that closed cleanly keeps its cookies.
        var closedGracefully = false;
        try { closedGracefully = await TryCloseBrowserGracefullyAsync(); } catch { }
        try { _cts?.Cancel(); } catch { }
        // v0.27 (Item 4-CDP): stop the receive loop first — it owns
        // the socket reads. Faulting the pending commands unblocks
        // any SendCommandAsync still waiting on a reply.
        try { _receiveCts?.Cancel(); } catch { }
        FaultPendingCommands(new InvalidOperationException("The browser session was stopped."));
        try
        {
            if (_ws != null && _ws.State == WebSocketState.Open)
                await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "stop", CancellationToken.None);
        }
        catch { }
        try { _ws?.Dispose(); } catch { }
        _ws = null;
        try { _bidiWs?.Dispose(); } catch { }
        _bidiWs = null;
        _bidiSessionId = "";
        _bidiContextId = null;
        _discoveredTransport = TransportCdp;
        // v0.27 (Item 4-CDP): the proxy login lives only for the
        // session — clear it on stop, never keep it around.
        _proxyUser = null;
        _proxyPass = null;
        try { _http?.Dispose(); } catch { }
        _http = null;
        // Kill FIRST, release second (v0.15, Task 9): releasing the
        // port/dir while the browser still holds them would let a
        // new session reserve the same ones and then fail to bind
        // (port) or be silently absorbed (profile). The kill is
        // issued before the release, so by the time another session
        // can reserve them the old browser is already dying.
        // v0.41 (Item G): only when the graceful close above did NOT
        // shut it down — a cleanly closed browser keeps its cookies.
        try
        {
            if (!closedGracefully && Process is { HasExited: false })
                Process.Kill(entireProcessTree: true);
        }
        catch { }
        ReleasePort(Port);
        ReleaseProfileDir(_profileDir);
        // v0.27 (Item 1b): best-effort delete of the Firefox temp
        // profile dir — it is a per-launch throwaway, never user data.
        if (_isFirefoxTempProfile)
        {
            TryDeleteFirefoxTempProfileDir(_firefoxTempProfileDir);
            _isFirefoxTempProfile = false;
            _firefoxTempProfileDir = "";
        }
        try { if (_fillTask != null) await _fillTask.WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
    }

    // --- CDP / BiDi transport (JSON-RPC over one WebSocket) --------
    // v0.27 (Item 4-CDP): one persistent receive loop owns the
    // socket (StartReceiveLoop). SendMessageAsync registers the
    // command in the pending map BEFORE sending, then awaits its
    // TaskCompletionSource — the loop completes it when the reply
    // arrives by id. Events arriving in between are dispatched,
    // not skipped: Fetch.authRequired is answered with the proxy
    // login (Chromium only), everything else is ignored. The old
    // inline-receive SendCommandAsync could never see an event
    // while waiting for a reply — that is why proxy auth was
    // unanswerable before this.
    private void StartReceiveLoop()
    {
        if (_ws == null) return;
        if (_receiveTask is { IsCompleted: false }) return;
        try { _receiveCts?.Cancel(); } catch { }
        _receiveCts = new CancellationTokenSource();
        var ct = _receiveCts.Token;
        _receiveTask = Task.Run(() => ReceiveLoopAsync(ct));
    }

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        var ws = _ws;
        if (ws == null) return;
        var buf = new byte[65536];
        try
        {
            while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                string text;
                using (var acc = new MemoryStream())
                {
                    WebSocketReceiveResult r;
                    do
                    {
                        r = await ws.ReceiveAsync(buf, ct);
                        if (r.MessageType == WebSocketMessageType.Close)
                            throw new InvalidOperationException("The browser closed the debugging connection.");
                        if (r.MessageType == WebSocketMessageType.Text) acc.Write(buf, 0, r.Count);
                    } while (!r.EndOfMessage);
                    text = Encoding.UTF8.GetString(acc.ToArray());
                }
                DispatchMessage(text);
            }
        }
        catch (OperationCanceledException) { /* StopAsync stopped the loop */ }
        catch { /* socket closed or failed — fault the pending below */ }
        finally { FaultPendingCommands(new InvalidOperationException("The browser closed the debugging connection.")); }
    }

    private void FaultPendingCommands(Exception ex)
    {
        List<TaskCompletionSource<JsonElement>> pending;
        lock (_pendingLock)
        {
            pending = _pendingCommands.Values.Select(v => v.Tcs).ToList();
            _pendingCommands.Clear();
        }
        foreach (var tcs in pending) tcs.TrySetException(ex);
    }

    // One incoming websocket message: a reply completes its pending
    // command (CDP "error" / BiDi "type":"error" both fail it, with
    // the method name kept so the error reads like before); an
    // event is dispatched (Fetch.authRequired only — BiDi/CDP page
    // events are ignored).
    private void DispatchMessage(string text)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(text); }
        catch { return; }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number
                && idEl.TryGetInt32(out var id))
            {
                (TaskCompletionSource<JsonElement> Tcs, string Method)? pending = null;
                lock (_pendingLock)
                {
                    if (_pendingCommands.TryGetValue(id, out var p)) { pending = p; _pendingCommands.Remove(id); }
                }
                if (pending != null)
                {
                    var cmd = pending.Value;
                    if (root.TryGetProperty("error", out var err))
                    {
                        cmd.Tcs.TrySetException(new InvalidOperationException("CDP " + cmd.Method + " failed: " + RedactProxyCredentials(err.GetRawText())));
                    }
                    else if (root.TryGetProperty("type", out var typeEl) && typeEl.ValueKind == JsonValueKind.String
                        && typeEl.GetString() == "error")
                    {
                        var msg = root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String
                            ? m.GetString() ?? "" : root.TryGetProperty("error", out var be) ? be.GetRawText() : "unknown BiDi error";
                        cmd.Tcs.TrySetException(new InvalidOperationException("BiDi " + cmd.Method + " failed: " + RedactProxyCredentials(msg)));
                    }
                    else
                    {
                        cmd.Tcs.TrySetResult(root.TryGetProperty("result", out var res) ? res.Clone() : default);
                    }
                    return;
                }
            }
            if (root.TryGetProperty("method", out var methodEl) && methodEl.ValueKind == JsonValueKind.String
                && methodEl.GetString() == "Fetch.authRequired")
            {
                // Fire-and-forget: the loop must keep reading while
                // the auth answer is in flight.
                _ = HandleFetchAuthRequiredAsync(root.Clone());
            }
        }
    }

    // v0.27 (Item 4-CDP): answer a proxy-auth challenge with the
    // stored proxy login — Chromium only, proxy challenges only.
    // A site's own basic-auth prompt (source "Server") never gets
    // the proxy login. Best-effort: any failure just leaves the
    // browser to show its own dialog, as before.
    private async Task HandleFetchAuthRequiredAsync(JsonElement ev)
    {
        try
        {
            if (!HasProxyCredentials) return;
            if (string.Equals(BrowserKind, "Firefox", StringComparison.OrdinalIgnoreCase)) return;
            if (!ev.TryGetProperty("params", out var p)) return;
            if (!p.TryGetProperty("requestId", out var rid) || rid.ValueKind != JsonValueKind.String) return;
            var requestId = rid.GetString()!;
            string? source = null;
            if (p.TryGetProperty("authChallenge", out var ch)
                && ch.TryGetProperty("source", out var src) && src.ValueKind == JsonValueKind.String)
                source = src.GetString();
            if (!ShouldAnswerProxyAuth(source)) return;
            var pars = BuildFetchContinueWithAuthParams(requestId, _proxyUser!, _proxyPass ?? "");
            await SendCommandAsync("Fetch.continueWithAuth", pars);
        }
        catch { /* best-effort — the browser falls back to its own dialog */ }
    }

    // Sends one command and returns its "result" object. Replies are
    // matched by id through the pending map (see StartReceiveLoop);
    // unrelated events are dispatched, not skipped.
    private async Task<JsonElement> SendMessageAsync(string method, JsonElement? parameters, bool bidi, int timeoutSeconds = 30)
    {
        if (_ws == null) throw new InvalidOperationException("CDP is not connected.");
        var id = Interlocked.Increment(ref _nextId);
        using var ms = new MemoryStream();
        await using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteNumber("id", id);
            // BiDi commands after session.new carry the session id;
            // CDP commands must NOT (the endpoint would reject it).
            if (bidi && !string.IsNullOrEmpty(_bidiSessionId)) w.WriteString("sessionId", _bidiSessionId);
            w.WriteString("method", method);
            if (parameters.HasValue)
            {
                w.WritePropertyName("params");
                parameters.Value.WriteTo(w);
            }
            w.WriteEndObject();
        }
        var payload = ms.ToArray();
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_pendingLock) { _pendingCommands[id] = (tcs, method); }
        try
        {
            await _sendLock.WaitAsync();
            try { await _ws.SendAsync(payload, WebSocketMessageType.Text, true, CancellationToken.None); }
            finally { _sendLock.Release(); }
        }
        catch (Exception ex)
        {
            lock (_pendingLock) { _pendingCommands.Remove(id); }
            throw new InvalidOperationException("CDP " + method + " failed: " + RedactProxyCredentials(ex.Message), ex);
        }
        // v0.40 (Items 1-2 + 8, SYSTEMIC): a reply that never came
        // used to hang this await FOREVER — the whole driver loop
        // died silently (no tick, no error, no Next) and the app
        // looked frozen. 30 s is generous for a page evaluate; a
        // timeout surfaces as a catchable failure and the loop keeps
        // ticking instead of dying. A late reply afterwards is
        // harmless (the receive loop TrySets a removed command).
        // v0.56: the attach handshake passes a SHORT timeout
        // (Page.enable 5 s) so a target that never answers falls
        // through to the next candidate in seconds, not after the
        // 30 s dead wait the Vivaldi live error showed. The fill
        // loop keeps the generous 30 s default.
        try { return await tcs.Task.WaitAsync(TimeSpan.FromSeconds(timeoutSeconds)); }
        catch (TimeoutException)
        {
            lock (_pendingLock) { _pendingCommands.Remove(id); }
            throw new InvalidOperationException("CDP " + method + " timed out after " + timeoutSeconds + " s (no reply from the browser).");
        }
    }

    private Task<JsonElement> SendCommandAsync(string method, JsonElement? parameters) =>
        SendMessageAsync(method, parameters, bidi: false);

    private Task<JsonElement> SendCommandAsync(string method, JsonElement? parameters, int timeoutSeconds) =>
        SendMessageAsync(method, parameters, bidi: false, timeoutSeconds);

    private Task<JsonElement> SendBidiCommandAsync(string method, JsonElement? parameters) =>
        SendMessageAsync(method, parameters, bidi: true);

    // Navigates the page on whichever transport this session uses
    // (v0.27, Item 1): CDP Page.navigate, BiDi
    // browsingContext.navigate on the discovered page context.
    // v0.41 (Item F/H): public wrapper — after the 2FA wizard the
    // SAME session opens Outlook so the user can verify everything
    // before the close-confirm dialog.
    public Task NavigateToAsync(string url) => NavigateAsync(url);

    private async Task NavigateAsync(string url)
    {
        if (string.Equals(_discoveredTransport, TransportBidi, StringComparison.OrdinalIgnoreCase))
        {
            using var navDoc = JsonDocument.Parse(JsonSerializer.Serialize(new { context = _bidiContextId, url, wait = "none" }));
            await SendBidiCommandAsync("browsingContext.navigate", navDoc.RootElement);
            return;
        }
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new { url }));
        await SendCommandAsync("Page.navigate", doc.RootElement);
    }

    // Evaluates JS in the page and returns the value as a string
    // (Runtime.evaluate, returnByValue). Returns null when the page
    // has no value / the call fails — the tick treats that as "not
    // ready yet", never as a crash.
    // v0.27 (Item 1): on a BiDi session this is script.evaluate
    // against the discovered page context (awaitPromise, no result
    // ownership). The return shape is the same as CDP's —
    // result.result.value — so the driver and the tick parse the
    // SAME result JSON on both transports.
    private async Task<string?> EvaluateAsync(string expression)
    {
        try
        {
            if (string.Equals(_discoveredTransport, TransportBidi, StringComparison.OrdinalIgnoreCase))
            {
                using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new
                {
                    expression,
                    target = new { context = _bidiContextId },
                    awaitPromise = true,
                    resultOwnership = "none"
                }));
                var bidiResult = await SendBidiCommandAsync("script.evaluate", doc.RootElement);
                if (!bidiResult.TryGetProperty("result", out var bres)) return null;
                if (bres.TryGetProperty("value", out var bv))
                    return bv.ValueKind == JsonValueKind.String ? bv.GetString() : bv.GetRawText();
                return null;
            }
            using var cdpDoc = JsonDocument.Parse(JsonSerializer.Serialize(new
            {
                expression,
                returnByValue = true
            }));
            var result = await SendCommandAsync("Runtime.evaluate", cdpDoc.RootElement);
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
            // v0.27 (Item 3a): Chrome ticks slower (3.0–4.2 s) —
            // TickDelayMs decides by BrowserKind, the rest unchanged.
            try { await Task.Delay(TickDelayMs(), ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task RunFillTickAsync()
    {
        if (_fill == null || _fillDone) return;
        // v0.25 (Item 10): 2FA setup session — the wizard driver, not
        // the signup driver. Dispatched BEFORE the host check so the
        // wizard pages (account.microsoft.com, login.live.com) tick
        // even while the signup driver would not run there.
        if (_twoFactorMode) { await RunTwoFactorTickAsync(); return; }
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

        // v0.25 (Item 11): outcome tracking — same as the built-in
        // window (a post-creation step proves creation even if the
        // session ends before FillFinished fires).
        if (!string.IsNullOrEmpty(step)) _lastFillStep = step;
        if (!string.IsNullOrEmpty(blocked)) _blockedReason = blocked;

        // v0.51 (Item 1): the notice was seen and its button clicked —
        // report it even while paused (the driver script clicks OK
        // before the watch return, so this flag is the only record of
        // the click; without it a working click is invisible in the
        // Logs, exactly like the v0.50 live test).
        if (step != "notice" && step != "passkey" && step != "staysignedin") _noticeClickedReported = false;
        else if (Flag("noticeClicked") && !_noticeClickedReported)
        {
            _noticeClickedReported = true;
            // v0.53 (Item 3): the fill driver script copies the
            // notice capture into noticeDiag — same evidence as the
            // 2FA path.
            RaiseNoticeClicked(step, Text("noticeDiag"));
        }

        // v0.51 (Item 1): done needs TWO consecutive ticks — the first
        // 'done' only arms the finish. A notice that renders a tick
        // late (v0.50 live: the loop had already exited, so the notice
        // sat unclicked) is seen on the second tick instead of being
        // missed forever.
        if (done)
        {
            if (_doneConfirmTicks < 1) { _doneConfirmTicks++; return; }
            FinishFill(); return;
        }
        _doneConfirmTicks = 0;

        // v0.21 (Item 2): browser startup-setup screen — the engine
        // clicked the browser's own Continue/Skip. Report once and
        // keep ticking; the signup page fills as soon as it appears.
        // Stuck: the setup page is still there after 3 clicks (or 3
        // button-less ticks) — the user clicks it by hand.
        if (step == "setup")
        {
            if (Flag("setupClicked") && !_setupReported)
            {
                _setupReported = true;
                Raise(() => FillSetupHandled?.Invoke(this, EventArgs.Empty));
            }
            if (Flag("setupStuck") && !_setupStuckReported)
            {
                _setupStuckReported = true;
                Raise(() => FillSetupStuck?.Invoke(this, EventArgs.Empty));
            }
            return;
        }

        // v0.43 (Item 10): Microsoft Loading interstitial — the DOB
        // Next worked and Microsoft is holding the request. Do
        // NOTHING here: no clicks, no reload, no timeout. Report
        // once per episode and keep waiting until the next real
        // step appears (the user can stop manually).
        if (step == "loading")
        {
            if (!_loadingReported)
            {
                _loadingReported = true;
                Raise(() => FillLoading?.Invoke(this, new FillLoadingEventArgs(_originalEmail)));
            }
            return;
        }
        _loadingReported = false;

        // Watch mode (v0.09, same as built-in): paused, but the tick
        // keeps running and resumes by itself when the challenge is
        // gone or the user typed what was missing. Resume is only a
        // manual fallback, never required.
        if (_challengePaused)
        {
            // v0.51 (Item 3): still waiting — the engine is paused on
            // one kind, not stuck. Remind the Logs at most once per
            // 90 s so a minutes-long silent wait is visible instead
            // of a dead log (v0.50 live: 3+ min with nothing logged).
            if ((DateTime.UtcNow - _lastStillWaitingUtc).TotalMinutes >= 1.5)
            {
                _lastStillWaitingUtc = DateTime.UtcNow;
                RaiseStillWaiting(_pausedKind, step);
            }
            if (!string.IsNullOrEmpty(challenge))
            {
                if (challenge != _pausedKind) { _pausedKind = challenge; RaiseChallenge(challenge); }
                return;
            }
            // v0.50 (Item 10 — MANUAL DOB): the DOB latch — stay
            // paused while still on the DOB page (step 'dob' or
            // the shared country+DOB page); resume by itself when
            // the page advances (the user typed the DOB and
            // clicked Next by hand). The old retry-cap trigger
            // (dobNextStuck) is DELETED with the auto-fill.
            if (_waitingDobNext)
            {
                if (step != "dob" && step != "country") { _waitingDobNext = false; _dobNextStuckReported = false; ResumeAutoFill(); return; }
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
        // v0.18 (Item 2): the DOB would not fill — mirror the
        // extension (content.js): 3 straight failure ticks =>
        // report once (FillDobFailed event; the main window logs it
        // like the extension's dobFailed marker), then keep ticking
        // (watch mode resumes by itself when the user types the
        // DOB). Before 0.18 the driver dropped res.dobFailure
        // entirely, so the reason never reached the Logs and the
        // page just sat there.
        var dobFailure = Text("dobFailure");
        // v0.36: the DOB step's plain-language trail (month/day/year
        // picked, verify, re-drive) — rides with the failure report
        // so the Logs show where the step stopped.
        var dobLog = Text("dobLog");
        if ((step == "dob" || step == "country") && !string.IsNullOrEmpty(dobFailure))
        {
            _dobFailStreak++;
            if (_dobFailStreak >= 3 && !_dobFailedReported)
            {
                _dobFailedReported = true;
                Raise(() => FillDobFailed?.Invoke(this, new FillDobFailedEventArgs(_originalEmail, dobFailure, dobLog)));
            }
        }
        else
        {
            _dobFailStreak = 0;
            _dobFailedReported = false;
        }

        // v0.50 (Item 10 — MANUAL DOB): the DOB page is showing with
        // empty fields — pause once with guidance (the user types
        // the form's DOB and clicks Next himself). The latch in the
        // paused branch above resumes by itself when the page
        // advances; Resume is the manual fallback.
        if ((step == "dob" || step == "country") && Flag("needDob") && !_dobNextStuckReported)
        {
            _dobNextStuckReported = true;
            _waitingDobNext = true;
            PauseForChallenge("dobnext");
            return;
        }

        // v0.50 (Item 10 — MANUAL DOB): the user typed the DOB on
        // the page — report it once so the main window sets the
        // account record to the typed DOB (the record matches the
        // page, never a silent random DOB).
        var dobTyped = Text("dobTyped");
        if (!string.IsNullOrEmpty(dobTyped) && dobTyped != _dobTypedReported)
        {
            _dobTypedReported = dobTyped;
            RaiseDobTyped(dobTyped);
        }
        if (step != "dob" && step != "country") _dobTypedReported = "";

        // v0.50 (Item 9): the notice is showing but its OK button
        // could not be found — pause once with guidance (the user
        // clicks OK himself) and log what the engine saw, so the
        // next live report names the exact page shape.
        if (Flag("noticeNoButton") && !_noticeNoButtonReported)
        {
            _noticeNoButtonReported = true;
            RaiseNoticeNoButton(Text("noticeDiag"));
            PauseForChallenge("notice");
            return;
        }

        // v0.29 (Item 7): write failure — mirror the dobFailure
        // block above (3 straight failure ticks => report once via
        // FillWriteFailed; the main window logs it like the
        // extension's writeFailed marker), then keep ticking (watch
        // mode resumes by itself when the user types the field).
        // The dobFailure block only fires on the dob/country steps;
        // a writeFailure can come from email/password/name/recovery,
        // so the step check is "any step with a writeFailure".
        var writeFailure = Text("writeFailure");
        if (!string.IsNullOrEmpty(writeFailure))
        {
            _writeFailStreak++;
            if (_writeFailStreak >= 3 && !_writeFailedReported)
            {
                _writeFailedReported = true;
                Raise(() => FillWriteFailed?.Invoke(this, new FillWriteFailedEventArgs(_originalEmail, writeFailure)));
            }
        }
        else
        {
            _writeFailStreak = 0;
            _writeFailedReported = false;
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
                // v0.37 (Item 2): the taken count is NOT reset — the
                // adopted name follows a taken error, so it must
                // fill BARE (retryFill stays true), never FULL.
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

    // v0.25 (Item 10): one tick of the two-step-verification wizard
    // — mirror of BrowserWindow.RunTwoFactorTickAsync, same decisions:
    //  - key found -> TwoFactorKeyFound ONCE (the main window saves
    //    it to Credential Manager immediately — the key is shown once
    //    only) and keep it here for code generation.
    //  - verify-code -> a FRESH TOTP from the saved key, only when at
    //    least 10 s of the 30 s window are left; max 2 attempts, then
    //    pause for the user. The code is never stored.
    //  - identity / sign-in / no-Other-option -> PAUSE for the user
    //    (watch mode: the loop keeps ticking; when the step changes,
    //    the flow resumes by itself).
    //  - recovery code -> TwoFactorRecoveryCodeFound (save only) and
    //    keep ticking — the wizard still has Next, Next, Finish.
    //  - done -> TwoFactorCompleted once, loop stops.
    private async Task RunTwoFactorTickAsync()
    {
        if (_twoFactorCompleted) return;
        if (!await EnsureFillEngineAsync()) return;
        // v0.53 (Item 2): start the engine's 60 s settling clock on the
        // first tick (the engine is guaranteed injected here —
        // BeginTwoFactorSetupAsync cannot call it: the page may still
        // be loading when the loop starts).
        if (!_twoFactorSessionStartNotified)
        {
            _twoFactorSessionStartNotified = true;
            try { await EvaluateAsync("try{var E=window.OAMFillEngine;if(E&&E.twoFactorSessionStart)E.twoFactorSessionStart();}catch(e){}"); } catch { }
        }
        var raw = await EvaluateAsync(TwoFactorDriverScript);
        if (raw == null) return;
        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;
        string Step() => root.TryGetProperty("step", out var v) ? v.GetString() ?? "unknown" : "unknown";
        bool Flag(string n) => root.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
        string Text(string n) => root.TryGetProperty(n, out var v) ? v.GetString() ?? "" : "";
        var step = Step();
        // Watch mode: paused for the user, but the wizard moved on —
        // resume by itself.
        // v0.52 (Item 4): the old rule resumed on ANY non-identity /
        // signin / unknown step — including 'verify-code' with NO key,
        // the very challenge that paused it. The next tick re-paused
        // and re-logged, so "Paused: twofactor-help" flapped every
        // ~4-5 s (live 2026-12-03). Resume ONLY on genuine progress:
        // a step the engine can drive (key / recovery / finishing /
        // done / intro / choose-app / setup-app / app-password /
        // post-creation), a clicked action this tick, or a verify-code
        // page WITH a key now available. Anything else stays paused
        // (the 90 s still-waiting reminder is the only repeat log).
        if (_challengePaused)
        {
            // v0.53 (Item 4): the tick used to return here with NO diag
            // at all — the Logs went silent for the whole
            // manual-completion window (live 2026-12-04: 71 s, no
            // diag). Emit the diag even while paused: on a change,
            // and on the 90 s still-waiting cadence (the fill loop's
            // reminder, which the 2FA path never reached), so a stall
            // always leaves its evidence. The raise below shares
            // _twoFactorLastDiag, so a diag is never logged twice.
            var pausedDiag = Text("diag");
            if (!string.IsNullOrEmpty(pausedDiag) && pausedDiag != _twoFactorLastDiag)
            {
                _twoFactorLastDiag = pausedDiag;
                RaiseTwoFactorDiag(pausedDiag);
            }
            // v0.54 (Item 5): the engine now sends a diag ONCE
            // (diagRepeat=true on repeats) — the old else-if re-read
            // the same diag string and could re-log an identical line
            // (live 2026-12-06: 13:54:31 + 13:54:33). On a repeat,
            // re-log the STORED last diag on the 90 s cadence only.
            else if (Flag("diagRepeat") && DateTime.UtcNow - _lastStillWaitingUtc >= TimeSpan.FromSeconds(90))
            {
                _lastStillWaitingUtc = DateTime.UtcNow;
                RaiseStillWaiting(_pausedKind, step);
                if (!string.IsNullOrEmpty(_twoFactorLastDiag)) RaiseTwoFactorDiag(_twoFactorLastDiag);
            }
            if (step is "identity" or "signin" or "unknown") return;
            var progressStep = step is "key" or "recovery" or "recovery-generate" or "finishing" or "done" or "intro" or "choose-app" or "setup-app" or "app-password" or "notice" or "passkey" or "staysignedin";
            var clickedSomething = !string.IsNullOrEmpty(Text("action"));
            var codeReady = step == "verify-code" && (!string.IsNullOrEmpty(Text("key")) || !string.IsNullOrEmpty(_twoFactorKey));
            if (!progressStep && !clickedSomething && !codeReady) return;
            ResumeAutoFill();
            return;
        }
        // v0.51 (Item 1): the post-creation notice / passkey /
        // stay-signed-in interstitial can sit between creation-finish
        // and the wizard — the driver script clicks it (see
        // TwoFactorDriverScript); log the click and keep ticking.
        // Without this the wizard sat on 'unknown' with no log at all
        // (v0.50 live: the 3-minute silent gap).
        if (step is "notice" or "passkey" or "staysignedin")
        {
            if (!_twoFactorNoticeLogged)
            {
                _twoFactorNoticeLogged = true;
                // v0.53 (Item 3): the click is logged with what the
                // page actually said (capture) — the v0.52 log had no
                // notice line at all (live 2026-12-04).
                RaiseNoticeClicked(step, Text("noticeDiag"));
            }
            return;
        }
        if (Flag("done")) { CompleteTwoFactor(); return; }
        // v0.41 (Item H): post-Finish completion — after the Finish
        // click the wizard lands on the account home page, where the
        // engine sees 'unknown' (no wizard markers) and the 60 s
        // fallback above never fires (progress WAS seen). Two
        // consecutive 'unknown' ticks after a Finish click mean the
        // wizard is over — complete it.
        if (Text("action") == "clickedFinish") { _twoFactorFinishClicked = true; _twoFactorUnknownTicks = 0; }
        else if (_twoFactorFinishClicked)
        {
            if (step == "unknown")
            {
                if (++_twoFactorUnknownTicks >= 2) { CompleteTwoFactor(); return; }
            }
            else _twoFactorUnknownTicks = 0;
        }
        var recoveryCode = Text("recoveryCode");
        // v0.25 (Item 10, Update 6 step 4): on the /additional fallback
        // page there is no wizard to finish — once the generated code
        // was reported on an EARLIER tick (this tick is a repeat, not
        // the first report), the setup is done. The one-tick delay
        // matters: the save handler runs between the two ticks.
        var pageUrl = await EvaluateAsync("location.href") ?? "";
        if (step == "recovery" && !string.IsNullOrEmpty(recoveryCode)
            && recoveryCode == _twoFactorRecoveryReportedCode
            && pageUrl.IndexOf("/proofs/manage/additional", StringComparison.OrdinalIgnoreCase) >= 0)
        { CompleteTwoFactor(); return; }
        if (!string.IsNullOrEmpty(recoveryCode) && recoveryCode != _twoFactorRecoveryReportedCode)
        {
            _twoFactorRecoveryReportedCode = recoveryCode;
            Raise(() => TwoFactorRecoveryCodeFound?.Invoke(this, new TwoFactorRecoveryCodeEventArgs(_originalEmail, recoveryCode)));
        }
        // v0.41 (Item E): the recovery page shows but its code cannot
        // be read — raise it ONCE (loud in the Logs) instead of
        // stalling silently. The wizard still advances by hand; the
        // log names the account so the next report says exactly
        // where it stopped.
        if (Flag("recoveryCodeUnreadable") && !_twoFactorRecoveryUnreadableLogged)
        {
            _twoFactorRecoveryUnreadableLogged = true;
            Raise(() => TwoFactorRecoveryUnreadable?.Invoke(this, EventArgs.Empty));
        }

        // v0.50 (Item 11): the key page shows but the key cannot be
        // read — raise it ONCE (loud in the Logs) instead of stalling
        // silently. The wizard still advances by hand; the log names
        // the reason so the next report says exactly where it stopped.
        if (Flag("keyUnreadable") && !_twoFactorKeyUnreadableLogged)
        {
            _twoFactorKeyUnreadableLogged = true;
            Raise(() => TwoFactorKeyUnreadable?.Invoke(this, new TwoFactorKeyUnreadableEventArgs(Text("keyDiag"))));
        }
        // v0.52 (Item 3): the recovery / finishing page shows but its
        // Next/Finish button cannot be found — raise it ONCE (loud in
        // the Logs) instead of sitting on the page silently (live
        // 2026-12-03: code visible, Next unclicked, no log).
        if (Flag("noAdvanceButton") && !_twoFactorNoAdvanceButtonLogged)
        {
            _twoFactorNoAdvanceButtonLogged = true;
            RaiseTwoFactorNoAdvanceButton(step);
        }
        else if (!Flag("noAdvanceButton")) _twoFactorNoAdvanceButtonLogged = false;
        // v0.52 (Item 4): one-line stuck-tick diagnosis (step + URL +
        // key reason + frames) — log each NEW diag once, so the next
        // live report names the exact page instead of guessing.
        var diag = Text("diag");
        if (!string.IsNullOrEmpty(diag) && diag != _twoFactorLastDiag)
        {
            _twoFactorLastDiag = diag;
            RaiseTwoFactorDiag(diag);
        }
        // v0.25 (Item 10, Update 2): EnableTfa never opened the wizard
        // (redirected elsewhere) — after 60 s with no wizard step at
        // all, go to the Additional security manage page ONCE. Sign-in
        // is NOT a trigger: the user signs in and the wizard continues.
        // v0.53 (Item 2): 30 s -> 60 s, and never while the engine
        // still reports settling — the 18 s pause (live 2026-12-04)
        // was possibly a mid-redirect page, and the fallback must not
        // fire on a page that is still loading either.
        if (step is "identity" or "intro" or "choose-app" or "setup-app" or "qr" or "key" or "verify-code" or "recovery" or "recovery-generate" or "finishing" or "done" or "app-password")
        {
            _twoFactorProgressSeen = true;
            _twoFactorNoticeLogged = false;
        }
        // v0.55 (Item 2): re-auth happened but the wizard never came
        // back (Microsoft lands on the account home page, step
        // 'unknown') — return to EnableTfa ONCE, 20 s after the
        // sign-in click. The v0.54 return lived INSIDE the 60 s
        // no-progress fallback below, which requires
        // !_twoFactorProgressSeen — when any wizard step (intro /
        // choose-app) was seen BEFORE the re-auth, the return never
        // fired and the wizard stalled on the home page forever
        // (key never read, no code, empty Excel column).
        if (_twoFactorReauthDone && !_twoFactorReauthReturnTried && step == "unknown"
            && !Flag("settling")
            && (DateTime.UtcNow - _twoFactorReauthAt).TotalSeconds >= 20)
        {
            _twoFactorReauthReturnTried = true;
            var returnUrl = _twoFactorEntryUrl ?? _twoFactorFallbackUrl;
            if (!string.IsNullOrEmpty(returnUrl)) await NavigateAsync(returnUrl);
            return;
        }
        else if (!_twoFactorProgressSeen && !_twoFactorFallbackTried && step == "unknown"
            && !string.IsNullOrEmpty(_twoFactorFallbackUrl)
            && !Flag("settling")
            && (DateTime.UtcNow - _twoFactorStartedAt).TotalSeconds >= 60)
        {
            _twoFactorFallbackTried = true;
            await NavigateAsync(_twoFactorFallbackUrl);
            return;
        }
        // v0.51 (Item 2): the wizard sat on an 'unknown' page with
        // progress already seen but no completion for 90 s — log it
        // loud with the URL instead of ticking silently. The 60 s
        // no-progress fallback above already ran; this catches a
        // stall AFTER progress (v0.50 live: 3 min, nothing logged).
        if (step == "unknown" && _twoFactorProgressSeen && !_twoFactorFinishClicked)
        {
            if (_twoFactorLastProgressUtc == DateTime.MinValue) _twoFactorLastProgressUtc = DateTime.UtcNow;
            if (!_twoFactorStalledLogged && (DateTime.UtcNow - _twoFactorLastProgressUtc).TotalSeconds >= 90)
            {
                _twoFactorStalledLogged = true;
                RaiseTwoFactorStalled(pageUrl);
            }
        }
        else
        {
            _twoFactorLastProgressUtc = DateTime.UtcNow;
            _twoFactorStalledLogged = false;
        }
        var key = Text("key");
        if (!string.IsNullOrEmpty(key) && !_twoFactorKeyReported)
        {
            _twoFactorKeyReported = true;
            _twoFactorKey = key;
            Raise(() => TwoFactorKeyFound?.Invoke(this, new TwoFactorKeyEventArgs(_originalEmail, key)));
            return; // next tick sees the verify-code step
        }
        if (Flag("needIdentity")) { PauseForChallenge("twofactor-identity"); return; }
        // v0.54 (Item 1): the wizard landed on Microsoft's sign-in
        // page (re-auth) — sign back in with the account's OWN
        // password instead of pausing forever (live 2026-12-06).
        // TryTwoFactorSignInAsync returns false when there is no
        // password to use, a challenge is showing, or the sign-in
        // failed twice — then the pause below is the right fallback.
        if (Flag("needSignIn"))
        {
            if (await TryTwoFactorSignInAsync()) return;
            PauseForChallenge("twofactor-help"); return;
        }
        if (Flag("needOther")) { PauseForChallenge("twofactor-help"); return; }
        // v0.42 (2FA combined page): the page wants a code but the code
        // input cannot be found — pause with guidance, never click Next
        // on an empty code box.
        if (Flag("codeInputMissing")) { PauseForChallenge("twofactor-help"); return; }
        if (Flag("needCode"))
        {
            // v0.55 (Item 2): no in-memory key does not always mean no
            // key — the wizard may have shown (and saved) it in an
            // earlier session / the extension path, or this session
            // restarted past the key page. Read the saved key from
            // Windows Credential Manager (same target the wizard
            // writes) before pausing; only a genuinely missing key
            // pauses. Never invent a key or a code.
            if (string.IsNullOrEmpty(_twoFactorKey))
            {
                try { _twoFactorKey = CredentialService.ReadTwoFactorKey(_originalEmail); } catch { _twoFactorKey = null; }
            }
            if (string.IsNullOrEmpty(_twoFactorKey)) { PauseForChallenge("twofactor-help"); return; }
            // A code that dies in under 10 s may expire mid-submit —
            // wait for the next window instead of entering a dying code.
            if (TotpService.SecondsRemaining(DateTimeOffset.UtcNow) < 10) return;
            if (_twoFactorCodeAttempts >= 2)
            {
                PauseForChallenge("twofactor-help");
                return;
            }
            var code = TotpService.GenerateCode(_twoFactorKey);
            if (string.IsNullOrEmpty(code)) { PauseForChallenge("twofactor-help"); return; }
            if (await EnterTwoFactorCodeAsync(code))
            {
                _twoFactorCodeAttempts++;
                _twoFactorCodeAt = DateTime.UtcNow;
                // v0.51 (Item 2): log the put — a generated code that
                // never lands in the box used to be invisible.
                RaiseCodePut(true, _twoFactorCodeAttempts);
            }
            else
            {
                // v0.40 (Item 5, link 4): a FAILED enter used to count
                // for nothing — the driver retried forever with a
                // fresh code each tick, silently. Count it; the
                // attempts>=2 guard above pauses on the next tick.
                _twoFactorCodeAttempts++;
                RaiseCodePut(false, _twoFactorCodeAttempts);
            }
            return;
        }
        // choose-app / qr / setup-app clicks and mid-transition steps:
        // the engine already clicked; the next tick sees the new screen.
    }

    private void CompleteTwoFactor()
    {
        if (_twoFactorCompleted) return;
        _twoFactorCompleted = true;
        _fillDone = true;
        Raise(() => TwoFactorCompleted?.Invoke(this, new TwoFactorCompletedEventArgs(_originalEmail, null)));
    }

    private async Task<bool> EnterTwoFactorCodeAsync(string code)
    {
        try
        {
            if (!await EnsureFillEngineAsync()) return false;
            // The code travels only into the page's own field — never
            // into a log, never into storage.
            var script = "try{var E=window.OAMFillEngine;if(!E)false;else E.twoFactorEnterCode('" + code + "');}catch(e){false;}";
            var raw = await EvaluateAsync(script);
            return raw == "true";
        }
        catch { return false; }
    }

    // v0.54 (Item 1): 2FA re-auth — the wizard landed on Microsoft's
    // sign-in page and the engine only paused there (live 2026-12-06:
    // login.srf, "twofactor-help" forever). Sign back in with the
    // account's OWN password: the in-memory creation data first
    // (this session created the account minutes ago), Windows
    // Credential Manager second (saved there at creation). The
    // password travels only into the page's own field via the engine
    // (same pattern as the TOTP code above) — never into a log, never
    // into storage. A challenge page is never filled (the engine
    // reports it and we pause); two failed attempts pause too — never
    // loop on a wrong password. True = the engine clicked something
    // or is waiting on a load (next tick decides); false = pause.
    private async Task<bool> TryTwoFactorSignInAsync()
    {
        try
        {
            if (_twoFactorSignInAttempts >= 2) return false;
            string? password = _fill?.Password;
            if (string.IsNullOrEmpty(password))
            {
                try { password = CredentialService.Read(_originalEmail); } catch { password = null; }
            }
            if (string.IsNullOrEmpty(password)) return false;
            if (!await EnsureFillEngineAsync()) return false;
            var script = "try{var E=window.OAMFillEngine;if(!E||!E.twoFactorSignIn)'null';else JSON.stringify(E.twoFactorSignIn(" + JsonSerializer.Serialize(_originalEmail) + "," + JsonSerializer.Serialize(password) + "));}catch(e){'null';}";
            var raw = await EvaluateAsync(script);
            if (string.IsNullOrEmpty(raw) || raw == "null") return false;
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            bool SFlag(string n) => root.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
            string SText(string n) => root.TryGetProperty(n, out var v) ? v.GetString() ?? "" : "";
            if (SFlag("challenge") || SFlag("noField")) return false;
            if (SFlag("failed")) { _twoFactorSignInAttempts++; return false; }
            if (SFlag("waiting")) return true;
            var action = SText("action");
            if (!string.IsNullOrEmpty(action))
            {
                _twoFactorReauthDone = true;
                _twoFactorReauthAt = DateTime.UtcNow;
                RaiseTwoFactorReauth(action);
                return true;
            }
            return false;
        }
        catch { return false; }
    }

    // v0.25 (Item 10): switch THIS CDP session — the same browser,
    // same profile, same signed-in cookies — into 2FA setup mode and
    // navigate it to the wizard's entry URL. The fill loop is
    // restarted (FinishFill drained it); the old token is cancelled
    // first so two loops can never run at once. Throws when the
    // browser is gone — the caller logs it and frees the queue slot.
    // fallbackUrl: the Additional security manage page — navigated to
    // ONCE, after 30 s with no wizard step at all (EnableTfa
    // redirected elsewhere or never opened the setup). Sign-in is NOT
    // a fallback trigger. Null = no further fallback (the
    // recovery-code fallback restart).
    public async Task BeginTwoFactorSetupAsync(string url, string? fallbackUrl = null)
    {
        _twoFactorMode = true;
        _twoFactorCompleted = false;
        _twoFactorKey = null;
        _twoFactorKeyReported = false;
        _twoFactorRecoveryUnreadableLogged = false;
        _twoFactorKeyUnreadableLogged = false;
        _twoFactorNoAdvanceButtonLogged = false;
        _twoFactorLastDiag = "";
        _twoFactorSessionStartNotified = false;
        _twoFactorEntryUrl = url;
        _twoFactorReauthDone = false;
        _twoFactorReauthReturnTried = false;
        _twoFactorReauthAt = DateTime.MinValue;
        _twoFactorSignInAttempts = 0;
        _twoFactorRecoveryReportedCode = null;
        _twoFactorCodeAttempts = 0;
        _twoFactorFallbackUrl = fallbackUrl;
        _twoFactorFallbackTried = false;
        _twoFactorProgressSeen = false;
        _twoFactorStartedAt = DateTime.UtcNow;
        _twoFactorFinishClicked = false;
        _twoFactorUnknownTicks = 0;
        _challengePaused = false;
        _fillDone = false;
        await NavigateAsync(url);
        try { _cts?.Cancel(); } catch { }
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        _fillTask = RunFillLoopAsync(_cts.Token);
    }

    private void FinishFill()
    {
        if (_fillDone) return;
        _fillDone = true;
        Raise(() => FillFinished?.Invoke(this, EventArgs.Empty));
    }

    // v0.37 (Item 2): taken-username retries used by this session —
    // read by the bulk row on exit so a row retry can seed the next
    // session in retry mode instead of FULL-filling a known-taken name.
    public int TakenAttempts => _takenAttempts;

    // v0.25 (Item 11): what this session ended as, for
    // MainWindow.OnBulkWindowClosed — same meaning as
    // BrowserWindow.Outcome. Order matters: a finished 2FA wizard
    // wins; a Microsoft block is Failed (this driver sets _fillDone
    // on a block, so the block check MUST come before it); a
    // finished fill is Created; a post-creation step (notice /
    // passkey / stay-signed-in / done) proves creation even if
    // FillFinished never fired; anything else is Unknown.
    public CreationOutcome Outcome
    {
        get
        {
            if (_twoFactorCompleted) return CreationOutcome.TwoFactorDone();
            if (_blockedReported && !string.IsNullOrEmpty(_blockedReason))
                return CreationOutcome.Failed(_blockedReason);
            if (_fillDone) return CreationOutcome.Created();
            if (_lastFillStep is "notice" or "passkey" or "staysignedin" or "done")
                return CreationOutcome.Created();
            return CreationOutcome.Unknown();
        }
    }

    private void PauseForChallenge(string kind)
    {
        // v0.52 (Item 4): a pause logs ONCE per episode. The 2FA tick
        // used to call this on EVERY tick while the challenge
        // persisted (and its watch-mode block resumed blindly on the
        // next tick), so "Paused: twofactor-help" re-logged every
        // ~4-5 s (live 2026-12-03). An already-paused same-kind call
        // is now a no-op — the 90 s still-waiting reminder is the
        // only repeat log, by design (v0.51 Item 3).
        if (_challengePaused && _pausedKind == kind) return;
        _challengePaused = true;
        _pausedKind = kind;
        // v0.51 (Item 3): the still-waiting clock starts at the pause.
        _lastStillWaitingUtc = DateTime.UtcNow;
        RaiseChallenge(kind);
    }

    private void RaiseChallenge(string kind) =>
        Raise(() => FillChallenge?.Invoke(this, new FillChallengeEventArgs(kind, _originalEmail)));

    private void ResumeAutoFill()
    {
        _challengePaused = false;
        _pausedKind = "";
        // v0.50 (Item 10 — MANUAL DOB): clear the DOB latch. (The
        // old engine resetDobNext call is DELETED with the auto-fill
        // — the engine holds no DOB Next counter anymore.)
        _waitingDobNext = false;
        _dobNextStuckReported = false;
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
var E=window.OAMFillEngine;var R={filled:[],clickedNext:false,step:'unknown',challenge:'',pageError:'',takenError:false,blocked:'',done:false,currentEmailValue:'',newEmailClicked:false,waiting:false,needRecoveryEmail:false,recoveryClicked:false,recoverySkipped:false,needRecoverySkipManual:false,waitingRecoverySkip:false,recoveryTyped:false,dobFailure:'',dobLog:'',writeFailure:'',setupClicked:false,setupStuck:false,needDob:false,dobTyped:'',noticeNoButton:false,noticeDiag:'',noticeClicked:false};
if(!E)return JSON.stringify(R);
var d=__FILL_JSON__;
var host=location.host.toLowerCase();
// v0.42 (Edge live): a post-creation overlay can sit on the inbox
// page too — ask the engine first (same Item B pattern as
// account.microsoft.com below); only a plain inbox is done.
if(host==='outlook.live.com'&&(location.pathname.indexOf('/mail')===0||location.pathname.indexOf('/owa')===0)){var _os=E.detectStep();if(_os!=='notice'&&_os!=='passkey'&&_os!=='staysignedin'){R.done=true;return JSON.stringify(R);}}
// v0.25 (Item 10): post-creation landing — after the notice /
// passkey / stay-signed-in steps the browser lands on the Microsoft
// account home page, NOT the inbox. That IS done (the account
// exists); without this FillFinished never fires (no auto-save,
// no 2FA queue) and the window just sits there. Only '/' —
// /security and /proofs/* are wizard pages, never done.
// v0.41 (Item B): the notice / passkey / stay-signed-in pages live
// on '/' too — the old short-circuit reported done here WITHOUT
// asking the engine, so the notice OK was never clicked. Ask the
// engine first: a post-creation step falls through to the normal
// flow below (its branch clicks OK/Cancel/No); only a plain home
// page (any other step) is done.
if(host==='account.microsoft.com'&&location.pathname==='/'){var _ps=E.detectStep();if(_ps!=='notice'&&_ps!=='passkey'&&_ps!=='staysignedin'){R.done=true;return JSON.stringify(R);}}
// v0.51 (Item 1): the post-creation step FIRST — before the
// challenge check below (a challenge marker must never shadow the
// notice) and before the watch-mode return (a paused driver must
// still click OK — v0.50 live: the notice sat unclicked while the
// driver was paused, with no log at all). fillStep clicks the
// button and reports waiting=true; no button => noticeNoButton +
// noticeDiag, same as the old path below.
var _pc=E.detectStep();
if(_pc==='notice'||_pc==='passkey'||_pc==='staysignedin'){var _nr=E.fillStep(_pc,d);R.step=_pc;R.noticeClicked=!!_nr.waiting;R.waiting=!!_nr.waiting;R.noticeNoButton=!!_nr.noticeNoButton;R.noticeDiag=_nr.noticeDiag||'';return JSON.stringify(R);}
var ch=E.challengePresent();if(ch){R.challenge=ch;return JSON.stringify(R);}
var bl=E.findBlockError();if(bl){R.blocked=bl;return JSON.stringify(R);}
var step=E.detectStep();R.step=step;
if(step==='done'){R.done=true;return JSON.stringify(R);}
// v0.21 (Item 2): browser startup-setup screen — the engine clicks
// the browser's own Continue/Skip (max 3); report the outcome and
// keep polling so the signup page fills as soon as it appears. This
// runs before the watch-mode return: a setup page is never a
// Microsoft challenge, so it is handled in every state.
if(step==='setup'){var sr=E.fillStep(step,d);R.setupClicked=!!sr.setupClicked;R.setupStuck=!!sr.setupStuck;R.waiting=!!sr.waiting;return JSON.stringify(R);}
if(step==='unknown'||step==='loading')return JSON.stringify(R);
var em=E.findEmail();if(em)R.currentEmailValue=em.value||'';
if(d.watch){if(step==='recovery'){var rf=E.findRecoveryEmailField();R.needRecoveryEmail=(!rf||!rf.value)&&!d.recoveryEmail;R.waitingRecoverySkip=!!d.skipRecovery;R.recoveryTyped=!!(rf&&rf.value);}return JSON.stringify(R);}
if(step==='email'&&d.forceEmail&&em&&em.value&&em.value!==d.forceEmail){E.setNativeValue(em,'');}
var res=E.fillStep(step,d);
R.newEmailClicked=!!res.newEmailClicked;R.waiting=!!res.waiting;R.needRecoveryEmail=!!res.needRecoveryEmail;R.recoveryClicked=!!res.recoveryClicked;R.recoverySkipped=!!res.recoverySkipped;R.needRecoverySkipManual=!!res.needRecoverySkipManual;R.filled=res.fields||[];R.dobFailure=res.dobFailure||'';R.dobLog=res.dobLog||'';R.writeFailure=res.writeFailure||'';R.needDob=!!res.needDob;R.dobTyped=res.dobTyped||'';R.noticeNoButton=!!res.noticeNoButton;R.noticeDiag=res.noticeDiag||'';
if(res.newEmailClicked||res.waiting)return JSON.stringify(R);
if(res.needRecoveryEmail)return JSON.stringify(R);
if(res.needRecoverySkipManual)return JSON.stringify(R);
if(res.needDob)return JSON.stringify(R);
if(res.noticeNoButton)return JSON.stringify(R);
if(step==='email'&&em){var tk=E.findTakenError(em);if(tk){R.takenError=true;R.pageError=tk.substring(0,120);}}
if(!R.pageError){try{var al=document.querySelectorAll('[role=""alert""],[aria-live=""assertive""]');for(var i=0;i<al.length;i++){var t=(al[i].innerText||'').trim();if(t){R.pageError=t.substring(0,120);break;}}}catch(e){}}
if(res.filled&&E.allStepFieldsFilled(step,d)){R.clickedNext=E.clickNext();}
return JSON.stringify(R);
}catch(e){return JSON.stringify({filled:[],clickedNext:false,step:'unknown',challenge:'',pageError:'',takenError:false,blocked:'',done:false,currentEmailValue:'',newEmailClicked:false,waiting:false,needDob:false,dobTyped:'',noticeNoButton:false,noticeDiag:'',error:String((e&&e.message)||e)});}})()";

    // v0.25 (Item 10): thin per-tick driver for the two-step-
    // verification wizard — one call to E.twoFactorStep(), nothing
    // else. C# decides what the result means (save the key, generate
    // the code, pause for the user, finish). IDENTICAL text to
    // BrowserWindow.TwoFactorDriverScript — the same wizard, the same
    // driver, whichever window runs it.
    private const string TwoFactorDriverScript = @"(function(){try{
var E=window.OAMFillEngine;var R={step:'unknown',key:'',recoveryCode:'',needIdentity:false,needSignIn:false,needOther:false,needCode:false,codeInputMissing:false,keyUnreadable:false,keyDiag:'',noAdvanceButton:false,diag:'',diagRepeat:false,noticeDiag:'',settling:false,done:false,waiting:false,action:''};
if(!E)return JSON.stringify(R);
// v0.51 (Item 1): the post-creation notice / passkey /
// stay-signed-in interstitial can sit between creation-finish and
// the wizard — click it here (the creation driver is already
// finished), else the wizard stalls on 'unknown' with no log at all
// (v0.50 live: the 3-minute silent gap). Only the three
// post-creation steps are intercepted; a wizard page reports
// 'unknown' from detectStep and falls through untouched.
var _ps=E.detectStep();
if(_ps==='notice'||_ps==='passkey'||_ps==='staysignedin'){try{E.fillStep(_ps,{});}catch(e){}R.step=_ps;R.waiting=true;R.action='postcreation';try{R.noticeDiag=E.noticeDiagText?E.noticeDiagText():'';}catch(e2){}return JSON.stringify(R);}
var o=E.twoFactorStep();R.step=o.step||'unknown';R.key=o.key||'';R.recoveryCode=o.recoveryCode||'';R.needIdentity=!!o.needIdentity;R.needSignIn=!!o.needSignIn;R.needOther=!!o.needOther;R.needCode=!!o.needCode;R.codeInputMissing=!!o.codeInputMissing;R.keyUnreadable=!!o.keyUnreadable;R.keyDiag=o.keyDiag||'';R.noAdvanceButton=!!o.noAdvanceButton;R.diag=o.diag||'';R.diagRepeat=!!o.diagRepeat;R.settling=!!o.settling;R.done=!!o.done;R.waiting=!!o.waiting;R.action=o.action||'';
return JSON.stringify(R);
}catch(e){return JSON.stringify({step:'unknown',key:'',recoveryCode:'',needIdentity:false,needSignIn:false,needOther:false,needCode:false,codeInputMissing:false,keyUnreadable:false,keyDiag:'',noAdvanceButton:false,diag:'',diagRepeat:false,noticeDiag:'',settling:false,done:false,waiting:false,action:'',error:String((e&&e.message)||e)});}})()";
}
