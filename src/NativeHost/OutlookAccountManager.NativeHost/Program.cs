// Outlook Account Manager — native messaging host (Chrome/Edge, MV3).
// Plain .NET 8 console app (no WPF), so it also builds on Linux.
// Two modes:
//   --register [--extension-id <id>]  write the host manifest + registry keys (Windows only)
//   --unregister                      remove the manifest + registry keys (Windows only)
//   (no args)                         native messaging loop on stdin/stdout:
//                                     4-byte little-endian length-prefixed UTF-8 JSON.
//
// Protocol (from the extension's background service worker):
//   {"type":"getFill"}                                   -> {"type":"fill","data":<pending fill JSON or null>}
//   {"type":"getFill","claimId":..}                      -> the SAME fill again (reclaim after a
//                                                           service-worker restart), or null when the
//                                                           claim is gone (already completed)
//   {"type":"usernameAccepted","originalEmail":..,"username":..} -> writes accepted-username.json, {"type":"ok"}
//   {"type":"fillDone","originalEmail":..}               -> writes completed-creation.json, then deletes
//                                                           the claimed queue fill (or legacy
//                                                           pending-fill.json) if it matches, {"type":"ok"}
//   {"type":"fillChallenge","originalEmail":..,"kind":..} -> writes challenge.json, {"type":"ok"}
//   {"type":"dobFailed","originalEmail":..,"reason":..}  -> writes dob-failed.json, {"type":"ok"}
//   {"type":"hello","version":..,"browser":..}          -> writes extension-version.json, {"type":"ok"} (v0.18 Item 2)
//   {"type":"getTwoFactor"}                             -> {"type":"twoFactor","data":<2FA request JSON or null>}
//                                                           (v0.25 Item 10: the app's WriteTwoFactorRequest
//                                                           file, served ONCE then deleted — one wizard per
//                                                           request; a lost request is covered by the app's
//                                                           120 s fallback to a fresh built-in window)
//   {"type":"getTwoFactorCode"}                         -> {"type":"twoFactorCode","email":..,"code":..}
//                                                           (v0.25 Item 10: the app's WriteTwoFactorCode file,
//                                                           served ONCE then deleted — a 30 s code is never
//                                                           served twice) or {"type":"twoFactorCode","code":null}
//   {"type":"requestTwoFactorCode","email":..}          -> writes two-factor-code-request.json, {"type":"ok"}
//                                                           (v0.25 Item 10: the app polls it, generates a
//                                                           fresh TOTP from the saved key, writes the code)
//   {"type":"twoFactorKey","email":..,"key":..}         -> writes two-factor-key.json, {"type":"ok"}
//   {"type":"twoFactorRecoveryCode","email":..,"code":..} -> writes two-factor-recovery-code.json, {"type":"ok"}
//   {"type":"twoFactorDone","email":..}                 -> writes two-factor-done.json, {"type":"ok"}
//   {"type":"getTwoFactorCloseTab"}                      -> {"type":"twoFactorCloseTab","data":<close request JSON or null>}
//                                                           (v0.41 Item F: the app's WriteTwoFactorCloseTab
//                                                           file, served ONCE then deleted — the extension
//                                                           polls it after the wizard finishes; a stale
//                                                           request must never close a later wizard's tab)
//   {"type":"getProxyCredentials","requestId":..,"host":..} -> {"type":"proxyCredentials","requestId":..,
//                                                           "username":..,"password":..} (v0.27 Item 4:
//                                                           saved proxy password from Windows Credential
//                                                           Manager for the extension's proxy auth
//                                                           challenge; username/password null when none
//                                                           saved or not on Windows — never logged)
//   anything else                                        -> {"type":"error","message":"unknown type"}
//
// v0.17 (Task 1): per-entry FIFO fill queue. The old ONE shared
// pending-fill.json is gone as the live channel: the app enqueues one
// file per entry under native-host\pending-fills\queue\, and each
// getFill CLAIMS the oldest unclaimed file (exclusive lock file +
// File.Move into pending-fills\claimed\, landed file re-read and
// verified — v0.18 CI fix: the move-only claim duplicated on
// Windows CI) — a browser that starts slower than the old
// 4s stagger still gets ITS OWN entry's fill instead of the next
// entry's (or none). A getFill carrying a claimId reclaims that same
// claimed file (service-worker restart), never a new entry.
// Unclaimed files expire after 30 minutes (an abandoned batch must
// never be claimed by a later unrelated signup); claimed files expire
// after 24 hours. The legacy single pending-fill.json is still read
// as a fallback when the queue is empty, so an older app build keeps
// working with this host.
//
// Files live under %LocalAppData%\OutlookAccountManager\:
//   NativeHost\com.outlookaccountmanager.host.json   host manifest (Chrome/Edge read it via the registry)
//   native-host\pending-fill.json                    LEGACY single fill (fallback only —
//                                                    the app now enqueues per-entry files)
//   native-host\pending-fills\queue\fill-*.json      unclaimed per-entry fills (one per entry)
//   native-host\pending-fills\claimed\fill-*.json    claimed fills (one per live browser session)
//   native-host\accepted-username.json               written here when the extension reports an accepted variant
//   native-host\completed-creation.json              written here on "fillDone" (v0.14) — the app polls it
//                                                    and auto-saves the completed account into the Manager
//   native-host\challenge.json                       written here on "fillChallenge" (v0.16 Task 3, F5) —
//                                                    the app polls it and shows Paused for the challenge
//   native-host\dob-failed.json                      written here on "dobFailed" (v0.17 Task 1) — the
//                                                    app polls it and logs WHY the DOB did not fill
//   native-host\extension-version.json                 written here on "hello" (v0.18 Item 2) — the
//                                                    app polls it and shows the LIVE extension version
//   native-host\two-factor-request.json                written by the APP (WriteTwoFactorRequest) —
//                                                    the host serves it on "getTwoFactor", once (v0.25 Item 10)
//   native-host\two-factor-code.json                    written by the APP (WriteTwoFactorCode) —
//                                                    the host serves it on "getTwoFactorCode", once (v0.25 Item 10)
//   native-host\two-factor-code-request.json           written here on "requestTwoFactorCode" —
//                                                    the app polls it and answers with a fresh TOTP (v0.25 Item 10)
//   native-host\two-factor-key.json                    written here on "twoFactorKey" —
//                                                    the app polls it and saves the key (v0.25 Item 10)
//   native-host\two-factor-recovery-code.json          written here on "twoFactorRecoveryCode" —
//                                                    the app polls it and saves the code (v0.25 Item 10)
//   native-host\two-factor-done.json                   written here on "twoFactorDone" —
//                                                    the app polls it and completes the setup (v0.25 Item 10)
//
// The extension ID is STABLE (v0.05): manifest.json carries a "key"
// (RSA public key); Chrome derives the ID from it, so the ID is known
// before the extension is ever loaded. --register with no --extension-id
// uses that known ID — one click, no "copy the ID and register again".
// An explicit --extension-id overrides it.
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace OutlookAccountManager.NativeHost;

