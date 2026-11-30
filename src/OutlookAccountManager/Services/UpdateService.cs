using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace OutlookAccountManager.Services;

public sealed class UpdateInfo
{
    public bool Available { get; set; }
    public string LatestVersion { get; set; } = "";
    public string? ReleaseUrl { get; set; }
    public string? DownloadUrl { get; set; }
    public string? FileName { get; set; }
    public string? Notes { get; set; }
    public string? Sha256 { get; set; }
}

/// <summary>
/// v0.26 — GitHub API rate limit (403). The check must SOFT-fail on
/// this (friendly "try again later", never a scary error dialog):
/// unauthenticated API calls get 60/hour per IP, and a VPN/shared
/// proxy IP burns through that fast. ResetAt is GitHub's
/// X-RateLimit-Reset (Unix epoch) when the server sent it.
/// </summary>
public sealed class UpdateRateLimitException : InvalidOperationException
{
    public UpdateRateLimitException(string message, DateTimeOffset? resetAt) : base(message) { ResetAt = resetAt; }
    public DateTimeOffset? ResetAt { get; }
}

/// <summary>
/// In-app auto-update. Checks ONLY this app's official GitHub Releases
/// (shoaibulhassaninfo/outlook-account-manager) — no other source, ever.
/// Polite by design: at most once per configured interval, never hammering.
/// </summary>
/// <summary>Rich download progress: bytes, percent, smoothed speed and ETA.</summary>
public sealed class DownloadProgress
{
    public long BytesRead { get; set; }
    public long? TotalBytes { get; set; }
    public int Percent { get; set; }
    /// <summary>Smoothed download speed, bytes per second (0 while unknown).</summary>
    public double SpeedBytesPerSec { get; set; }
    /// <summary>Estimated time left; null while the speed or total is unknown.</summary>
    public TimeSpan? Eta { get; set; }
}

public sealed class UpdateService
{
    public const string Owner = "shoaibulhassaninfo";
    public const string Repo = "outlook-account-manager";
    private const string LatestReleaseUrl = "https://api.github.com/repos/shoaibulhassaninfo/outlook-account-manager/releases/latest";

    /// <summary>
    /// API client for the update CHECK (GitHub releases API, 30 s
    /// timeout). Same proxy rule as the download client: NO system
    /// proxy ever — direct when no proxy is configured, the user's
    /// proxy (credentials via WebProxy.Credentials only, never in the
    /// URI — see CreateDownloadClient) otherwise.
    /// </summary>
    private static HttpClient CreateApiClient(string? proxyArg, string? proxyUser = null, string? proxyPass = null)
    {
        HttpClient client;
        if (string.IsNullOrWhiteSpace(proxyArg))
        {
            client = new HttpClient(new HttpClientHandler { UseProxy = false })
            {
                Timeout = TimeSpan.FromSeconds(30)
            };
        }
        else
        {
            var cleanArg = SanitizeProxyMessage(proxyArg.Contains("://", StringComparison.Ordinal)
                ? proxyArg.Trim()
                : "http://" + proxyArg.Trim());
            var proxy = new WebProxy(cleanArg);
            if (!string.IsNullOrEmpty(proxyUser))
                proxy.Credentials = new NetworkCredential(proxyUser, proxyPass ?? "");
            client = new HttpClient(new HttpClientHandler
            {
                UseProxy = true,
                Proxy = proxy
            })
            {
                Timeout = TimeSpan.FromSeconds(30)
            };
        }
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("OutlookAccountManager", AppVersion.Current));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    // Download client: a 71 MB installer at 1-2 MB/s needs 35-70 s, so the
    // 30 s timeout of the API client would cancel it mid-download. The
    // download gets its own client with a generous 15-minute timeout and
    // NO system proxy — a proxy is used only when the user configured one
    // in the app (passed in as proxyArg). Redirects are followed by default.
    private static readonly HttpClient DownloadHttp = CreateDownloadClient(null);

    /// <summary>
    /// Strips proxy credentials (userinfo) from any message or URI — a
    /// proxy password must NEVER reach the popup, the logs, or an error
    /// message. "http://user:pass@host:port" becomes "http://host:port".
    /// Used on every exception message the updater shows or logs, and on
    /// any proxy URI before it is handed to WebProxy.
    /// </summary>
    public static string SanitizeProxyMessage(string? message)
    {
        if (string.IsNullOrEmpty(message)) return message ?? "";
        return Regex.Replace(message, @"://[^/\s@]+@", "://");
    }

