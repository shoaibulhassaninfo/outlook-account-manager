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

    public static string HostDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OutlookAccountManager", "NativeHost");

    public static string ManifestPath => Path.Combine(HostDir, HostName + ".json");

    public static string PendingDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OutlookAccountManager", "native-host");

    public static string PendingFillPath => Path.Combine(PendingDir, "pending-fill.json");

    public static string AcceptedPath => Path.Combine(PendingDir, "accepted-username.json");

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
    public static void WritePendingFill(BrowserFillData fill, string originalEmail, string lang = "en")
    {
        try
        {
            Directory.CreateDirectory(PendingDir);
            var payload = new Dictionary<string, string>
            {
                ["email"] = fill.Email ?? "",
                ["username"] = fill.Username ?? "",
                ["password"] = fill.Password ?? "",
                ["firstName"] = fill.FirstName ?? "",
                ["lastName"] = fill.LastName ?? "",
                ["dob"] = fill.Dob.HasValue ? fill.Dob.Value.ToString("yyyy-MM-dd") : "",
                ["recoveryEmail"] = fill.RecoveryEmail ?? "",
                ["originalEmail"] = originalEmail ?? "",
                ["lang"] = string.IsNullOrEmpty(lang) ? "en" : lang
            };
            string json = JsonSerializer.Serialize(payload);
            File.WriteAllText(PendingFillPath, json);
        }
        catch (Exception ex)
        {
            throw new IOException("Pending fill data likhte waqt error: " + ex.Message, ex);
        }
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

    // Checks whether the two HKCU native-messaging keys point at an
    // existing manifest file. Windows only; (false, false) elsewhere.
    public static (bool Chrome, bool Edge) HostRegistration()
    {
        bool chrome = false, edge = false;
        if (!OperatingSystem.IsWindows()) return (false, false);
        try
        {
            chrome = KeyPointsAtManifest($@"Software\Google\Chrome\NativeMessagingHosts\{HostName}");
            edge = KeyPointsAtManifest($@"Software\Microsoft\Edge\NativeMessagingHosts\{HostName}");
        }
        catch { /* never throw */ }
        return (chrome, edge);
    }

    public static bool IsHostRegistered()
    {
        try
        {
            if (!File.Exists(ManifestPath)) return false;
            var (chrome, edge) = HostRegistration();
            return chrome || edge;
        }
        catch
        {
            return false;
        }
    }

    // Writes the host manifest + Chrome/Edge registry keys (Windows only).
    // The extension ID is STABLE (see ExtensionId above — derived from
    // the manifest "key"), so one click registers: allowed_origins always
    // lists the known ID. An explicit extensionId overrides it (used by
    // the host exe's --extension-id flag). Never throws.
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

            foreach (string browser in new[] { "Google\\Chrome", "Microsoft\\Edge" })
            {
                string keyPath = $@"Software\{browser}\NativeMessagingHosts\{HostName}";
                using var key = Registry.CurrentUser.CreateSubKey(keyPath);
                key?.SetValue("", ManifestPath, RegistryValueKind.String);
            }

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
