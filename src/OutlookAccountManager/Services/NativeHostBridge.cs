// Bridge between the main app and the browser-extension native messaging host.
// The extension (Edge/Chrome, MV3) talks to OutlookAccountManager.NativeHost
// (a plain console exe) over stdio; that host reads the pending fill data
// this class writes, and writes back the accepted username when the
// extension's "already taken" auto-retry lands on a free variant.
// All methods here are safe to call from the UI thread: nothing throws
// except WritePendingFill, which rethrows as IOException with a clear
// message so the caller can show it.
using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using OutlookAccountManager.Models;

namespace OutlookAccountManager.Services;

public static class NativeHostBridge
{
    private const string HostName = "com.outlookaccountmanager.host";

    // Stable extension ID (v0.05): the manifest.json "key" is the public
    // half of an RSA key pair; Chrome derives the extension ID from it
    // (first 16 bytes of SHA256 of the DER public key, a-p encoded), so
    // the ID is the SAME for every install and is known BEFORE the
    // extension is ever loaded. The private key is NOT in the repo —
    // it lives only in the delivery folder (extension-private-key.pem).
    // One click registers: no "copy the ID and register again" step.
    public const string ExtensionId = "olehidhfohbflniiddcfibgjmebaikpn";

    // Stable Firefox extension ID (v0.06): the Firefox manifest's
    // browser_specific_settings.gecko.id — the native host manifest for
    // Firefox lists this ID in allowed_extensions (Firefox has no
    // Chrome-style "key" derivation).
    public const string FirefoxGeckoId = "outlook-am@shoaibazeez.com";

    public static string HostDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OutlookAccountManager", "NativeHost");

    public static string ManifestPath => Path.Combine(HostDir, HostName + ".json");

    // Firefox host manifest (v0.06): same host exe, Firefox format
    // (allowed_extensions instead of allowed_origins).
    public static string FirefoxManifestPath => Path.Combine(HostDir, HostName + ".firefox.json");

    public static string PendingDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OutlookAccountManager", "native-host");

    public static string PendingFillPath => Path.Combine(PendingDir, "pending-fill.json");

    // v0.17 (Task 1): per-entry FIFO fill queue. WritePendingFill no
    // longer overwrites ONE shared file — it enqueues one file per
    // entry under pending-fills\queue\, and the native host hands each
    // browser the OLDEST unclaimed file (atomic File.Move claim), so
    // a slow browser still gets its OWN entry's fill. PendingFillPath
    // (above) stays as the LEGACY single file: the host only reads it
    // when the queue is empty, so an older app build keeps working.
    public static string PendingFillQueueDir => Path.Combine(PendingDir, "pending-fills", "queue");

    public static string PendingFillClaimedDir => Path.Combine(PendingDir, "pending-fills", "claimed");

    // Unclaimed fills older than this are abandoned-batch leftovers.
    private static readonly TimeSpan PendingFillTtl = TimeSpan.FromMinutes(30);

    public static string AcceptedPath => Path.Combine(PendingDir, "accepted-username.json");

    // v0.08: the extension reports a Microsoft creation block here (same
    // pattern as accepted-username). The app polls it and records the
    // outcome — created / blocked + page error — so the user sees the
    // real creation rate. Reporting only, never a bypass.
    public static string BlockedPath => Path.Combine(PendingDir, "blocked-creation.json");

    // v0.14: the extension reports a COMPLETED fill here (same pattern as
    // blocked-creation). The native host writes it on "fillDone" (external
    // browsers have no BrowserWindow, so there is no FillFinished event
    // to hook); the app polls it on the 2-second resource timer and
    // auto-saves the matching single / bulk account into the Manager.
    public static string CompletedPath => Path.Combine(PendingDir, "completed-creation.json");

    // v0.16 (Task 3, F5): the extension reports a PAUSE for a challenge
    // here (same pattern as blocked/completed). The native host writes
    // it on "fillChallenge"; the app polls it on the 2-second resource
    // timer and shows Paused for that kind (StateForKind mapping).
    public static string ChallengePath => Path.Combine(PendingDir, "challenge.json");

    // v0.17 (Task 1): the extension reports a DOB that would not fill
    // here (same pattern as blocked/completed/challenge), with the
    // engine's reason. The native host writes it on "dobFailed"; the
    // app polls it on the 2-second resource timer and logs WHY.
    public static string DobFailedPath => Path.Combine(PendingDir, "dob-failed.json");

