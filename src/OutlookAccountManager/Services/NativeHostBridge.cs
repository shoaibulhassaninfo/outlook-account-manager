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

    // v0.17 (Task 1, reworded v0.50 — MANUAL DOB): the extension
    // reports a DOB-page problem here (same pattern as
    // blocked/completed/challenge), with the engine's reason. The
    // native host writes it on "dobFailed" (marker name kept — it
    // still means "the DOB page needs manual help"); the app polls it
    // on the 2-second resource timer and logs WHY.
    public static string DobFailedPath => Path.Combine(PendingDir, "dob-failed.json");

    // v0.50 (Item 10 — MANUAL DOB): the extension reports the DOB the
    // user TYPED on the page (the engine never fills it). The native
    // host writes it on "dobTyped"; the app polls it on the 2-second
    // resource timer and sets the account record to the typed DOB.
    public static string DobTypedPath => Path.Combine(PendingDir, "dob-typed.json");

    // v0.40 (routing watchdog): the extension's liveness heartbeat
    // (same pattern as the extension version). The native host writes
    // it on "fillStatus" (every fill step change); the app PEEKS it
    // on the 2-second resource timer — a fresh `at` proves the
    // extension is alive for that email, a stale/missing file after
    // 45 s means the Extension method has no driver at all.
    public static string FillStatusPath => Path.Combine(PendingDir, "fill-status.json");

    // v0.18 (Item 2): the LIVE extension identifies itself here
    // (same pattern as dob-failed). The native host writes it on
    // "hello" (version + browser kind); the app polls it on the
    // 2-second resource timer and shows the version actually
    // running in the browser — a stale manually-installed .xpi is
    // otherwise invisible.
    public static string ExtensionVersionPath => Path.Combine(PendingDir, "extension-version.json");

    // v0.25 (Item 10, extension path): the 2FA wizard in an installed
    // browser. The app writes the request (which account, which wizard
    // URL); the host serves it to the extension on "getTwoFactor" and
    // writes back the wizard's key / recovery code / done markers (and
    // the extension's code requests), which the app polls on the
    // 2-second resource timer. Same pattern as completed-creation.
    public static string TwoFactorRequestPath => Path.Combine(PendingDir, "two-factor-request.json");
    public static string TwoFactorCodePath => Path.Combine(PendingDir, "two-factor-code.json");
    public static string TwoFactorCodeRequestPath => Path.Combine(PendingDir, "two-factor-code-request.json");
    public static string TwoFactorKeyPath => Path.Combine(PendingDir, "two-factor-key.json");
    public static string TwoFactorRecoveryCodePath => Path.Combine(PendingDir, "two-factor-recovery-code.json");
    public static string TwoFactorDonePath => Path.Combine(PendingDir, "two-factor-done.json");
    // v0.41 (Item F): the user clicked Close in the finish-confirm
    // dialog — the app writes this file; the host serves it to the
    // extension on "getTwoFactorCloseTab" (once), and the extension
    // closes its wizard tab. Served-once so a stale request never
    // closes a later wizard's tab.
    public static string TwoFactorCloseTabPath => Path.Combine(PendingDir, "two-factor-close-tab.json");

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

    // v0.25 (Item 10, extension path): tells the extension's 2FA
    // wizard which account to set up and where to start (EnableTfa
    // primary, /additional fallback). The native host serves it on
    // "getTwoFactor" (and deletes it there — one wizard per request;
    // a lost request is covered by the app's 120 s fallback to a
    // fresh built-in window). Never throws: a failed write must not
    // break the wizard start (the caller logs it).
    public static void WriteTwoFactorRequest(string email, string url)
    {
        try
        {
            Directory.CreateDirectory(PendingDir);
            var payload = new Dictionary<string, string>
            {
                ["email"] = email ?? "",
                ["url"] = url ?? "",
                ["at"] = DateTime.UtcNow.ToString("o")
            };
            File.WriteAllText(TwoFactorRequestPath, JsonSerializer.Serialize(payload));
        }
        catch { /* best effort — the 120 s fallback covers a lost request */ }
    }

    // v0.41 (Item F): the user clicked Close in the finish-confirm
    // dialog — ask the extension (via the host) to close its wizard
    // tab. Same file pattern as WriteTwoFactorRequest.
    public static void WriteTwoFactorCloseTab(string email)
    {
        try
        {
            Directory.CreateDirectory(PendingDir);
            var payload = new Dictionary<string, string>
            {
                ["email"] = email ?? "",
                ["at"] = DateTime.UtcNow.ToString("o")
            };
            File.WriteAllText(TwoFactorCloseTabPath, JsonSerializer.Serialize(payload));
        }
        catch { /* best effort — the tab stays open, the user closes it by hand */ }
    }

    // v0.25 (Item 10, extension path): answers the extension's TOTP
    // code request — a FRESH 6-digit code generated by the app from
    // the key the wizard already showed (TotpService). The host
    // serves it on "getTwoFactorCode" and deletes it there (one-shot:
    // a code is only valid for 30 s, never served twice). The code
    // is never logged and never stored anywhere else.
    public static void WriteTwoFactorCode(string email, string code)
    {
        try
        {
            Directory.CreateDirectory(PendingDir);
            var payload = new Dictionary<string, string>
            {
                ["email"] = email ?? "",
                ["code"] = code ?? "",
                ["at"] = DateTime.UtcNow.ToString("o")
            };
            File.WriteAllText(TwoFactorCodePath, JsonSerializer.Serialize(payload));
        }
        catch { /* best effort — the extension keeps asking */ }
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

    // v0.50 (Item 10 — MANUAL DOB): if the extension reported the DOB
    // the user typed on the page, returns it (and deletes the file so
    // it is only consumed once). Else null. The dob is "yyyy-MM-dd".
    public static (string OriginalEmail, string Dob)? TryTakeDobTyped()
    {
        try
        {
            if (!File.Exists(DobTypedPath)) return null;
            string json = File.ReadAllText(DobTypedPath);
            try { File.Delete(DobTypedPath); } catch { /* best effort */ }
            using var doc = JsonDocument.Parse(json);
            string originalEmail = GetString(doc.RootElement, "originalEmail");
            string dob = GetString(doc.RootElement, "dob");
            if (string.IsNullOrWhiteSpace(originalEmail) || string.IsNullOrWhiteSpace(dob)) return null;
            return (originalEmail, dob);
        }
        catch
        {
            return null;
        }
    }

    // v0.25 (Item 10, extension path): the wizard's markers, written
    // by the native host. Each is consumed ONCE (file deleted on
    // take), like TryTakeCompletedCreation. The key / recovery code /
    // done markers are the extension path's ONLY outcome signal —
    // the app polls them on the 2-second resource timer.
    public static (string Email, string Key)? TryTakeTwoFactorKey()
    {
        try
        {
            if (!File.Exists(TwoFactorKeyPath)) return null;
            string json = File.ReadAllText(TwoFactorKeyPath);
            try { File.Delete(TwoFactorKeyPath); } catch { /* best effort */ }
            using var doc = JsonDocument.Parse(json);
            string email = GetString(doc.RootElement, "email");
            string key = GetString(doc.RootElement, "key");
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(key)) return null;
            return (email, key);
        }
        catch
        {
            return null;
        }
    }

    public static (string Email, string Code)? TryTakeTwoFactorRecoveryCode()
    {
        try
        {
            if (!File.Exists(TwoFactorRecoveryCodePath)) return null;
            string json = File.ReadAllText(TwoFactorRecoveryCodePath);
            try { File.Delete(TwoFactorRecoveryCodePath); } catch { /* best effort */ }
            using var doc = JsonDocument.Parse(json);
            string email = GetString(doc.RootElement, "email");
            string code = GetString(doc.RootElement, "code");
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(code)) return null;
            return (email, code);
        }
        catch
        {
            return null;
        }
    }

    public static string? TryTakeTwoFactorDone()
    {
        try
        {
            if (!File.Exists(TwoFactorDonePath)) return null;
            string json = File.ReadAllText(TwoFactorDonePath);
            try { File.Delete(TwoFactorDonePath); } catch { /* best effort */ }
            using var doc = JsonDocument.Parse(json);
            string email = GetString(doc.RootElement, "email");
            if (string.IsNullOrWhiteSpace(email)) return null;
            return email;
        }
        catch
        {
            return null;
        }
    }

    // The extension's TOTP code request (verify-code step): the app
    // answers it by generating a fresh code from the saved key and
    // writing it with WriteTwoFactorCode.
    public static string? TryTakeTwoFactorCodeRequest()
    {
        try
        {
            if (!File.Exists(TwoFactorCodeRequestPath)) return null;
            string json = File.ReadAllText(TwoFactorCodeRequestPath);
            try { File.Delete(TwoFactorCodeRequestPath); } catch { /* best effort */ }
            using var doc = JsonDocument.Parse(json);
            string email = GetString(doc.RootElement, "email");
            if (string.IsNullOrWhiteSpace(email)) return null;
            return email;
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

    // v0.40 (routing watchdog): reads the LIVE extension heartbeat
    // WITHOUT deleting it (like TryPeekExtensionVersion — the
    // heartbeat must stay visible until a newer fillStatus
    // overwrites it). Returns the email + step + write time, or
    // null when no heartbeat was ever written. A stale `at` (or no
    // file at all) 45 s after an Extension-method launch means the
    // extension is not installed in that browser profile.
    public static (string OriginalEmail, string Step, DateTime At)? TryPeekFillStatus()
    {
        try
        {
            if (!File.Exists(FillStatusPath)) return null;
            string json = File.ReadAllText(FillStatusPath);
            using var doc = JsonDocument.Parse(json);
            string originalEmail = GetString(doc.RootElement, "originalEmail");
            string step = GetString(doc.RootElement, "step");
            string atRaw = GetString(doc.RootElement, "at");
            if (string.IsNullOrWhiteSpace(originalEmail)) return null;
            if (!DateTime.TryParse(atRaw, null, System.Globalization.DateTimeStyles.RoundtripKind, out var at)) return null;
            return (originalEmail, step, at);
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