internal static class Program
{
    private const string HostName = "com.outlookaccountmanager.host";

    // Must match the ID derived from extension/manifest.json "key"
    // (and NativeHostBridge.ExtensionId in the main app).
    private const string KnownExtensionId = "olehidhfohbflniiddcfibgjmebaikpn";

    // Must match the Gecko ID in extension/manifest.firefox.json
    // (and NativeHostBridge.FirefoxGeckoId in the main app).
    private const string FirefoxGeckoId = "outlook-am@shoaibazeez.com";

    // v0.27 (Item 4): Windows Credential Manager, read-only, for the
    // getProxyCredentials reply (the SAVED proxy password — the
    // extension's proxy auth challenge). Same P/Invoke shape as the
    // app's CredentialService (CredRead/CredEnumerate/CredFree);
    // Windows only — guarded by OperatingSystem.IsWindows() at the
    // call site, so Linux dev builds never touch advapi32.
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credPtr);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CredEnumerate(string? filter, uint flags, out int count, out IntPtr credentials);
    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr cred);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CREDENTIAL
    {
        public uint Flags; public uint Type;
        public string TargetName; public string Comment;
        public long LastWritten; public uint CredentialBlobSize;
        public IntPtr CredentialBlob; public uint Persist;
        public uint AttributeCount; public IntPtr Attributes;
        public string TargetAlias; public string UserName;
    }

    // Test seam (v0.17 fix — Windows CI): the queue-race test runs the
    // host with an isolated data dir. .NET on Linux resolves
    // LocalApplicationData from $XDG_DATA_HOME / $HOME, so the test
    // could redirect it with env vars — but on Windows the shell
    // known-folder API IGNORES the LOCALAPPDATA env var and always
    // returns the real user profile, so the test host read an empty
    // real dir (every getFill null, marker written elsewhere) and CI
    // went red while Linux stayed green. When OAM_HOST_DATADIR is
    // set, it wins on BOTH platforms. Production never sets it.
    private static string LocalAppData =>
        Environment.GetEnvironmentVariable("OAM_HOST_DATADIR") is string d && !string.IsNullOrWhiteSpace(d)
            ? d
            : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    private static string HostDir =>
        Path.Combine(LocalAppData, "OutlookAccountManager", "NativeHost");

    private static string ManifestPath =>
        Path.Combine(HostDir, HostName + ".json");

    private static string FirefoxManifestPath =>
        Path.Combine(HostDir, HostName + ".firefox.json");

    private static string PendingDir =>
        Path.Combine(LocalAppData, "OutlookAccountManager", "native-host");

    private static string PendingFillPath =>
        Path.Combine(PendingDir, "pending-fill.json");

    // v0.17 (Task 1): per-entry FIFO fill queue (see header). One file
    // per entry; a getFill claims the oldest unclaimed file from
    // queue\ to claimed\ — under an EXCLUSIVE LOCK FILE (v0.18 CI
    // fix: File.Move alone duplicated on Windows CI), then verifies
    // the landed file's claimId before returning it.
    private static string PendingFillsDir =>
        Path.Combine(PendingDir, "pending-fills");

    private static string PendingFillQueueDir =>
        Path.Combine(PendingFillsDir, "queue");

    private static string PendingFillClaimedDir =>
        Path.Combine(PendingFillsDir, "claimed");

    // v0.18 CI fix (run 46234038280): per-entry claim locks. A lock
    // file is created with FileMode.CreateNew + FileShare.None — the
    // OS grants it to exactly one process, so two hosts racing on
    // the same entry can never both win it. A lock older than 60s
    // is a dead owner's leftover and may be stolen once.
    private static string PendingFillLocksDir =>
        Path.Combine(PendingFillsDir, "locks");

    private static readonly TimeSpan ClaimLockStaleAfter = TimeSpan.FromSeconds(60);

    // Unclaimed fills older than this are abandoned-batch leftovers —
    // never hand one to a later unrelated signup.
    private static readonly TimeSpan UnclaimedFillTtl = TimeSpan.FromMinutes(30);

    // A claimed fill outlives a slow signup (CAPTCHA, user typing) —
    // a day is the abandonment bound, not a session bound.
    private static readonly TimeSpan ClaimedFillTtl = TimeSpan.FromHours(24);

    private static string AcceptedPath =>
        Path.Combine(PendingDir, "accepted-username.json");

    // v0.08: the extension reports a Microsoft creation block here; the
    // app polls it (same pattern as accepted-username) and records the
    // outcome — created / blocked + page error — so the user sees the
    // real creation rate. Reporting only, never a bypass.
    private static string BlockedPath =>
        Path.Combine(PendingDir, "blocked-creation.json");

    // v0.14: the extension reports a COMPLETED fill here (same pattern as
    // blocked-creation). External browsers have no BrowserWindow, so the
    // app has no FillFinished event to hook — this marker file is the
    // completion signal instead; the app polls it and auto-saves the
    // matching account into the Manager.
    private static string CompletedPath =>
        Path.Combine(PendingDir, "completed-creation.json");

    // v0.16 (Task 3, F5): the extension reports a PAUSE for a challenge
    // here (same pattern as blocked/completed). External browsers have
    // no FillChallenge event either — without this marker the pill
    // never leaves Ready on the Extension fill method, even while the
    // user is stuck on a CAPTCHA in the browser. The app polls it on
    // the 2-second resource timer and shows Paused for that kind.
    private static string ChallengePath =>
        Path.Combine(PendingDir, "challenge.json");

    // v0.17 (Task 1, reworded v0.50 — MANUAL DOB): the extension
    // reports a DOB-page problem here (same pattern as
    // blocked/completed/challenge) with the engine's reason — the app
    // polls it on the 2-second resource timer and logs WHY, so the
    // user is never left guessing. (Marker name kept — it still means
    // "the DOB page needs manual help".)
    private static string DobFailedPath =>
        Path.Combine(PendingDir, "dob-failed.json");

    // v0.50 (Item 10 — MANUAL DOB): the extension reports the DOB the
    // user TYPED on the page (the engine never fills it) — same
    // pattern as dob-failed. The app polls it on the 2-second
    // resource timer and sets the account record to the typed DOB.
    private static string DobTypedPath =>
        Path.Combine(PendingDir, "dob-typed.json");

    // v0.40 (routing watchdog): the extension's liveness heartbeat —
    // forwarded from background.js on every fillStatus change. The
    // app PEEKS this file (never consumes it): a fresh `at` proves
    // the extension is alive in the browser; a stale or missing file
    // after 45 s means the Extension method has no driver at all.
    private static string FillStatusPath =>
        Path.Combine(PendingDir, "fill-status.json");

    // v0.18 (Item 2): the LIVE extension identifies itself here
    // (same pattern as dob-failed) with its version + browser kind
    // — the app polls it on the 2-second resource timer and shows
    // the version actually running in the browser, so a stale
    // manually-installed .xpi is visible instead of silent.
    private static string ExtensionVersionPath =>
        Path.Combine(PendingDir, "extension-version.json");

    // v0.25 (Item 10, extension path): the 2FA wizard in an installed
    // browser — same marker pattern as completed-creation. The app
    // writes the request + the TOTP code; the host writes the key /
    // recovery code / done markers and the code request.
    private static string TwoFactorRequestPath =>
        Path.Combine(PendingDir, "two-factor-request.json");

    private static string TwoFactorCodePath =>
        Path.Combine(PendingDir, "two-factor-code.json");

    private static string TwoFactorCodeRequestPath =>
        Path.Combine(PendingDir, "two-factor-code-request.json");

    private static string TwoFactorKeyPath =>
        Path.Combine(PendingDir, "two-factor-key.json");

    private static string TwoFactorRecoveryCodePath =>
        Path.Combine(PendingDir, "two-factor-recovery-code.json");

    private static string TwoFactorDonePath =>
        Path.Combine(PendingDir, "two-factor-done.json");

    // v0.41 (Item F): the app's close-tab request (the user clicked
    // Close in the finish-confirm dialog) — served ONCE on
    // "getTwoFactorCloseTab", like getTwoFactor.
    private static string TwoFactorCloseTabPath =>
        Path.Combine(PendingDir, "two-factor-close-tab.json");

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length > 0 && args[0] == "--register")
            {
                string? extensionId = null;
                for (int i = 1; i < args.Length - 1; i++)
                {
                    if (args[i] == "--extension-id")
                        extensionId = args[i + 1];
                }
                return Register(extensionId);
            }

            if (args.Length > 0 && args[0] == "--unregister")
                return Unregister();

            RunLoop();
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[NativeHost] fatal: " + ex.Message);
            return 1;
        }
    }

    // ---------- registration ----------

    private static int Register(string? extensionId)
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.WriteLine("Native host registration must run on Windows.");
            Console.WriteLine("Manifest path would be: " + ManifestPath);
            return 0;
        }

        try
        {
            Directory.CreateDirectory(HostDir);

            string exePath = Environment.ProcessPath
                ?? Path.Combine(AppContext.BaseDirectory, "OutlookAccountManager.NativeHost.exe");

            var allowedOrigins = new List<string>();
            var id = string.IsNullOrWhiteSpace(extensionId) ? KnownExtensionId : extensionId.Trim();
            allowedOrigins.Add("chrome-extension://" + id + "/");

            var manifest = new Dictionary<string, object>
            {
                ["name"] = HostName,
                ["description"] = "Outlook Account Manager native messaging host",
                ["path"] = exePath,
                ["type"] = "stdio",
                ["allowed_origins"] = allowedOrigins
            };
            string json = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(ManifestPath, json);
            Console.WriteLine("Manifest written: " + ManifestPath);

            // Firefox host manifest (v0.06): same exe, Firefox format.
            var firefoxManifest = new Dictionary<string, object>
            {
                ["name"] = HostName,
                ["description"] = "Outlook Account Manager native messaging host",
                ["path"] = exePath,
                ["type"] = "stdio",
                ["allowed_extensions"] = new List<string> { FirefoxGeckoId }
            };
            string ffJson = JsonSerializer.Serialize(firefoxManifest, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(FirefoxManifestPath, ffJson);
            Console.WriteLine("Firefox manifest written: " + FirefoxManifestPath);

            foreach (string browser in new[] { "Google\\Chrome", "Microsoft\\Edge" })
            {
                string keyPath = $@"Software\{browser}\NativeMessagingHosts\{HostName}";
                using var key = Registry.CurrentUser.CreateSubKey(keyPath);
                key?.SetValue("", ManifestPath, RegistryValueKind.String);
                Console.WriteLine($"Registry key set: HKCU\\{keyPath}");
            }
            using (var ffKey = Registry.CurrentUser.CreateSubKey($@"Software\Mozilla\NativeMessagingHosts\{HostName}"))
            {
                ffKey?.SetValue("", FirefoxManifestPath, RegistryValueKind.String);
                Console.WriteLine(@"Registry key set: HKCU\Software\Mozilla\NativeMessagingHosts\" + HostName);
            }

            Console.WriteLine("Host registered for Chrome + Edge + Firefox (extension ID " + id + ", Firefox ID " + FirefoxGeckoId + ").");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[NativeHost] register failed: " + ex.Message);
            return 1;
        }
    }

    private static int Unregister()
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.WriteLine("Native host unregistration must run on Windows.");
            return 0;
        }

        try
        {
            foreach (string browser in new[] { "Google\\Chrome", "Microsoft\\Edge", "Mozilla" })
            {
                string keyPath = $@"Software\{browser}\NativeMessagingHosts\{HostName}";
                try { Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false); } catch { }
                Console.WriteLine($"Registry key removed: HKCU\\{keyPath}");
            }

            if (File.Exists(ManifestPath))
            {
                File.Delete(ManifestPath);
                Console.WriteLine("Manifest removed: " + ManifestPath);
            }
            else
            {
                Console.WriteLine("Manifest already absent: " + ManifestPath);
            }
            if (File.Exists(FirefoxManifestPath))
            {
                File.Delete(FirefoxManifestPath);
                Console.WriteLine("Firefox manifest removed: " + FirefoxManifestPath);
            }
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[NativeHost] unregister failed: " + ex.Message);
            return 1;
        }
    }

    // ---------- native messaging loop ----------

    private static void RunLoop()
    {
        using var stdin = Console.OpenStandardInput();
        using var stdout = Console.OpenStandardOutput();
        var lenBuf = new byte[4];

        while (true)
        {
            try
            {
                int read = ReadExact(stdin, lenBuf, 4);
                if (read == 0) break; // stdin closed (browser closed the host)
                if (read < 4) break;

                int length = BitConverter.ToInt32(lenBuf, 0);
                if (length < 0 || length > 1024 * 1024) break; // sanity cap: 1 MB

                var payload = new byte[length];
                if (ReadExact(stdin, payload, length) < length) break;

                string json = Encoding.UTF8.GetString(payload);
                string reply = HandleMessage(json);

                byte[] replyBytes = Encoding.UTF8.GetBytes(reply);
                byte[] replyLen = BitConverter.GetBytes(replyBytes.Length);
                stdout.Write(replyLen, 0, 4);
                stdout.Write(replyBytes, 0, replyBytes.Length);
                stdout.Flush();
            }
            catch (Exception ex)
            {
                // Never throw out of the loop; log to stderr only.
                try { Console.Error.WriteLine("[NativeHost] loop error: " + ex.Message); } catch { }
                break;
            }
        }
    }

    private static int ReadExact(Stream stream, byte[] buffer, int count)
    {
        int total = 0;
        while (total < count)
        {
            int n = stream.Read(buffer, total, count - total);
            if (n == 0) break;
            total += n;
        }
        return total;
    }

    private static string HandleMessage(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string type = root.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String
                ? t.GetString() ?? ""
                : "";

            switch (type)
            {
                case "ping":
                {
                    // Handshake: the extension's background worker sends
                    // this after connecting; a "pong" proves the host is
                    // alive and the manifest/registry are correct.
                    return "{\"type\":\"pong\"}";
                }
                case "hello":
                {
                    // v0.18 (Item 2): the LIVE extension identifies
                    // itself (version + browser kind). The app polls
                    // extension-version.json and shows the version
                    // actually running in the browser — a stale
                    // manually-installed .xpi is otherwise invisible.
                    // Never blocks: a write failure is logged only.
                    string version = GetString(root, "version");
                    string browser = GetString(root, "browser");
                    try
                    {
                        Directory.CreateDirectory(PendingDir);
                        var record = new Dictionary<string, string>
                        {
                            ["version"] = version,
                            ["browser"] = browser,
                            ["at"] = DateTime.UtcNow.ToString("o")
                        };
                        File.WriteAllText(ExtensionVersionPath, JsonSerializer.Serialize(record));
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine("[NativeHost] extension-version write failed: " + ex.Message);
                    }
                    return "{\"type\":\"ok\"}";
                }
                case "getFill":
                {
                    // v0.17 (Task 1): FIFO claim, not "whatever the
                    // single file holds now". With a claimId, hand back
                    // THAT claimed fill (service-worker restart);
                    // without one, atomically claim the oldest
                    // unclaimed queued fill. Legacy single file only
                    // when the queue is empty.
                    string claimId = GetString(root, "claimId");
                    string? dataJson = string.IsNullOrEmpty(claimId)
                        ? ClaimOldestFill()
                        : ReclaimFill(claimId);
                    if (dataJson is null)
                        dataJson = ReadPendingFillRaw();
                    // data is embedded as raw JSON (or null) — no re-serialization.
                    return dataJson is null
                        ? "{\"type\":\"fill\",\"data\":null}"
                        : "{\"type\":\"fill\",\"data\":" + dataJson + "}";
                }
                case "usernameAccepted":
                {
                    string originalEmail = GetString(root, "originalEmail");
                    string username = GetString(root, "username");
                    try
                    {
                        Directory.CreateDirectory(PendingDir);
                        var record = new Dictionary<string, string>
                        {
                            ["originalEmail"] = originalEmail,
                            ["username"] = username,
                            ["at"] = DateTime.UtcNow.ToString("o")
                        };
                        File.WriteAllText(AcceptedPath, JsonSerializer.Serialize(record));
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine("[NativeHost] accepted-username write failed: " + ex.Message);
                    }
                    return "{\"type\":\"ok\"}";
                }
                case "creationBlocked":
                {
                    string originalEmail = GetString(root, "originalEmail");
                    string text = GetString(root, "text");
                    try
                    {
                        Directory.CreateDirectory(PendingDir);
                        var record = new Dictionary<string, string>
                        {
                            ["originalEmail"] = originalEmail,
                            ["text"] = text,
                            ["at"] = DateTime.UtcNow.ToString("o")
                        };
                        File.WriteAllText(BlockedPath, JsonSerializer.Serialize(record));
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine("[NativeHost] blocked-creation write failed: " + ex.Message);
                    }
                    return "{\"type\":\"ok\"}";
                }
                case "fillChallenge":
                {
                    string originalEmail = GetString(root, "originalEmail");
                    string kind = GetString(root, "kind");
                    try
                    {
                        Directory.CreateDirectory(PendingDir);
                        var record = new Dictionary<string, string>
                        {
                            ["originalEmail"] = originalEmail,
                            ["kind"] = kind,
                            ["at"] = DateTime.UtcNow.ToString("o")
                        };
                        File.WriteAllText(ChallengePath, JsonSerializer.Serialize(record));
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine("[NativeHost] challenge write failed: " + ex.Message);
                    }
                    return "{\"type\":\"ok\"}";
                }
                case "dobFailed":
                {
                    // v0.17 (Task 1, reworded v0.50 — MANUAL DOB):
                    // the DOB page has a problem in the extension —
                    // the engine's reason, for the app log. Reporting
                    // only, like fillChallenge: the user fills the DOB
                    // by hand on the page.
                    string originalEmail = GetString(root, "originalEmail");
                    string reason = GetString(root, "reason");
                    try
                    {
                        Directory.CreateDirectory(PendingDir);
                        var record = new Dictionary<string, string>
                        {
                            ["originalEmail"] = originalEmail,
                            ["reason"] = reason,
                            ["at"] = DateTime.UtcNow.ToString("o")
                        };
                        File.WriteAllText(DobFailedPath, JsonSerializer.Serialize(record));
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine("[NativeHost] dob-failed write failed: " + ex.Message);
                    }
                    return "{\"type\":\"ok\"}";
                }
                case "dobTyped":
                {
                    // v0.50 (Item 10 — MANUAL DOB): the user typed the
                    // DOB on the page (the engine never fills it) —
                    // the app sets the account record to this DOB, so
                    // the record matches the page. Reporting only.
                    string originalEmail = GetString(root, "originalEmail");
                    string dob = GetString(root, "dob");
                    try
                    {
                        Directory.CreateDirectory(PendingDir);
                        var record = new Dictionary<string, string>
                        {
                            ["originalEmail"] = originalEmail,
                            ["dob"] = dob,
                            ["at"] = DateTime.UtcNow.ToString("o")
                        };
                        File.WriteAllText(DobTypedPath, JsonSerializer.Serialize(record));
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine("[NativeHost] dob-typed write failed: " + ex.Message);
                    }
                    return "{\"type\":\"ok\"}";
                }
                case "fillStatus":
                {
                    // v0.40 (routing watchdog): the extension's liveness
                    // heartbeat — forwarded on every fill step change.
                    // Overwrites fill-status.json (one live record, not
                    // a queue): the app peeks the `at` timestamp to
                    // prove the extension is alive for this email.
                    string originalEmail = GetString(root, "originalEmail");
                    string step = GetString(root, "step");
                    string error = GetString(root, "error");
                    string url = GetString(root, "url");
                    try
                    {
                        Directory.CreateDirectory(PendingDir);
                        var record = new Dictionary<string, string>
                        {
                            ["originalEmail"] = originalEmail,
                            ["step"] = step,
                            ["error"] = error,
                            ["url"] = url,
                            ["at"] = DateTime.UtcNow.ToString("o")
                        };
                        File.WriteAllText(FillStatusPath, JsonSerializer.Serialize(record));
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine("[NativeHost] fill-status write failed: " + ex.Message);
                    }
                    return "{\"type\":\"ok\"}";
                }
                case "getTwoFactor":
                {
                    // v0.25 (Item 10, extension path): the extension
                    // asks for the 2FA request the app wrote
                    // (WriteTwoFactorRequest: email + wizard URL).
                    // Served ONCE — the file is deleted on serve, so
                    // one request drives exactly one wizard. Null when
                    // no wizard is queued (the app's 120 s fallback
                    // covers a request the extension never picked up).
                    string? dataJson = ReadAndDeleteRaw(TwoFactorRequestPath);
                    return dataJson is null
                        ? "{\"type\":\"twoFactor\",\"data\":null}"
                        : "{\"type\":\"twoFactor\",\"data\":" + dataJson + "}";
                }
                case "getTwoFactorCode":
                {
                    // v0.25 (Item 10, extension path): the extension
                    // asks for the TOTP code the app wrote in answer
                    // to its requestTwoFactorCode. Served ONCE (a 30 s
                    // code is never served twice); null while the app
                    // has not answered yet — the extension retries.
                    string? codeJson = ReadAndDeleteRaw(TwoFactorCodePath);
                    if (codeJson is null) return "{\"type\":\"twoFactorCode\",\"code\":null}";
                    try
                    {
                        using var codeDoc = JsonDocument.Parse(codeJson);
                        string email = GetString(codeDoc.RootElement, "email");
                        string code = GetString(codeDoc.RootElement, "code");
                        return "{\"type\":\"twoFactorCode\",\"email\":" + JsonSerializer.Serialize(email)
                            + ",\"code\":" + JsonSerializer.Serialize(code) + "}";
                    }
                    catch { return "{\"type\":\"twoFactorCode\",\"code\":null}"; }
                }
                case "getTwoFactorCloseTab":
                {
                    // v0.41 (Item F): the extension asks for the
                    // close-tab request the app wrote when the user
                    // clicked Close in the finish-confirm dialog.
                    // Served ONCE — the file is deleted on serve, so
                    // a stale request never closes a later wizard's
                    // tab. Null while the user has not clicked yet —
                    // the extension keeps polling.
                    string? closeJson = ReadAndDeleteRaw(TwoFactorCloseTabPath);
                    return closeJson is null
                        ? "{\"type\":\"twoFactorCloseTab\",\"data\":null}"
                        : "{\"type\":\"twoFactorCloseTab\",\"data\":" + closeJson + "}";
                }
                case "requestTwoFactorCode":
                {
                    // v0.25 (Item 10, extension path): the wizard is
                    // on its verify-code step and needs a TOTP code.
                    // Marker only — the CODE is generated by the app
                    // (TotpService, from the saved key), never here:
                    // the app polls this marker and answers with
                    // WriteTwoFactorCode.
                    string email = GetString(root, "email");
                    try
                    {
                        Directory.CreateDirectory(PendingDir);
                        var record = new Dictionary<string, string>
                        {
                            ["email"] = email,
                            ["at"] = DateTime.UtcNow.ToString("o")
                        };
                        File.WriteAllText(TwoFactorCodeRequestPath, JsonSerializer.Serialize(record));
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine("[NativeHost] two-factor-code-request write failed: " + ex.Message);
                    }
                    return "{\"type\":\"ok\"}";
                }
                case "twoFactorKey":
                {
                    // v0.25 (Item 10, extension path): the wizard
                    // showed its manual secret key — marker for the
                    // app poll (it saves the key to Credential
                    // Manager the moment it reads it).
                    string email = GetString(root, "email");
                    string key = GetString(root, "key");
                    try
                    {
                        Directory.CreateDirectory(PendingDir);
                        var record = new Dictionary<string, string>
                        {
                            ["email"] = email,
                            ["key"] = key,
                            ["at"] = DateTime.UtcNow.ToString("o")
                        };
                        File.WriteAllText(TwoFactorKeyPath, JsonSerializer.Serialize(record));
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine("[NativeHost] two-factor-key write failed: " + ex.Message);
                    }
                    return "{\"type\":\"ok\"}";
                }
                case "twoFactorRecoveryCode":
                {
                    // v0.25 (Item 10, extension path): the wizard
                    // showed its recovery code — marker for the app
                    // poll (saved under its own Credential Manager
                    // target, never mixed with the key).
                    string email = GetString(root, "email");
                    string code = GetString(root, "code");
                    try
                    {
                        Directory.CreateDirectory(PendingDir);
                        var record = new Dictionary<string, string>
                        {
                            ["email"] = email,
                            ["code"] = code,
                            ["at"] = DateTime.UtcNow.ToString("o")
                        };
                        File.WriteAllText(TwoFactorRecoveryCodePath, JsonSerializer.Serialize(record));
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine("[NativeHost] two-factor-recovery-code write failed: " + ex.Message);
                    }
                    return "{\"type\":\"ok\"}";
                }
                case "twoFactorDone":
                {
                    // v0.25 (Item 10, extension path): the wizard
                    // finished — two-step verification is ON. Marker
                    // for the app poll: this is the extension path's
                    // ONLY outcome signal (no window-close event
                    // exists there), so it completes the setup the
                    // same way OnTwoFactorCompleted does.
                    string email = GetString(root, "email");
                    try
                    {
                        Directory.CreateDirectory(PendingDir);
                        var record = new Dictionary<string, string>
                        {
                            ["email"] = email,
                            ["at"] = DateTime.UtcNow.ToString("o")
                        };
                        File.WriteAllText(TwoFactorDonePath, JsonSerializer.Serialize(record));
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine("[NativeHost] two-factor-done write failed: " + ex.Message);
                    }
                    return "{\"type\":\"ok\"}";
                }
                case "fillDone":
                {
                    string originalEmail = GetString(root, "originalEmail");
                    try
                    {
                        // The pending fill may hold the real original email
                        // when the message carries none (or a stale one):
                        // read it BEFORE deleting, so the completion marker
                        // is keyed on the fill the extension actually ran.
                        string pendingEmail = "";
                        if (File.Exists(PendingFillPath))
                        {
                            try
                            {
                                string existing = File.ReadAllText(PendingFillPath);
                                using var existingDoc = JsonDocument.Parse(existing);
                                pendingEmail = GetString(existingDoc.RootElement, "originalEmail");
                            }
                            catch { /* malformed pending fill: ignore */ }
                        }
                        if (string.IsNullOrEmpty(originalEmail)) originalEmail = pendingEmail;
                        if (!string.IsNullOrEmpty(originalEmail))
                        {
                            // v0.14: completion marker (same pattern as
                            // accepted-username / blocked-creation). The
                            // app polls it and auto-saves the account —
                            // external browsers have no FillFinished event.
                            Directory.CreateDirectory(PendingDir);
                            var record = new Dictionary<string, string>
                            {
                                ["originalEmail"] = originalEmail,
                                ["at"] = DateTime.UtcNow.ToString("o")
                            };
                            File.WriteAllText(CompletedPath, JsonSerializer.Serialize(record));
                        }
                        if (File.Exists(PendingFillPath)
                            && (string.IsNullOrEmpty(originalEmail) || string.IsNullOrEmpty(pendingEmail) || pendingEmail == originalEmail))
                            File.Delete(PendingFillPath);
                        // v0.17 (Task 1): delete THIS entry's claimed
                        // queue fill too — the queue, not the legacy
                        // single file, is where its fill lives now.
                        // Other entries' queued/claimed fills are
                        // untouched (their browsers still need them).
                        if (!string.IsNullOrEmpty(originalEmail))
                            DeleteFillForEmail(originalEmail);
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine("[NativeHost] fillDone handling failed: " + ex.Message);
                    }
                    return "{\"type\":\"ok\"}";
                }
                case "getProxyCredentials":
                {
                    // v0.27 (Item 4): the extension's proxy asked for a
                    // login (webRequest.onAuthRequired) — serve the
                    // SAVED proxy password from Windows Credential
                    // Manager so the browser dialog never appears.
                    // Target shape (same as the app's
                    // CredentialService.Save "Proxy:<host>:<user>"):
                    //   OutlookAccountManager:Proxy:<host>:<user>
                    // The extension sends the challenger host; the
                    // host enumerates that prefix and reads the first
                    // match. Windows only — on Linux (dev builds)
                    // there is no Credential Manager, so null creds
                    // (the extension then lets the browser prompt, as
                    // today). The reply travels over the
                    // native-messaging pipe only; the credentials are
                    // NEVER logged, never written to a file, and never
                    // kept in memory past this reply.
                    string requestId = GetString(root, "requestId");
                    string host = GetString(root, "host");
                    string? user = null;
                    string? pass = null;
                    if (OperatingSystem.IsWindows() && !string.IsNullOrEmpty(host))
                    {
                        try
                        {
                            var prefix = "OutlookAccountManager:Proxy:" + host + ":";
                            if (CredEnumerate(null, 0, out int count, out IntPtr creds))
                            {
                                try
                                {
                                    for (int i = 0; i < count; i++)
                                    {
                                        var ptr = Marshal.ReadIntPtr(creds, i * IntPtr.Size);
                                        var cred = Marshal.PtrToStructure<CREDENTIAL>(ptr);
                                        if (cred.TargetName != null && cred.TargetName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                                        {
                                            user = cred.UserName;
                                            if (CredRead(cred.TargetName, 1, 0, out var readPtr))
                                            {
                                                try
                                                {
                                                    var rc = Marshal.PtrToStructure<CREDENTIAL>(readPtr);
                                                    if (rc.CredentialBlob != IntPtr.Zero && rc.CredentialBlobSize > 0)
                                                    {
                                                        var bytes = new byte[rc.CredentialBlobSize];
                                                        Marshal.Copy(rc.CredentialBlob, bytes, 0, bytes.Length);
                                                        pass = Encoding.Unicode.GetString(bytes);
                                                        Array.Clear(bytes, 0, bytes.Length);
                                                    }
                                                }
                                                finally { CredFree(readPtr); }
                                            }
                                            break;
                                        }
                                    }
                                }
                                finally { CredFree(creds); }
                            }
                        }
                        catch { user = null; pass = null; }
                    }
                    var reply = new Dictionary<string, object?>
                    {
                        ["type"] = "proxyCredentials",
                        ["requestId"] = requestId,
                        ["username"] = user,
                        ["password"] = pass
                    };
                    return JsonSerializer.Serialize(reply);
                }
                default:
                    return "{\"type\":\"error\",\"message\":\"unknown type\"}";
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[NativeHost] message error: " + ex.Message);
            return "{\"type\":\"error\",\"message\":\"bad message\"}";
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

    // Returns the raw pending-fill JSON text if the file exists and parses
    // as JSON; otherwise null (never throws — a missing/malformed file is
    // simply "no fill data").
    private static string? ReadPendingFillRaw()
    {
        try
        {
            if (!File.Exists(PendingFillPath)) return null;
            string text = File.ReadAllText(PendingFillPath);
            if (string.IsNullOrWhiteSpace(text)) return null;
            using var _ = JsonDocument.Parse(text); // validate only
            return text;
        }
        catch { return null; }
    }

    // v0.25 (Item 10, extension path): reads a one-shot marker file
    // (2FA request / TOTP code) and deletes it, so one request / code
    // is served exactly once. Null when the file is missing or
    // malformed — never throws.
    private static string? ReadAndDeleteRaw(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            string text = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(text)) return null;
            using var _ = JsonDocument.Parse(text); // validate only
            try { File.Delete(path); } catch { /* best effort */ }
            return text;
        }
        catch { return null; }
    }

    // ---------- v0.17 (Task 1): per-entry FIFO fill queue ----------

    // The "createdAtUtc" a queue file carries ("o" round-trip), or its
    // file creation time when the field is missing/malformed.
    private static DateTime FillCreatedAtUtc(string path, string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("createdAtUtc", out var v)
                && v.ValueKind == JsonValueKind.String
                && DateTime.TryParse(v.GetString(), null,
                    System.Globalization.DateTimeStyles.RoundtripKind, out var at))
                return DateTime.SpecifyKind(at, DateTimeKind.Utc);
        }
        catch { /* fall through to the file time */ }
        try { return File.GetCreationTimeUtc(path); }
        catch { return DateTime.UtcNow; }
    }

    private static string FillClaimId(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return GetString(doc.RootElement, "claimId");
        }
        catch { return ""; }
    }

    // Deletes expired queue files: unclaimed older than 30 minutes,
    // claimed older than 24 hours. Best effort — a prune failure must
    // never break a claim.
    private static void PruneExpiredFills()
    {
        try
        {
            var now = DateTime.UtcNow;
            foreach (var (dir, ttl) in new[] { (PendingFillQueueDir, UnclaimedFillTtl), (PendingFillClaimedDir, ClaimedFillTtl) })
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var path in Directory.GetFiles(dir, "fill-*.json"))
                {
                    try
                    {
                        string json = File.ReadAllText(path);
                        if (now - FillCreatedAtUtc(path, json) > ttl) File.Delete(path);
                    }
                    catch { /* one bad file never blocks the rest */ }
                }
            }
        }
        catch { /* prune is best effort */ }
    }

    private static List<(string Path, string Json, DateTime CreatedAt)> ListQueueFills()
    {
        var outList = new List<(string Path, string Json, DateTime CreatedAt)>();
        try
        {
            if (!Directory.Exists(PendingFillQueueDir)) return outList;
            foreach (var path in Directory.GetFiles(PendingFillQueueDir, "fill-*.json"))
            {
                try
                {
                    string json = File.ReadAllText(path);
                    using var _ = JsonDocument.Parse(json); // validate only
                    outList.Add((path, json, FillCreatedAtUtc(path, json)));
                }
                catch { /* malformed queue file: skip it */ }
            }
            // Oldest first — the slow browser gets the fill that was
            // enqueued for IT, not the one written after it.
            outList.Sort((a, b) => a.CreatedAt.CompareTo(b.CreatedAt) != 0
                ? a.CreatedAt.CompareTo(b.CreatedAt)
                : string.CompareOrdinal(a.Path, b.Path));
        }
        catch { /* no queue = no fill */ }
        return outList;
    }

    // The claim primitive (v0.18 CI fix, run 46234038280): an
    // exclusive lock file per entry. FileMode.CreateNew throws when
    // the file already exists — the OS decides the single winner,
    // so the claim never trusts File.Move's failure behaviour alone
    // (on Windows CI two racing hosts both returned the SAME entry
    // under the move-only claim; Linux never reproduces it, 30/30
    // clean). The returned stream is held open while the claim runs
    // (FileShare.None); dispose + delete to release.
    private static string ClaimLockPath(string claimId) =>
        Path.Combine(PendingFillLocksDir, "claim-" + claimId + ".lock");

    private static FileStream? TryAcquireClaimLock(string claimId)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                Directory.CreateDirectory(PendingFillLocksDir);
                var fs = new FileStream(ClaimLockPath(claimId), FileMode.CreateNew, FileAccess.Write, FileShare.None);
                try
                {
                    byte[] stamp = Encoding.UTF8.GetBytes(Environment.ProcessId + "|" + DateTime.UtcNow.ToString("o"));
                    fs.Write(stamp, 0, stamp.Length);
                    fs.Flush();
                }
                catch { /* the stamp is best effort; the lock is the file */ }
                return fs;
            }
            catch (IOException)
            {
                // Locked by another host — unless it is a dead owner's
                // leftover (older than 60s), in which case steal it once.
                if (attempt == 0 && TryDeleteStaleClaimLock(claimId)) continue;
                return null;
            }
            catch { return null; }
        }
        return null;
    }

    private static bool TryDeleteStaleClaimLock(string claimId)
    {
        try
        {
            string lockPath = ClaimLockPath(claimId);
            string stamp = File.ReadAllText(lockPath);
            string[] parts = stamp.Split('|');
            if (parts.Length == 2
                && DateTime.TryParse(parts[1], null, System.Globalization.DateTimeStyles.RoundtripKind, out var at)
                && DateTime.UtcNow - at > ClaimLockStaleAfter)
            {
                // A live holder keeps the file open with
                // FileShare.None, so this delete fails while the lock
                // is live — only a dead owner's lock can be stolen.
                File.Delete(lockPath);
                return true;
            }
        }
        catch { /* live lock or unreadable stamp = still locked */ }
        return false;
    }

    private static void ReleaseClaimLock(string claimId, FileStream lockStream)
    {
        try { lockStream.Dispose(); } catch { }
        try { File.Delete(ClaimLockPath(claimId)); } catch { /* a stale-cleaner may have taken it */ }
    }

    // Atomically claims the oldest unclaimed fill: the EXCLUSIVE
    // LOCK decides the single winner, File.Move runs under the lock,
    // and the landed claimed file is RE-READ and verified (its
    // claimId must match) before its JSON is returned — a wrong-file
    // return is impossible even if the move misbehaves. Returns the
    // fill JSON, or null when the queue is empty.
    private static string? ClaimOldestFill()
    {
        try
        {
            PruneExpiredFills();
            foreach (var (path, json, _) in ListQueueFills())
            {
                string claimId = FillClaimId(json);
                if (string.IsNullOrEmpty(claimId)) continue;
                using var claimLock = TryAcquireClaimLock(claimId);
                if (claimLock is null) continue; // another host owns this entry — try the next
                try
                {
                    Directory.CreateDirectory(PendingFillClaimedDir);
                    string dest = Path.Combine(PendingFillClaimedDir, Path.GetFileName(path));
                    File.Move(path, dest);
                    string landed = File.ReadAllText(dest);
                    if (FillClaimId(landed) != claimId) continue;
                    return landed;
                }
                catch { continue; }
                finally { ReleaseClaimLock(claimId, claimLock); }
            }
        }
        catch { /* no queue = no fill */ }
        return null;
    }

    // Hands back the fill this claimId already claimed (a service-
    // worker restart re-asks for its own fill). Null when the claim
    // is gone — the caller must NOT fall through to a different
    // entry's fill; the host's getFill only falls back to the legacy
    // file when there was NO claimId at all.
    private static string? ReclaimFill(string claimId)
    {
        try
        {
            PruneExpiredFills();
            foreach (var dir in new[] { PendingFillClaimedDir, PendingFillQueueDir })
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var path in Directory.GetFiles(dir, "fill-*.json"))
                {
                    try
                    {
                        string json = File.ReadAllText(path);
                        if (FillClaimId(json) == claimId)
                        {
                            // Still sitting in queue\ (claimed between
                            // the Move and this read is impossible —
                            // a queue hit means it was never moved):
                            // move it to claimed\ now, under the same
                            // exclusive lock a fresh claim uses. If
                            // another host is claiming this very entry
                            // right now, wait briefly, then give up
                            // (null) rather than hand one entry to
                            // two browsers.
                            if (string.Equals(dir, PendingFillQueueDir, StringComparison.OrdinalIgnoreCase))
                            {
                                FileStream? claimLock = null;
                                for (int i = 0; i < 5 && claimLock is null; i++)
                                {
                                    claimLock = TryAcquireClaimLock(claimId);
                                    if (claimLock is null) Thread.Sleep(100);
                                }
                                if (claimLock is null) return null;
                                try
                                {
                                    Directory.CreateDirectory(PendingFillClaimedDir);
                                    string dest = Path.Combine(PendingFillClaimedDir, Path.GetFileName(path));
                                    try { File.Move(path, dest); } catch (IOException) { /* raced: already claimed */ return null; }
                                    string landed = File.ReadAllText(dest);
                                    if (FillClaimId(landed) != claimId) return null;
                                    return landed;
                                }
                                catch { return null; }
                                finally { ReleaseClaimLock(claimId, claimLock); }
                            }
                            return json;
                        }
                    }
                    catch { /* one bad file never blocks the reclaim */ }
                }
            }
        }
        catch { /* no claim = no fill */ }
        return null;
    }

    // Deletes every queue/claimed fill for one original email (its
    // signup is done). Other entries' fills are untouched.
    private static void DeleteFillForEmail(string originalEmail)
    {
        try
        {
            foreach (var dir in new[] { PendingFillQueueDir, PendingFillClaimedDir })
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var path in Directory.GetFiles(dir, "fill-*.json"))
                {
                    try
                    {
                        string json = File.ReadAllText(path);
                        using var doc = JsonDocument.Parse(json);
                        if (string.Equals(GetString(doc.RootElement, "originalEmail"), originalEmail,
                            StringComparison.OrdinalIgnoreCase))
                            File.Delete(path);
                    }
                    catch { /* one bad file never blocks the rest */ }
                }
            }
        }
        catch { /* best effort */ }
    }
}
