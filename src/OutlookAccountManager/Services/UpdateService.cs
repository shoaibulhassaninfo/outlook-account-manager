using System;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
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

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(30)
    };

    // Download client: a 71 MB installer at 1-2 MB/s needs 35-70 s, so the
    // 30 s timeout of the API client would cancel it mid-download. The
    // download gets its own client with a generous 15-minute timeout and
    // NO system proxy — a proxy is used only when the user configured one
    // in the app (passed in as proxyArg). Redirects are followed by default.
    private static readonly HttpClient DownloadHttp = CreateDownloadClient(null);

    private static HttpClient CreateDownloadClient(string? proxyArg)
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
            client = new HttpClient(new HttpClientHandler
            {
                UseProxy = true,
                Proxy = new System.Net.WebProxy(proxyArg)
            })
            {
                Timeout = TimeSpan.FromMinutes(15)
            };
        }
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("OutlookAccountManager", AppVersion.Current));
        return client;
    }

    static UpdateService()
    {
        Http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("OutlookAccountManager", AppVersion.Current));
        Http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
    }

    public async Task<UpdateInfo> CheckForUpdateAsync()
    {
        using var response = await Http.GetAsync(LatestReleaseUrl);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException("Update check failed (GitHub returned " + (int)response.StatusCode + ").");
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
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
                var sums = await Http.GetStringAsync(shaUrl);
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

    /// <summary>
    /// Downloads the installer with async streaming. Fixes the old slow
    /// download: the old code shared the API client's 30-second timeout
    /// (which cancels a ~71 MB download at 1-2 MB/s mid-way), and reported
    /// progress to the UI thread on EVERY 80 KB chunk. This version uses a
    /// dedicated client with a 15-minute timeout, a 128 KB buffer, and
    /// throttled progress (max ~5 reports/sec, or every 512 KB) with a
    /// smoothed speed + ETA. SHA256 is still verified afterwards.
    /// proxyArg: the app's configured proxy ("host:port" or with
    /// credentials) — null means direct, no proxy. Never throws for a
    /// cancelled download: OperationCanceledException propagates.
    /// </summary>
    public async Task<string> DownloadUpdateAsync(UpdateInfo info,
        IProgress<DownloadProgress>? progress = null,
        string? proxyArg = null,
        CancellationToken ct = default)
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
        HttpClient client = DownloadHttp;
        bool ownClient = false;
        if (!string.IsNullOrWhiteSpace(proxyArg))
        {
            client = CreateDownloadClient(proxyArg);
            ownClient = true;
        }
        try
        {
            using var response = await client.GetAsync(info.DownloadUrl,
                HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength;
            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            // Retry the create a few times: an AV scan can briefly hold
            // the new file. After 3 attempts, a clear Roman Urdu error.
            FileStream? file = null;
            IOException? lastLock = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try { file = File.Create(dest); lastLock = null; break; }
                catch (IOException ex)
                {
                    lastLock = ex;
                    if (attempt < 2) await Task.Delay(500 * (attempt + 1), ct).ConfigureAwait(false);
                }
            }
            if (file == null) throw new IOException(L.T("Upd_Locked"), lastLock);
            await using var fileStream = file;
            var buffer = new byte[128 * 1024];
            long read = 0; int n;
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
            if (total.HasValue && new FileInfo(dest).Length != total.Value)
                throw new InvalidOperationException("Download incomplete — file size does not match the release.");
            if (!string.IsNullOrEmpty(info.Sha256))
            {
                using var sha = SHA256.Create();
                await using var f = File.OpenRead(dest);
                var hash = Convert.ToHexString(await sha.ComputeHashAsync(f, ct).ConfigureAwait(false)).ToLowerInvariant();
                if (hash != info.Sha256)
                {
                    try { File.Delete(dest); } catch { }
                    throw new InvalidOperationException("Download failed the hash check — file deleted, update cancelled.");
                }
            }
            return dest;
        }
        finally
        {
            if (ownClient) client.Dispose();
        }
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
    /// </summary>
    public static void LaunchInstallerAndExit(string installerPath)
    {
        try
        {
            var appExe = Environment.ProcessPath
                ?? System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName
                ?? Path.Combine(AppContext.BaseDirectory, "OutlookAccountManager.exe");
            var pid = Environment.ProcessId;
            var batPath = Path.Combine(Path.GetTempPath(),
                "OAM-Update-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".bat");
            var bat = "@echo off\r\n" +
                ":wait\r\n" +
                "tasklist /FI \"PID eq " + pid + "\" 2>nul | findstr /I \"" + pid + "\" >nul\r\n" +
                "if %errorlevel%==0 (timeout /t 1 /nobreak >nul & goto wait)\r\n" +
                "\"" + installerPath + "\" /SILENT\r\n" +
                "start \"\" \"" + appExe + "\"\r\n" +
                "(goto) 2>nul & del \"%~f0\"\r\n";
            File.WriteAllText(batPath, bat);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c start \"\" \"" + batPath + "\"",
                UseShellExecute = true,
                WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
            });
        }
        catch
        {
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
