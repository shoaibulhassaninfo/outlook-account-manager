using System;
using Microsoft.Win32;

namespace OutlookAccountManager.Services;

// ExtensionInstallForcelist policy (Task 5, v0.07) — the route to
// auto-install the Edge/Chrome extension WITHOUT manual load-unpacked
// and WITHOUT the Developer Mode toggle (which Chrome/Edge do not let
// any program switch on — that is a hard platform limit, not a bug).
//
// How it works: the policy value is "<extension id>;<update manifest
// URL>". On browser restart, Chrome/Edge fetch the manifest
// (extension-update.xml, hosted on the GitHub release) and install the
// .crx it points at. The manifest + .crx must be IN the release —
// until the release job uploads them, the policy does nothing (the
// browser just cannot find the update).
//
// HONEST LIMIT: a self-hosted forcelist is honoured ONLY on managed
// devices (domain-joined / MDM-enrolled / Entra ID / Chrome Enterprise
// Core). On an unmanaged personal PC Chrome/Edge IGNORE it. The real
// auto-install on unmanaged PCs is the Web Store / Edge Add-ons route
// (needs the user's developer accounts) — see extension/README.md.
// Writing the policy is harmless either way, and the manual
// load-unpacked route stays available as a fallback.
public static class ExtensionPolicyService
{
    // Stable extension ID (v0.05) — same as NativeHostBridge.ExtensionId.
    public const string ExtensionId = NativeHostBridge.ExtensionId;

    // Update manifest URL for a release version (e.g. "0.07").
    public static string UpdateManifestUrl(string version) =>
        $"https://github.com/shoaibulhassaninfo/outlook-account-manager/releases/download/{version}/extension-update.xml";

    // The forcelist value Chrome/Edge expect: "<id>;<update manifest url>".
    public static string ForcelistValue(string version) =>
        ExtensionId + ";" + UpdateManifestUrl(version);

    private static string ChromePolicyKey => @"Software\Policies\Google\Chrome\ExtensionInstallForcelist";
    private static string EdgePolicyKey => @"Software\Policies\Microsoft\Edge\ExtensionInstallForcelist";

    // Writes the forcelist value ("1") for Chrome + Edge under HKCU.
    // Returns "ok", "windows-only", or "failed: <reason>".
    public static string WriteForcelist(string version)
    {
        if (!OperatingSystem.IsWindows()) return "windows-only";
        try
        {
            var value = ForcelistValue(version);
            using (var chrome = Registry.CurrentUser.CreateSubKey(ChromePolicyKey))
                chrome?.SetValue("1", value, RegistryValueKind.String);
            using (var edge = Registry.CurrentUser.CreateSubKey(EdgePolicyKey))
                edge?.SetValue("1", value, RegistryValueKind.String);
            return "ok";
        }
        catch (Exception ex) { return "failed: " + ex.Message; }
    }

    // Removes the forcelist value for Chrome + Edge (leaves the keys).
    public static string RemoveForcelist()
    {
        if (!OperatingSystem.IsWindows()) return "windows-only";
        try
        {
            using (var chrome = Registry.CurrentUser.OpenSubKey(ChromePolicyKey, writable: true))
                chrome?.DeleteValue("1", throwOnMissingValue: false);
            using (var edge = Registry.CurrentUser.OpenSubKey(EdgePolicyKey, writable: true))
                edge?.DeleteValue("1", throwOnMissingValue: false);
            return "ok";
        }
        catch (Exception ex) { return "failed: " + ex.Message; }
    }

    // (chromePolicyOn, edgePolicyOn) — is OUR value currently set?
    public static (bool Chrome, bool Edge) InstallForcelistStatus(string version)
    {
        if (!OperatingSystem.IsWindows()) return (false, false);
        var want = ForcelistValue(version);
        string? Read(string key)
        {
            try { using var k = Registry.CurrentUser.OpenSubKey(key); return k?.GetValue("1") as string; }
            catch { return null; }
        }
        return (Read(ChromePolicyKey) == want, Read(EdgePolicyKey) == want);
    }
}