    private static HttpClient CreateDownloadClient(string? proxyArg, string? proxyUser = null, string? proxyPass = null)
    {
        HttpClient client;
        if (string.IsNullOrWhiteSpace(proxyArg))
        {
            client = new HttpClient(new HttpClientHandler { UseProxy = false })
            {
                Timeout = TimeSpan.FromMinutes(15)
            };
        }
        else
        {
            // v0.12 (407 fix — ROOT CAUSE of the 0.11 download failure):
            // .NET IGNORES userinfo in a proxy URI. HttpClientHandler only
            // answers a 407 (Proxy Authentication Required) from
            // WebProxy.Credentials — with Credentials null, EVERY download
            // through an authenticated proxy failed with 407, even with
            // the right login in the URL. So the URI is stripped to a
            // clean host:port and the login travels via Credentials.
            // (Same pattern as ProxyService.TestProxyAsync /
            // GetVisibleIpAsync — the updater never got it.)
            var cleanArg = SanitizeProxyMessage(proxyArg.Contains("://", StringComparison.Ordinal)
                ? proxyArg.Trim()
                : "http://" + proxyArg.Trim());
            var proxy = new WebProxy(cleanArg);
            if (!string.IsNullOrEmpty(proxyUser))
                proxy.Credentials = new NetworkCredential(proxyUser, proxyPass ?? "");
            client = new HttpClient(new HttpClientHandler
            {
                UseProxy = true,
                Proxy = proxy
            })
            {
                Timeout = TimeSpan.FromMinutes(15)
            };
        }
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("OutlookAccountManager", AppVersion.Current));
        return client;
    }

    /// <summary>
    /// v0.15 (Task 11) — the check used to go through a static HttpClient
    /// with the DEFAULT handler, i.e. the SYSTEM proxy, while the download
    /// deliberately uses NO system proxy (a proxy only when the user
    /// configured one in the app). A system proxy that needs auth or
    /// blocks api.github.com therefore killed the CHECK — no popup at
    /// all — even though the download would have worked direct. The
    /// check now takes the same proxy the download uses (clean
    /// host:port + separate credentials) and falls back to direct on a
    /// proxy failure (407 / refused / timeout), exactly like
    /// DownloadUpdateAsync. No proxy = direct, never the system proxy.
    /// There is no CancellationToken here, so an OperationCanceledException
    /// can only be an HttpClient timeout — never a user cancel.
    /// </summary>
    public async Task<UpdateInfo> CheckForUpdateAsync(string? proxyArg = null, string? proxyUser = null, string? proxyPass = null)
    {
        async Task<UpdateInfo> CheckWithAsync(HttpClient client)
        {
            using var response = await client.GetAsync(LatestReleaseUrl).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                // v0.26 (403 fix): READ the body — the old code never did,
                // so a rate limit and a proxy block both surfaced as the
                // same bare "GitHub returned 403". GitHub's rate-limit
                // 403 carries "API rate limit exceeded" in the body plus
                // an X-RateLimit-Reset header (Unix epoch, when the quota
                // refills); a proxy's own 403 has neither.
                var body = "";
                try { body = await response.Content.ReadAsStringAsync().ConfigureAwait(false); } catch { }
                if ((int)response.StatusCode == 403 && body.Contains("rate limit", StringComparison.OrdinalIgnoreCase))
                {
                    DateTimeOffset? reset = null;
                    if (response.Headers.TryGetValues("X-RateLimit-Reset", out var resetVals))
                    {
                        foreach (var v in resetVals)
                        {
                            if (long.TryParse(v, out var epoch)) reset = DateTimeOffset.FromUnixTimeSeconds(epoch);
                            break;
                        }
                    }
                    if (reset == null && response.Headers.TryGetValues("Retry-After", out var retryVals))
                    {
                        foreach (var v in retryVals)
                        {
                            if (int.TryParse(v, out var secs)) reset = DateTimeOffset.UtcNow.AddSeconds(secs);
                            break;
                        }
                    }
                    throw new UpdateRateLimitException("Update check rate-limited by GitHub (403).", reset);
                }
                throw new InvalidOperationException("Update check failed (GitHub returned " + (int)response.StatusCode + ").");
            }
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
            var root = doc.RootElement;
            var tag = root.GetProperty("tag_name").GetString() ?? "";
            var latest = tag.TrimStart('v', 'V');
            string? installerUrl = null, fileName = null, shaUrl = null;
            if (root.TryGetProperty("assets", out var assets))
            {
                foreach (var a in assets.EnumerateArray())
                {
                    var name = a.GetProperty("name").GetString() ?? "";
                    var url = a.GetProperty("browser_download_url").GetString();
                    if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && name.Contains("Setup", StringComparison.OrdinalIgnoreCase))
                    { installerUrl = url; fileName = name; }
                    else if (name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                        shaUrl = url;
                }
            }
            var info = new UpdateInfo
            {
                LatestVersion = latest,
                ReleaseUrl = root.TryGetProperty("html_url", out var h) ? h.GetString() : null,
                Notes = root.TryGetProperty("body", out var b) ? b.GetString() : null,
                DownloadUrl = installerUrl,
                FileName = fileName
            };
            if (Version.TryParse(latest, out var lv) && Version.TryParse(AppVersion.Current, out var cv))
                info.Available = lv > cv && installerUrl != null;
            if (info.Available && shaUrl != null)
            {
                try
                {
                    var sums = await client.GetStringAsync(shaUrl).ConfigureAwait(false);
                    foreach (var line in sums.Split('\n'))
                    {
                        var parts = line.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length >= 2 && parts[1].TrimStart('*') == fileName)
                            info.Sha256 = parts[0].Trim().ToLowerInvariant();
                    }
                }
                catch { /* Hash is best-effort; the download is still size-checked below. */ }
            }
            return info;
        }

        // Proxy first, then ONE direct retry — same rule as the download:
        // a dead or wrongly-logged-in proxy must never block the update.
        if (!string.IsNullOrWhiteSpace(proxyArg))
        {
            using var proxyClient = CreateApiClient(proxyArg, proxyUser, proxyPass);
            try
            {
                return await CheckWithAsync(proxyClient).ConfigureAwait(false);
            }
            catch (HttpRequestException) { /* Proxy check failed — direct retry below. */ }
            catch (OperationCanceledException) { /* Proxy check timed out (no token here, so this is a timeout, never a user cancel) — direct retry below. */ }
            catch (InvalidOperationException) { /* v0.26 (403 fix): the proxy attempt answered with an HTTP error (e.g. the proxy's own 403 on api.github.com) — that is the PROXY's verdict, not GitHub's, so retry direct like any other proxy failure. A rate-limit 403 from the proxy IP is retried direct too (different egress IP); if direct is rate-limited as well, the UpdateRateLimitException propagates to the caller's soft-fail. */ }
        }
        using var directClient = CreateApiClient(null);
        return await CheckWithAsync(directClient).ConfigureAwait(false);
    }

    /// <summary>
    /// Downloads the installer with async streaming. Fixes the old slow
    /// download: the old code shared the API client's 30-second timeout
    /// (which cancels a ~71 MB download at 1-2 MB/s mid-way), and reported
    /// progress to the UI thread on EVERY 80 KB chunk. This version uses a
    /// dedicated client with a 15-minute timeout, a 128 KB buffer, and
    /// throttled progress (max ~5 reports/sec, or every 512 KB) with a
    /// smoothed speed + ETA. SHA256 is still verified afterwards.
    /// proxyArg: the app's configured proxy, clean "http://host:port" —
    /// null means direct, no proxy. proxyUser/proxyPass: the proxy login,
    /// sent ONLY via WebProxy.Credentials (never in the URI — .NET ignores
    /// URI userinfo for proxy auth, see CreateDownloadClient).
    /// v0.12: a proxy attempt that fails with HttpRequestException (e.g.
    /// 407) is retried ONCE direct — GitHub is reachable directly, so a
    /// dead or wrongly-logged-in proxy must never block the update. A 407
    /// gets Upd_ProxyAuthFailed (Roman Urdu + Settings hint); a direct
    /// network failure gets Upd_NetworkFailed. Never throws for a
    /// cancelled download: OperationCanceledException propagates.
    /// v0.15 (Task 11): a proxy attempt that TIMES OUT is retried direct
    /// too — an HttpClient timeout throws TaskCanceledException (an
    /// OperationCanceledException, NOT an HttpRequestException), so the
    /// v0.12 catch never saw it: a hanging proxy killed the update and
    /// was misreported as "cancelled". A timeout with the user's token
    /// NOT cancelled is a network failure (Upd_NetworkFailed), never
    /// Upd_Cancelled; only a real user cancel propagates as cancel.
    /// v0.15 (Task 6) — THREADING CONTRACT: every await in here uses
    /// ConfigureAwait(false), so after the first await this method runs
    /// on a THREAD-POOL thread, and BOTH callbacks fire there — log
    /// (every "Update: ..." line, incl. the proxy-fallback and hash
    /// lines) and progress.Report. That is by design for a service
    /// (never capture the UI context — it would deadlock a modal
    /// ShowDialog caller); callers must marshal. The two callers do:
    /// progress is a Progress&lt;T&gt; built on the UI thread, which
    /// captures the UI SynchronizationContext and runs its handler
    /// there; log forwards to LogService.Log, which marshals its
    /// ObservableCollection mutation to the Dispatcher (see
    /// LogService.MarshalToUi). v0.14 crashed here because Log did a
    /// bare Entries.Add from this pool thread — NotSupportedException,
    /// mid-download. NEVER touch a UI-bound collection (or a UI
    /// control) directly from a log/progress callback in this service.
    /// </summary>
    public async Task<string> DownloadUpdateAsync(UpdateInfo info,
        IProgress<DownloadProgress>? progress = null,
        string? proxyArg = null,
        CancellationToken ct = default,
        Action<string>? log = null,
        string? proxyUser = null,
        string? proxyPass = null)
    {
        if (string.IsNullOrEmpty(info.DownloadUrl) || string.IsNullOrEmpty(info.FileName))
            throw new InvalidOperationException("No installer download link in the latest release.");
        // v0.07 (Task 1): a UNIQUE temp name per attempt. The old FIXED
        // name ("...Temp\OutlookAccountManager-Setup-0.06.exe") meant a
        // stale lock — an old installer still running, or an AV scan —
        // blocked every retry with "being used by another process".
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var unique = Path.GetFileNameWithoutExtension(info.FileName) + "-" + stamp + "-" +
                     Guid.NewGuid().ToString("N").Substring(0, 8) + Path.GetExtension(info.FileName);
        var dest = Path.Combine(Path.GetTempPath(), unique);
        // Best-effort: remove stale installers from earlier attempts (a
        // locked one is simply left alone).
        try
        {
            foreach (var old in Directory.EnumerateFiles(Path.GetTempPath(), "OutlookAccountManager-Setup-*.exe"))
            {
                if (!string.Equals(old, dest, StringComparison.OrdinalIgnoreCase))
                { try { File.Delete(old); } catch { } }
            }
        }
        catch { }
        // One download attempt on the given client (streaming write +
        // size + SHA256 verify). Called at most twice: proxy, then direct.
        async Task<string> AttemptAsync(HttpClient client)
        {
            using var response = await client.GetAsync(info.DownloadUrl,
                HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength;
            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            // Retry the create a few times: an AV scan can briefly hold
            // the new file. After 5 attempts, a clear Roman Urdu error.
            FileStream? file = null;
            IOException? lastLock = null;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try { file = File.Create(dest); lastLock = null; break; }
                catch (IOException ex)
                {
                    lastLock = ex;
                    log?.Invoke("Update: installer create locked, attempt " + (attempt + 1) + "/5 — " + ex.Message);
                    if (attempt < 4) await Task.Delay(500 * (attempt + 1), ct).ConfigureAwait(false);
                }
            }
            if (file == null) throw new IOException(L.T("Upd_Locked"), lastLock);
            log?.Invoke("Update: download writing to " + dest);
            // v0.10 (Task 1) — ROOT CAUSE of the 0.09 lock, found in code:
            // the write FileStream (File.Create = FileShare.None) was
            // declared with `await using` at the top of this method, so it
            // stayed open while the SHA256 check below re-opened the file
            // for reading — the app locked its OWN file and the open
            // failed with "being used by another process" (the
            // "another process" was this app). Every in-app update with
            // a hash failed at exactly this point. The write now lives in
            // its own block: flushed + disposed BEFORE any re-open.
            long read;
            {
                await using var fileStream = file;
                var buffer = new byte[128 * 1024];
                read = 0; int n;
                var started = DateTime.UtcNow;
                var lastReport = started;
                long lastReportedBytes = 0;
                double speedEma = 0;
                void Report(bool force)
                {
                    if (progress == null) return;
                    var now = DateTime.UtcNow;
                    var elapsed = (now - lastReport).TotalSeconds;
                    // Throttle: ~5/sec max, or every 512 KB, or forced (done).
                    if (!force && elapsed < 0.2 && read - lastReportedBytes < 512 * 1024) return;
                    if (elapsed > 0)
                    {
                        double instant = (read - lastReportedBytes) / elapsed;
                        speedEma = speedEma <= 0 ? instant : speedEma * 0.7 + instant * 0.3;
                    }
                    lastReport = now;
                    lastReportedBytes = read;
                    TimeSpan? eta = null;
                    if (total.HasValue && total.Value > 0 && speedEma > 0)
                        eta = TimeSpan.FromSeconds((total.Value - read) / speedEma);
                    progress.Report(new DownloadProgress
                    {
                        BytesRead = read,
                        TotalBytes = total,
                        Percent = total.HasValue && total.Value > 0 ? (int)(read * 100 / total.Value) : 0,
                        SpeedBytesPerSec = speedEma,
                        Eta = eta
                    });
                }
                while ((n = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                    read += n;
                    Report(force: false);
                }
                Report(force: true);
                await fileStream.FlushAsync(ct).ConfigureAwait(false);
            } // fileStream disposed here — the installer file is free now.
            log?.Invoke("Update: download complete, " + read + " bytes, write stream closed.");
            if (total.HasValue && new FileInfo(dest).Length != total.Value)
                throw new InvalidOperationException("Download incomplete — file size does not match the release.");
            if (!string.IsNullOrEmpty(info.Sha256))
            {
                using var sha = SHA256.Create();
                await using var f = await OpenForHashWithRetryAsync(dest, log, ct).ConfigureAwait(false);
                var hash = Convert.ToHexString(await sha.ComputeHashAsync(f, ct).ConfigureAwait(false)).ToLowerInvariant();
                if (hash != info.Sha256)
                {
                    try { File.Delete(dest); } catch { }
                    throw new InvalidOperationException("Download failed the hash check — file deleted, update cancelled.");
                }
                log?.Invoke("Update: SHA256 verified.");
            }
            return dest;
        }

        // v0.12: proxy first (credentials via WebProxy.Credentials), then
        // ONE direct retry — GitHub is reachable directly, so a dead or
        // wrongly-logged-in proxy must never block the update.
        bool proxyAuthFailed = false;
        if (!string.IsNullOrWhiteSpace(proxyArg))
        {
            using var proxyClient = CreateDownloadClient(proxyArg, proxyUser, proxyPass);
            try
            {
                return await AttemptAsync(proxyClient).ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                // Transport-level proxy failure (407 tunnel, refused).
                // Hash/size/cancel problems throw other types and are
                // NOT retried direct. (A timeout is NOT here — it throws
                // TaskCanceledException, see the next catch.)
                var safe = SanitizeProxyMessage(ex.Message);
                proxyAuthFailed = safe.Contains("407", StringComparison.Ordinal)
                    || safe.Contains("Proxy Authentication Required", StringComparison.OrdinalIgnoreCase)
                    || ex.StatusCode == HttpStatusCode.ProxyAuthenticationRequired;
                log?.Invoke("Update: proxy se download nahi hua (" + safe + ") — direct try kar raha hun.");
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // v0.15 (Task 11): an HttpClient TIMEOUT throws
                // TaskCanceledException — an OperationCanceledException,
                // NOT an HttpRequestException — so the catch above never
                // saw it. A hanging proxy used to kill the whole update
                // here AND get misreported as "Download cancelled" (the
                // user never cancelled). A timeout is not a user cancel
                // (ct is not cancelled) and not an auth failure, so it
                // falls through to the direct retry like any other proxy
                // failure; proxyAuthFailed stays false.
                log?.Invoke("Update: proxy se download timeout hua — direct try kar raha hun.");
            }
        }
        try
        {
            return await AttemptAsync(DownloadHttp).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (!ct.IsCancellationRequested)
        {
            if (proxyAuthFailed) throw new InvalidOperationException(L.T("Upd_ProxyAuthFailed"), ex);
            throw new InvalidOperationException(L.T("Upd_NetworkFailed"), ex);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // v0.15 (Task 11): HttpClient timeout (TaskCanceledException).
            // The download stalled — the user did NOT press Cancel, so
            // this must never surface as Upd_Cancelled in the popup. A
            // timeout is a network failure.
            if (proxyAuthFailed) throw new InvalidOperationException(L.T("Upd_ProxyAuthFailed"));
            throw new InvalidOperationException(L.T("Upd_NetworkFailed"));
        }
    }

    /// <summary>
    /// Opens the downloaded installer for the SHA256 read, retrying with
    /// backoff when the file is briefly locked (Windows Defender / AV
    /// scans a freshly written .exe). v0.10: the 0.09 failure was the
    /// app's OWN write handle (FileShare.None) still being open — fixed
    /// by disposing the writer first — but an AV scan can still hold
    /// the file for a moment, so the open is retried, never assumed.
    /// </summary>
    private static async Task<FileStream> OpenForHashWithRetryAsync(string path, Action<string>? log, CancellationToken ct)
    {
        IOException? last = null;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try { return File.OpenRead(path); }
            catch (IOException ex)
            {
                last = ex;
                log?.Invoke("Update: hash read locked, attempt " + (attempt + 1) + "/5 — " + ex.Message);
                if (attempt < 4) await Task.Delay(500 * (attempt + 1), ct).ConfigureAwait(false);
            }
        }
        throw new IOException(L.T("Upd_Locked"), last);
    }

    /// <summary>
    /// v0.07 (Task 1): the 0.06 update failed with "the process cannot
    /// access the file ...Temp\OutlookAccountManager-Setup-0.06.exe
    /// because it is being used by another process". The installer was
    /// launched while THIS app was still alive (and the download used a
    /// fixed temp name — a stale lock blocked every retry). Now the app
    /// writes a small helper .bat and launches it FULLY DETACHED
    /// (cmd /c start), then exits. The bat (1) waits until THIS process
    /// (PID) is gone, (2) runs the installer silently, (3) relaunches
    /// the app (even if the install failed/cancelled — the user is never
    /// left with nothing open), (4) deletes itself. The installer never
    /// runs while the app still holds its files. If the bat cannot be
    /// written or launched, fall back to the old direct launch.
    /// v0.10: the bat ALSO waits until the installer file itself is
    /// free (an AV scan can still hold it after the app exits) — up to
    /// 60 s — before running it, so a stale scan can no longer break
    /// the install either.
    /// </summary>
    public static void LaunchInstallerAndExit(string installerPath, Action<string>? log = null)
    {
        try
        {
            var appExe = Environment.ProcessPath
                ?? System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName
                ?? Path.Combine(AppContext.BaseDirectory, "OutlookAccountManager.exe");
            var pid = Environment.ProcessId;
            var batPath = Path.Combine(Path.GetTempPath(),
                "OAM-Update-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".bat");
            // PowerShell single-quoted path: a ' in the path doubles.
            var psPath = installerPath.Replace("'", "''");
            var bat = "@echo off\r\n" +
                ":wait\r\n" +
                "tasklist /FI \"PID eq " + pid + "\" 2>nul | findstr /I \"" + pid + "\" >nul\r\n" +
                "if %errorlevel%==0 (timeout /t 1 /nobreak >nul & goto wait)\r\n" +
                "powershell -NoProfile -Command \"$t=0; while ($true) { try { $s=[IO.File]::Open('" + psPath + "','Open','Read','None'); $s.Close(); break } catch { $t++; if ($t -gt 120) { break } Start-Sleep -Milliseconds 500 } }\"\r\n" +
                "\"" + installerPath + "\" /SILENT\r\n" +
                "start \"\" \"" + appExe + "\"\r\n" +
                "(goto) 2>nul & del \"%~f0\"\r\n";
            File.WriteAllText(batPath, bat);
            log?.Invoke("Update: helper bat written, launching installer " + installerPath);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c start \"\" \"" + batPath + "\"",
                UseShellExecute = true,
                WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
            });
        }
        catch (Exception ex)
        {
            log?.Invoke("Update: helper launch failed (" + ex.Message + ") — direct launch fallback.");
            // Fallback: old behaviour — launch the installer directly.
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = installerPath,
                    UseShellExecute = true
                });
            }
            catch { }
        }
        System.Windows.Application.Current.Shutdown();
    }
}
