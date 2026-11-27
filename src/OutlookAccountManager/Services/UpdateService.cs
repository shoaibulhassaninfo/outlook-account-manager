using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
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
public sealed class UpdateService
{
    public const string Owner = "shoaibulhassaninfo";
    public const string Repo = "outlook-account-manager";
    private const string LatestReleaseUrl = "https://api.github.com/repos/shoaibulhassaninfo/outlook-account-manager/releases/latest";

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(30)
    };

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

    public async Task<string> DownloadUpdateAsync(UpdateInfo info, IProgress<int>? progress = null)
    {
        if (string.IsNullOrEmpty(info.DownloadUrl) || string.IsNullOrEmpty(info.FileName))
            throw new InvalidOperationException("No installer download link in the latest release.");
        var dest = Path.Combine(Path.GetTempPath(), info.FileName);
        using var response = await Http.GetAsync(info.DownloadUrl, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength;
        await using var stream = await response.Content.ReadAsStreamAsync();
        await using var file = File.Create(dest);
        var buffer = new byte[81920];
        long read = 0; int n;
        while ((n = await stream.ReadAsync(buffer)) > 0)
        {
            await file.WriteAsync(buffer.AsMemory(0, n));
            read += n;
            if (total.HasValue && total.Value > 0) progress?.Report((int)(read * 100 / total.Value));
        }
        if (total.HasValue && new FileInfo(dest).Length != total.Value)
            throw new InvalidOperationException("Download incomplete — file size does not match the release.");
        if (!string.IsNullOrEmpty(info.Sha256))
        {
            using var sha = SHA256.Create();
            await using var f = File.OpenRead(dest);
            var hash = Convert.ToHexString(await sha.ComputeHashAsync(f)).ToLowerInvariant();
            if (hash != info.Sha256)
            {
                try { File.Delete(dest); } catch { }
                throw new InvalidOperationException("Download failed the hash check — file deleted, update cancelled.");
            }
        }
        return dest;
    }

    /// <summary>Starts the installer and closes this app so the in-place upgrade can replace files.</summary>
    public static void LaunchInstallerAndExit(string installerPath)
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = installerPath,
            UseShellExecute = true
        });
        System.Windows.Application.Current.Shutdown();
    }
}