    // v0.18 (Item 2): the LIVE extension identifies itself here
    // (same pattern as dob-failed). The native host writes it on
    // "hello" (version + browser kind); the app polls it on the
    // 2-second resource timer and shows the version actually
    // running in the browser — a stale manually-installed .xpi is
    // otherwise invisible.
    public static string ExtensionVersionPath => Path.Combine(PendingDir, "extension-version.json");

    // The installer ships the extension folder next to the main exe.
    public static string InstalledExtensionDir =>
        Path.Combine(AppContext.BaseDirectory, "extension");

    // The installed host exe (next to the main exe, under NativeHost\).
    public static string? FindInstalledHostExe()
    {
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "NativeHost",
                "OutlookAccountManager.NativeHost.exe");
            return File.Exists(path) ? path : null;
        }
        catch
        {
            return null;
        }
    }

    // Writes the fill data the extension's native host will hand out.
    // dob is written as "yyyy-MM-dd" (or "" when unknown); nothing else
    // is included. Passwords come from the form / Credential Manager and
    // are only ever written here as part of the pending fill session.
    // v0.17 (Task 1): ENQUEUE, not overwrite — one file per entry in
    // pending-fills\queue\ (claimId + createdAtUtc inside, so the host
    // can claim the oldest unclaimed fill and reclaim it by claimId
    // after a service-worker restart). The old single-file overwrite
    // is exactly what lost slow browsers their fill (or handed them
    // the next entry's). Expired unclaimed files (>30 min) are pruned
    // best-effort on enqueue.
    public static void WritePendingFill(BrowserFillData fill, string originalEmail, string lang = "en")
    {
        try
        {
            Directory.CreateDirectory(PendingFillQueueDir);
            string claimId = Guid.NewGuid().ToString("N");
            string createdAtUtc = DateTime.UtcNow.ToString("o");
            var payload = new Dictionary<string, string>
            {
                ["email"] = fill.Email ?? "",
                ["username"] = fill.Username ?? "",
                ["password"] = fill.Password ?? "",
                ["firstName"] = fill.FirstName ?? "",
                ["lastName"] = fill.LastName ?? "",
                ["dob"] = fill.Dob.HasValue ? fill.Dob.Value.ToString("yyyy-MM-dd") : "",
                ["country"] = fill.Country ?? "",
                ["recoveryEmail"] = fill.RecoveryEmail ?? "",
                // v0.14 (Task 4): string dict, so the bool travels as
                // "true"/"false" — content.js normalizes both forms.
                ["skipRecovery"] = fill.SkipRecoveryEmail ? "true" : "false",
                ["originalEmail"] = originalEmail ?? "",
                ["lang"] = string.IsNullOrEmpty(lang) ? "en" : lang,
                ["claimId"] = claimId,
                ["createdAtUtc"] = createdAtUtc
            };
            string json = JsonSerializer.Serialize(payload);
            string fileName = "fill-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff")
                + "-" + claimId.Substring(0, 8) + ".json";
            File.WriteAllText(Path.Combine(PendingFillQueueDir, fileName), json);
            PruneExpiredPendingFills();
        }
        catch (Exception ex)
        {
            throw new IOException("Pending fill data likhte waqt error: " + ex.Message, ex);
        }
    }

    // Best-effort prune of expired unclaimed queue files (>30 min) —
    // an abandoned batch must never be claimed by a later signup.
    // Never throws (a prune failure must not break the enqueue).
    private static void PruneExpiredPendingFills()
    {
        try
        {
            if (!Directory.Exists(PendingFillQueueDir)) return;
            var now = DateTime.UtcNow;
            foreach (string path in Directory.GetFiles(PendingFillQueueDir, "fill-*.json"))
            {
                try
                {
                    string json = File.ReadAllText(path);
                    DateTime createdAt = File.GetCreationTimeUtc(path);
                    try
                    {
                        using var doc = JsonDocument.Parse(json);
                        if (doc.RootElement.TryGetProperty("createdAtUtc", out var v)
                            && v.ValueKind == JsonValueKind.String
                            && DateTime.TryParse(v.GetString(), null,
                                System.Globalization.DateTimeStyles.RoundtripKind, out var at))
                            createdAt = DateTime.SpecifyKind(at, DateTimeKind.Utc);
                    }
                    catch { /* malformed: fall back to the file time */ }
                    if (now - createdAt > PendingFillTtl) File.Delete(path);
                }
                catch { /* one bad file never blocks the rest */ }
            }
        }
        catch { /* prune is best effort */ }
    }

    // If the extension reported an accepted username variant, returns it
    // (and deletes the file so it is only consumed once). Else null.
    public static (string OriginalEmail, string Username)? TryTakeAcceptedUsername()
    {
        try
        {
            if (!File.Exists(AcceptedPath)) return null;
            string json = File.ReadAllText(AcceptedPath);
            try { File.Delete(AcceptedPath); } catch { /* best effort */ }
            using var doc = JsonDocument.Parse(json);
            string originalEmail = GetString(doc.RootElement, "originalEmail");
            string username = GetString(doc.RootElement, "username");
            if (string.IsNullOrWhiteSpace(username)) return null;
            return (originalEmail, username);
        }
        catch
        {
            return null;
        }
    }

    // If the extension reported a completed fill, returns it (and
    // deletes the file so it is only consumed once). Else null.
    public static string? TryTakeCompletedCreation()
    {
        try
        {
            if (!File.Exists(CompletedPath)) return null;
            string json = File.ReadAllText(CompletedPath);
            try { File.Delete(CompletedPath); } catch { /* best effort */ }
            using var doc = JsonDocument.Parse(json);
            string originalEmail = GetString(doc.RootElement, "originalEmail");
            if (string.IsNullOrWhiteSpace(originalEmail)) return null;
            return originalEmail;
        }
        catch
        {
            return null;
        }
    }

    // If the extension reported a Microsoft creation block, returns it
    // (and deletes the file so it is only consumed once). Else null.
    public static (string OriginalEmail, string Text)? TryTakeBlockedCreation()
    {
        try
        {
            if (!File.Exists(BlockedPath)) return null;
            string json = File.ReadAllText(BlockedPath);
            try { File.Delete(BlockedPath); } catch { /* best effort */ }
            using var doc = JsonDocument.Parse(json);
            string originalEmail = GetString(doc.RootElement, "originalEmail");
            string text = GetString(doc.RootElement, "text");
            if (string.IsNullOrWhiteSpace(text)) return null;
            return (originalEmail, text);
        }
        catch
        {
            return null;
        }
    }

    // If the extension reported a pause for a challenge, returns it (and
    // deletes the file so it is only consumed once). Else null. The kind
    // is the fill-engine kind ("captcha"/"phone"/"otp"/"recovery"/
    // "presshold"/"taken") — the caller maps it via
    // VerificationService.StateForKind.
    public static (string OriginalEmail, string Kind)? TryTakeChallenge()
    {
        try
        {
            if (!File.Exists(ChallengePath)) return null;
            string json = File.ReadAllText(ChallengePath);
            try { File.Delete(ChallengePath); } catch { /* best effort */ }
            using var doc = JsonDocument.Parse(json);
            string originalEmail = GetString(doc.RootElement, "originalEmail");
            string kind = GetString(doc.RootElement, "kind");
            if (string.IsNullOrWhiteSpace(originalEmail)) return null;
            return (originalEmail, kind);
        }
        catch
        {
            return null;
        }
    }

    // v0.17 (Task 1): if the extension reported a DOB that would not
    // fill, returns it (and deletes the file so it is only consumed
    // once). Else null. The reason is the engine's dobFailure text
    // ("month: option-not-found ...") — the caller logs it so the
    // user sees WHY instead of a silently unfilled DOB.
    public static (string OriginalEmail, string Reason)? TryTakeDobFailed()
    {
        try
        {
            if (!File.Exists(DobFailedPath)) return null;
            string json = File.ReadAllText(DobFailedPath);
            try { File.Delete(DobFailedPath); } catch { /* best effort */ }
            using var doc = JsonDocument.Parse(json);
            string originalEmail = GetString(doc.RootElement, "originalEmail");
            string reason = GetString(doc.RootElement, "reason");
            if (string.IsNullOrWhiteSpace(originalEmail)) return null;
            return (originalEmail, reason);
        }
        catch
        {
            return null;
        }
    }

    // v0.18 (Item 2): reads the LIVE extension version marker
    // WITHOUT deleting it (unlike TryTakeDobFailed — the version
    // must stay visible until a newer hello overwrites it).
    public static (string Version, string Browser)? TryPeekExtensionVersion()
    {
        try
        {
            if (!File.Exists(ExtensionVersionPath)) return null;
            string json = File.ReadAllText(ExtensionVersionPath);
            using var doc = JsonDocument.Parse(json);
            string version = GetString(doc.RootElement, "version");
            string browser = GetString(doc.RootElement, "browser");
            if (string.IsNullOrWhiteSpace(version)) return null;
            return (version, browser);
        }
        catch
        {
            return null;
        }
    }

    // Checks whether the three HKCU native-messaging keys point at an
    // existing manifest file. Windows only; (false, false, false) elsewhere.
    public static (bool Chrome, bool Edge, bool Firefox) HostRegistration()
    {
        bool chrome = false, edge = false, firefox = false;
        if (!OperatingSystem.IsWindows()) return (false, false, false);
        try
        {
            chrome = KeyPointsAtManifest($@"Software\Google\Chrome\NativeMessagingHosts\{HostName}");
            edge = KeyPointsAtManifest($@"Software\Microsoft\Edge\NativeMessagingHosts\{HostName}");
            firefox = KeyPointsAtManifest($@"Software\Mozilla\NativeMessagingHosts\{HostName}");
        }
        catch { /* never throw */ }
        return (chrome, edge, firefox);
    }

    public static bool IsHostRegistered()
    {
        try
        {
            if (!File.Exists(ManifestPath)) return false;
            var (chrome, edge, firefox) = HostRegistration();
            return chrome || edge || firefox;
        }
        catch
        {
            return false;
        }
    }

    // Writes the host manifest + Chrome/Edge/Firefox registry keys
    // (Windows only). The extension ID is STABLE (see ExtensionId above
    // — derived from the manifest "key"), so one click registers:
    // allowed_origins always lists the known ID. An explicit extensionId
    // overrides it (used by the host exe's --extension-id flag). Never throws.
    // Firefox (v0.06) gets its own manifest (allowed_extensions with the
    // Gecko ID) + the Mozilla registry key in the same click.
    // Returns a short code (the UI translates it):
    // "registered" | "windows-only" | "failed: <detail>".
    public static string RegisterHost(string? extensionId = null)
    {
        if (!OperatingSystem.IsWindows())
            return "windows-only";

        try
        {
            Directory.CreateDirectory(HostDir);

            string exePath = FindInstalledHostExe()
                ?? Path.Combine(AppContext.BaseDirectory, "NativeHost",
                    "OutlookAccountManager.NativeHost.exe");

            var id = string.IsNullOrWhiteSpace(extensionId) ? ExtensionId : extensionId.Trim();
            var allowedOrigins = new List<string> { "chrome-extension://" + id + "/" };

            var manifest = new Dictionary<string, object>
            {
                ["name"] = HostName,
                ["description"] = "Outlook Account Manager native messaging host",
                ["path"] = exePath,
                ["type"] = "stdio",
                ["allowed_origins"] = allowedOrigins
            };
            string json = JsonSerializer.Serialize(manifest,
                new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(ManifestPath, json);

            // Firefox host manifest (v0.06): same exe, Firefox format.
            var firefoxManifest = new Dictionary<string, object>
            {
                ["name"] = HostName,
                ["description"] = "Outlook Account Manager native messaging host",
                ["path"] = exePath,
                ["type"] = "stdio",
                ["allowed_extensions"] = new List<string> { FirefoxGeckoId }
            };
            string ffJson = JsonSerializer.Serialize(firefoxManifest,
                new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(FirefoxManifestPath, ffJson);

            foreach (string browser in new[] { "Google\\Chrome", "Microsoft\\Edge" })
            {
                string keyPath = $@"Software\{browser}\NativeMessagingHosts\{HostName}";
                using var key = Registry.CurrentUser.CreateSubKey(keyPath);
                key?.SetValue("", ManifestPath, RegistryValueKind.String);
            }
            using (var ffKey = Registry.CurrentUser.CreateSubKey($@"Software\Mozilla\NativeMessagingHosts\{HostName}"))
                ffKey?.SetValue("", FirefoxManifestPath, RegistryValueKind.String);

            return "registered";
        }
        catch (Exception ex)
        {
            return "failed: " + ex.Message;
        }
    }

    private static bool KeyPointsAtManifest(string keyPath)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(keyPath);
            if (key is null) return false;
            string? value = key.GetValue("") as string;
            return !string.IsNullOrWhiteSpace(value) && File.Exists(value);
        }
        catch
        {
            return false;
        }
    }

    private static string GetString(JsonElement el, string name)
    {
        try
        {
            return el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString() ?? ""
                : "";
        }
        catch { return ""; }
    }
}
