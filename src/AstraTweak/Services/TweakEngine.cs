using Microsoft.Win32;

namespace AstraTweak.Services;

public readonly record struct TweakResult(bool Ok, string Message)
{
    public static TweakResult Success(string message = "") => new(true, message);
    public static TweakResult Fail(string message) => new(false, message);
}

public enum RegKind { Dword, String, DefaultString }

public sealed record TweakValue(string Hive, string Path, string Name, RegKind Kind, object OnValue, object? OffValue);

/// <summary>23 tweaks from the settings spec. Turning on writes the "on" values; turning off writes the documented "off" values (delete when null).</summary>
public static class TweakEngine
{
    private const string Hkcu = "HKCU";
    private const string Hklm = "HKLM";

    private static TweakValue D(string hive, string path, string name, int on, int? off) =>
        new(hive, path, name, RegKind.Dword, on, off);

    private static TweakValue S(string hive, string path, string name, string on, string? off) =>
        new(hive, path, name, RegKind.String, on, off);

    private static TweakValue Del(string hive, string path, string name, string on) =>
        new(hive, path, name, RegKind.String, on, null);

    private static TweakValue DelD(string hive, string path, string name, int on) =>
        new(hive, path, name, RegKind.Dword, on, null);

    private const string Cdm = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
    private const string Adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    private static readonly Dictionary<string, TweakValue[]> Defs = new(StringComparer.Ordinal)
    {
        // ---- Oyun ve Performans (7) ----
        ["bg-game-recording"] =
        [
            D(Hkcu, @"System\GameConfigStore", "GameDVR_Enabled", 0, 1),
            DelD(Hkcu, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0),
            DelD(Hklm, @"SOFTWARE\Policies\Microsoft\Windows\GameDVR", "AllowGameDVR", 0)
        ],
        ["gpu-sched"] = [DelD(Hklm, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2)],
        ["mouse-accel"] =
        [
            S(Hkcu, @"Control Panel\Mouse", "MouseSpeed", "0", "1"),
            S(Hkcu, @"Control Panel\Mouse", "MouseThreshold1", "0", "6"),
            S(Hkcu, @"Control Panel\Mouse", "MouseThreshold2", "0", "10")
        ],
        ["bg-apps"] = [DelD(Hklm, @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsRunInBackground", 2)],
        ["sticky-keys"] =
        [
            S(Hkcu, @"Control Panel\Accessibility\StickyKeys", "Flags", "506", "510"),
            S(Hkcu, @"Control Panel\Accessibility\ToggleKeys", "Flags", "58", "62"),
            S(Hkcu, @"Control Panel\Accessibility\Keyboard Response", "Flags", "122", "126")
        ],
        ["power-throttling"] = [DelD(Hklm, @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", 1)],
        ["fast-startup"] = [D(Hklm, @"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 0, 1)],

        // ---- Gizlilik (7) ----
        ["telemetry"] =
        [
            DelD(Hklm, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0),
            DelD(Hklm, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\DataCollection", "AllowTelemetry", 0)
        ],
        ["advertising-id"] =
        [
            D(Hkcu, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0, 1),
            DelD(Hklm, @"SOFTWARE\Policies\Microsoft\Windows\AdvertisingInfo", "DisabledByGroupPolicy", 1)
        ],
        ["activity-history"] =
        [
            DelD(Hklm, @"SOFTWARE\Policies\Microsoft\Windows\System", "EnableActivityFeed", 0),
            DelD(Hklm, @"SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities", 0),
            DelD(Hklm, @"SOFTWARE\Policies\Microsoft\Windows\System", "UploadUserActivities", 0)
        ],
        ["recommendations"] =
        [
            D(Hkcu, Cdm, "SubscribedContent-338388Enabled", 0, 1),
            D(Hkcu, Cdm, "SubscribedContent-338389Enabled", 0, 1),
            D(Hkcu, Cdm, "SubscribedContent-353694Enabled", 0, 1),
            D(Hkcu, Cdm, "SubscribedContent-353696Enabled", 0, 1),
            D(Hkcu, Cdm, "SystemPaneSuggestionsEnabled", 0, 1),
            D(Hkcu, Cdm, "SilentInstalledAppsEnabled", 0, 1)
        ],
        ["copilot"] =
        [
            DelD(Hkcu, @"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1),
            DelD(Hklm, @"SOFTWARE\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1),
            DelD(Hkcu, Adv, "ShowCopilotButton", 0)
        ],
        ["recall"] =
        [
            DelD(Hklm, @"SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1),
            DelD(Hkcu, @"Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1)
        ],
        ["search-web"] =
        [
            DelD(Hkcu, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1),
            DelD(Hkcu, @"Software\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled", 0)
        ],

        // ---- Görünüm (9) ----
        ["dark-theme"] =
        [
            D(Hkcu, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0, 1),
            D(Hkcu, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0, 1)
        ],
        ["end-task"] = [DelD(Hkcu, Adv + @"\TaskbarDeveloperSettings", "TaskbarEndTask", 1)],
        ["classic-context"] = [Del(Hkcu, @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32", "", "")],
        ["taskbar-left"] = [DelD(Hkcu, Adv, "TaskbarAl", 0)],
        ["widgets-off"] =
        [
            DelD(Hklm, @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0),
            DelD(Hklm, @"SOFTWARE\Policies\Microsoft\Windows\Windows Feeds", "EnableFeeds", 0)
        ],
        ["hide-search-box"] = [DelD(Hkcu, @"Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode", 0)],
        ["show-file-ext"] = [D(Hkcu, Adv, "HideFileExt", 0, 1)],
        ["show-hidden-files"] = [D(Hkcu, Adv, "Hidden", 1, 2)],
        ["explorer-this-pc"] = [DelD(Hkcu, Adv, "LaunchTo", 1)]
    };

    public static IReadOnlyCollection<string> Ids => Defs.Keys;

    private static readonly HashSet<string> Win11Only = new(StringComparer.Ordinal) { "recall", "end-task", "classic-context", "taskbar-left" };

    public static bool IsWindows11 => Environment.OSVersion.Version.Build >= 22000;

    public static bool IsSupported(string id) => IsWindows11 || !Win11Only.Contains(id);

    public static TweakResult Apply(string id, bool enable)
    {
        try
        {
            if (!Defs.TryGetValue(id, out var specs)) return TweakResult.Fail(Loc.T("Ayar bulunamadı."));
            if (!IsSupported(id)) return TweakResult.Fail(Loc.T("Bu ayar Windows 11 gerektirir."));

            if (id == "classic-context" && !enable)
            {
                try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}", false); } catch { }
                return TweakResult.Success();
            }

            foreach (var spec in specs)
            {
                if (enable)
                    SetValue(spec, spec.OnValue);
                else if (spec.OffValue is null)
                    DeleteValue(spec);
                else
                    SetValue(spec, spec.OffValue);
            }
            return TweakResult.Success();
        }
        catch (Exception ex)
        {
            return TweakResult.Fail(ex.Message);
        }
    }

    /// <summary>True when every "on" value of the tweak is currently in place.</summary>
    public static bool IsEnabled(string id)
    {
        try
        {
            if (!Defs.TryGetValue(id, out var specs)) return false;
            if (!IsSupported(id)) return false;
            if (id == "classic-context")
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32");
                return k != null && (k.GetValue("") as string ?? "") == "";
            }
            foreach (var spec in specs)
            {
                var v = ReadValue(spec);
                if (v == null) return false;
                if (spec.Kind == RegKind.Dword)
                {
                    if (v is not int i || i != Convert.ToInt32(spec.OnValue)) return false;
                }
                else
                {
                    if (!string.Equals(v as string ?? v.ToString(), spec.OnValue.ToString(), StringComparison.Ordinal)) return false;
                }
            }
            return true;
        }
        catch { return false; }
    }

    public static TweakResult TurnOffAll()
    {
        var errors = 0;
        foreach (var id in Defs.Keys)
        {
            if (!IsEnabled(id)) continue;
            if (!Apply(id, false).Ok) errors++;
        }
        return errors == 0 ? TweakResult.Success() : TweakResult.Fail(Loc.F("{0} ayar kapatılamadı.", errors));
    }

    private static RegistryKey Root(string hive) => hive == "HKLM" ? Registry.LocalMachine : Registry.CurrentUser;

    private static void SetValue(TweakValue spec, object value)
    {
        using var key = Root(spec.Hive).CreateSubKey(spec.Path, writable: true)
                        ?? throw new InvalidOperationException("Registry key açılamadı: " + spec.Path);
        if (spec.Kind == RegKind.Dword)
            key.SetValue(spec.Name, Convert.ToInt32(value), RegistryValueKind.DWord);
        else
            key.SetValue(spec.Name, value.ToString() ?? "", RegistryValueKind.String);
    }

    private static void DeleteValue(TweakValue spec)
    {
        using var key = Root(spec.Hive).OpenSubKey(spec.Path, writable: true);
        key?.DeleteValue(spec.Name, false);
    }

    private static object? ReadValue(TweakValue spec)
    {
        using var key = Root(spec.Hive).OpenSubKey(spec.Path);
        if (key == null) return null;
        return key.GetValue(spec.Name);
    }
}
