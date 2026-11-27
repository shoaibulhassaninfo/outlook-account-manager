using System;
using System.IO;
using System.Text.Json;
using OutlookAccountManager.Models;

namespace OutlookAccountManager.Services;

public sealed class SettingsService
{
    private readonly string _path;
    public AppSettings Current { get; private set; } = new();

    public SettingsService()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OutlookAccountManager");
        // A folder that cannot be created must not kill startup: Load() is
        // defensive and falls back to defaults, Save() reports a readable error.
        try { Directory.CreateDirectory(dir); } catch { }
        _path = Path.Combine(dir, "settings.json");
        if (string.IsNullOrEmpty(Current.ExportFolder))
            Current.ExportFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Outlook Accounts");
        Load();
        if (string.IsNullOrEmpty(Current.ExportFolder))
            Current.ExportFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Outlook Accounts");
    }

    public void Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path));
                if (loaded != null) Current = loaded;
            }
        }
        catch { Current = new AppSettings(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) { throw new InvalidOperationException("Settings could not be saved: " + ex.Message, ex); }
    }

    public void RestoreDefaults()
    {
        Current = new AppSettings
        {
            ExportFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Outlook Accounts")
        };
        Save();
    }
}
