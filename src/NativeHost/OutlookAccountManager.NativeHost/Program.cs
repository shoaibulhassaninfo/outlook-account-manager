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
//   {"type":"usernameAccepted","originalEmail":..,"username":..} -> writes accepted-username.json, {"type":"ok"}
//   {"type":"fillDone","originalEmail":..}               -> writes completed-creation.json, then deletes
//                                                           pending-fill.json if it matches, {"type":"ok"}
//   {"type":"fillChallenge","originalEmail":..,"kind":..} -> writes challenge.json, {"type":"ok"}
//   anything else                                        -> {"type":"error","message":"unknown type"}
//
// Files live under %LocalAppData%\OutlookAccountManager\:
//   NativeHost\com.outlookaccountmanager.host.json   host manifest (Chrome/Edge read it via the registry)
//   native-host\pending-fill.json                    written by the main app (WritePendingFill)
//   native-host\accepted-username.json               written here when the extension reports an accepted variant
//   native-host\completed-creation.json              written here on "fillDone" (v0.14) — the app polls it
//                                                    and auto-saves the completed account into the Manager
//   native-host\challenge.json                       written here on "fillChallenge" (v0.16 Task 3, F5) —
//                                                    the app polls it and shows Paused for the challenge
//
// The extension ID is STABLE (v0.05): manifest.json carries a "key"
// (RSA public key); Chrome derives the ID from it, so the ID is known
// before the extension is ever loaded. --register with no --extension-id
// uses that known ID — one click, no "copy the ID and register again".
// An explicit --extension-id overrides it.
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

    private static string LocalAppData =>
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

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
                case "getFill":
                {
                    string? dataJson = ReadPendingFillRaw();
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
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine("[NativeHost] fillDone handling failed: " + ex.Message);
                    }
                    return "{\"type\":\"ok\"}";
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
}
