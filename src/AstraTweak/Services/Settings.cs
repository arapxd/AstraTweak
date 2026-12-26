using System.IO;
using System.Text.Json;

namespace AstraTweak.Services;

public sealed class AppSettings
{
    /// <summary>Settings file schema version. Bump and migrate in SettingsStore.Load when fields change.</summary>
    public int SchemaVersion { get; set; } = 1;
    public string Theme { get; set; } = "dark";
    public string Language { get; set; } = "tr";
    public bool Animations { get; set; } = true;
    public bool HardwareAcceleration { get; set; } = true;
    public bool Compact { get; set; }
    public bool LiveMetrics { get; set; } = true;
    public bool UpdateChecks { get; set; } = true;
    public bool GuardEnabled { get; set; } = true;
    public bool StartWithWindows { get; set; } = true;
    public bool MinimizeToTray { get; set; } = true;
    public string Profile { get; set; } = "auto";
    public bool TourSeen { get; set; }
    public string PendingVerify { get; set; } = "";
    public List<string> SelectedTweaks { get; set; } = [];
}

public static class SettingsStore
{
    private static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AstraTweak");

    private static readonly string FilePath = Path.Combine(Dir, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
                if (loaded.SchemaVersion < 1) loaded.SchemaVersion = 1;
                // Future migrations: if (loaded.SchemaVersion < 2) { ...; loaded.SchemaVersion = 2; }
                return loaded;
            }
        }
        catch
        {
            // corrupt or unreadable settings fall back to defaults
        }

        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }), new System.Text.UTF8Encoding(false));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch
        {
            // settings persistence must never crash the UI
        }
    }
}
