using System.IO;
using System.Text.Json;

namespace AstraTweak.Services;

public sealed class AppSettings
{
    public string Theme { get; set; } = "dark";
    public string Language { get; set; } = "tr";
    public bool Animations { get; set; } = true;
    public bool Compact { get; set; }
    public bool LiveMetrics { get; set; } = true;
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
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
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
            File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // settings persistence must never crash the UI
        }
    }
}
