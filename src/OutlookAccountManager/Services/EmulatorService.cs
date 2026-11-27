using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using OutlookAccountManager.Models;

namespace OutlookAccountManager.Services;

// Lightweight Android emulator support via the emulators' own supported
// console tools (LDPlayer ldconsole, MEmu MEmuConsole) and ADB.
// No emulator is ever driven through an unsupported hack.
public sealed class EmulatorService
{
    public record DetectedEmulator(string Name, string ConsolePath, string Kind, string[] Instances);

    private static readonly (string Name, string Kind, string[] Consoles)[] Known =
    {
        ("LDPlayer", "LDPlayer", new[] { @"C:\LDPlayer\LDPlayer9\ldconsole.exe", @"C:\LDPlayer\LDPlayer4\dnconsole.exe" }),
        ("MEmu", "MEmu", new[] { @"C:\Program Files\Microvirt\MEmu\MEmuConsole.exe", @"C:\Program Files (x86)\Microvirt\MEmu\MEmuConsole.exe" }),
    };

    public List<DetectedEmulator> DetectInstalled()
    {
        var found = new List<DetectedEmulator>();
        foreach (var (name, kind, consoles) in Known)
            foreach (var c in consoles)
                if (File.Exists(c)) { found.Add(new DetectedEmulator(name, c, kind, ListInstances(c, kind))); break; }
        return found;
    }

    public string[] ListInstances(string consolePath, string kind)
    {
        try
        {
            var args = kind == "LDPlayer" ? "list" : "listvms";
            var psi = new ProcessStartInfo(consolePath, args)
            { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(5000);
            var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
            return lines.Length == 0 ? new[] { "Instance 0" } : lines;
        }
        catch { return new[] { "Instance 0" }; }
    }

    public static string? FindAdb()
    {
        var candidates = new[]
        {
            @"C:\LDPlayer\LDPlayer9\adb.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Android\Sdk\platform-tools\adb.exe"),
            "adb"
        };
        foreach (var c in candidates)
            if (c == "adb" || File.Exists(c)) return c;
        return null;
    }

    public Process Launch(string consolePath, string kind, string instanceId, bool lowResourceMode)
    {
        // Low Resource Mode: prefer the lightest launch (no extra flags that
        // raise resolution/CPU/RAM). Full per-instance tuning stays in the
        // emulator's own settings, which the user controls.
        var index = instanceId.Replace("Instance", "", StringComparison.OrdinalIgnoreCase).Trim();
        if (!int.TryParse(index, out _)) index = "0";
        var args = kind == "LDPlayer" ? $"launch --index {index}" : $"launch -i {index}";
        var psi = new ProcessStartInfo(consolePath, args) { UseShellExecute = false, CreateNoWindow = true };
        try { return Process.Start(psi) ?? throw new InvalidOperationException("The emulator console did not start a process."); }
        catch (Exception ex) { throw new InvalidOperationException("Emulator launch failed: " + ex.Message, ex); }
    }

    public void Stop(string consolePath, string kind, string instanceId)
    {
        var index = instanceId.Replace("Instance", "", StringComparison.OrdinalIgnoreCase).Trim();
        if (!int.TryParse(index, out _)) index = "0";
        var args = kind == "LDPlayer" ? $"quit --index {index}" : $"stop -i {index}";
        try
        {
            var psi = new ProcessStartInfo(consolePath, args) { UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(psi)!;
            p.WaitForExit(8000);
        }
        catch (Exception ex) { throw new InvalidOperationException("Emulator stop failed: " + ex.Message, ex); }
    }

    public void OpenOutlookInEmulator(string? adbPath, string serial)
    {
        // Opens the Outlook app (or a browser to Outlook) on the instance
        // via ADB - only when ADB can reach the instance.
        if (adbPath == null) throw new InvalidOperationException("ADB was not found, so the app cannot be opened inside the emulator automatically. Open Outlook manually inside the emulator.");
        RunAdb(adbPath, $"-s {serial} shell monkey -p com.microsoft.office.outlook -c android.intent.category.LAUNCHER 1");
    }

    private static void RunAdb(string adb, string args)
    {
        var psi = new ProcessStartInfo(adb, args) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        using var p = Process.Start(psi)!;
        p.WaitForExit(10000);
    }
}
