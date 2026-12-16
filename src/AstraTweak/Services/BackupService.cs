using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace AstraTweak.Services;

public sealed record BackupInfo(string FilePath, DateTime CreatedAt, string Kind, int ValueCount);

public readonly record struct RestoreResult(int Applied, int Failed);

public sealed class BackupValue
{
    public string Hive { get; set; } = "";
    public string Path { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Exists { get; set; }
    public int Kind { get; set; }
    public object? Data { get; set; }
}

public sealed class BackupSnapshot
{
    public int Version { get; set; } = 1;
    public DateTime CreatedAt { get; set; }
    public string Kind { get; set; } = "manual";
    public string? PowerPlan { get; set; }
    public List<BackupValue> Values { get; set; } = [];
}

/// <summary>Registry snapshots plus the active power plan. JSON files live under %LOCALAPPDATA%\AstraTweak\backups.</summary>
public static class BackupService
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string DefaultDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AstraTweak", "backups");

    public static List<BackupInfo> List(string? directory = null)
    {
        var dir = directory ?? DefaultDirectory;
        var result = new List<BackupInfo>();
        try
        {
            if (!Directory.Exists(dir)) return result;
            foreach (var file in Directory.EnumerateFiles(dir, "*.json"))
            {
                try
                {
                    var snapshot = JsonSerializer.Deserialize<BackupSnapshot>(File.ReadAllText(file), Json);
                    if (snapshot is null) continue;
                    result.Add(new BackupInfo(file, snapshot.CreatedAt, snapshot.Kind, snapshot.Values.Count));
                }
                catch
                {
                    // unreadable or half-written file: skip it
                }
            }
        }
        catch
        {
            // unreadable backup folder
        }

        return result.OrderByDescending(b => b.CreatedAt).ToList();
    }

    public static BackupInfo Create(string kind, string? directory = null)
    {
        var dir = directory ?? DefaultDirectory;
        Directory.CreateDirectory(dir);

        var snapshot = new BackupSnapshot
        {
            CreatedAt = DateTime.UtcNow,
            Kind = kind,
            PowerPlan = ReadPowerPlan(),
            Values = Capture()
        };

        var stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
        var file = Path.Combine(dir, stamp + ".json");
        for (var i = 2; File.Exists(file); i++) file = Path.Combine(dir, $"{stamp}_{i}.json");

        File.WriteAllText(file, JsonSerializer.Serialize(snapshot, Json));
        PruneOld(dir, 20);
        return new BackupInfo(file, snapshot.CreatedAt, snapshot.Kind, snapshot.Values.Count);
    }

    public static RestoreResult Restore(string filePath)
    {
        var snapshot = JsonSerializer.Deserialize<BackupSnapshot>(File.ReadAllText(filePath), Json)
                       ?? throw new InvalidDataException("empty backup");

        // snapshot current state before changing it
        try { Create("before-restore", Path.GetDirectoryName(filePath)); } catch { }

        var applied = 0;
        var failed = 0;
        foreach (var value in snapshot.Values)
        {
            try
            {
                if (value.Exists)
                {
                    using var key = Root(value.Hive).CreateSubKey(value.Path, writable: true);
                    if (key is null) { failed++; continue; }
                    var kind = (RegistryValueKind)value.Kind;
                    key.SetValue(value.Name, Convert(value.Data, kind), kind);
                }
                else
                {
                    using var key = Root(value.Hive).OpenSubKey(value.Path, writable: true);
                    if (key is null) { applied++; continue; }
                    key.DeleteValue(value.Name, throwOnMissingValue: false);
                }
                applied++;
            }
            catch
            {
                failed++;
            }
        }

        if (Guid.TryParse(snapshot.PowerPlan, out var plan))
        {
            try { if (PowerSetActiveScheme(IntPtr.Zero, ref plan) != 0) failed++; }
            catch { failed++; }
        }

        return new RestoreResult(applied, failed);
    }

    public static void Delete(string filePath) => File.Delete(filePath);

    public const int MaxKeptBackups = 20;

    /// <summary>Keeps the newest backups so the folder does not grow without bound.</summary>
    public static int PruneOld(string? directory = null, int keep = MaxKeptBackups)
    {
        var dir = directory ?? DefaultDirectory;
        var removed = 0;
        try
        {
            if (!Directory.Exists(dir)) return 0;
            var files = Directory.GetFiles(dir, "*.json")
                .Select(f => new FileInfo(f))
                .OrderByDescending(f => f.CreationTimeUtc)
                .ThenByDescending(f => f.Name)
                .ToList();
            foreach (var f in files.Skip(Math.Max(1, keep)))
            {
                try { f.Delete(); removed++; } catch { }
            }
        }
        catch { }
        return removed;
    }

    private static List<BackupValue> Capture()
    {
        var values = new List<BackupValue>();
        foreach (var (hive, path, name) in Targets())
        {
            try
            {
                using var key = Root(hive).OpenSubKey(path);
                if (key is null) continue;
                var data = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                values.Add(data is null
                    ? new BackupValue { Hive = hive, Path = path, Name = name, Exists = false }
                    : new BackupValue { Hive = hive, Path = path, Name = name, Exists = true, Kind = (int)key.GetValueKind(name), Data = data });
            }
            catch { }
        }
        return values;
    }

    private static IEnumerable<(string Hive, string Path, string Name)> Targets()
    {
        foreach (var target in StaticTargets) yield return target;

        const string tcp = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";
        foreach (var sub in SubKeys(Registry.LocalMachine, tcp))
            foreach (var name in new[] { "TcpAckFrequency", "TCPNoDelay", "TcpDelAckTicks" })
                yield return ("HKLM", $@"{tcp}\{sub}", name);

        const string adapters = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";
        foreach (var sub in SubKeys(Registry.LocalMachine, adapters))
        {
            if (sub.Length != 4 || !int.TryParse(sub, out _)) continue;
            foreach (var name in new[] { "PnPCapabilities", "ReceiveBuffers", "TransmitBuffers" })
                yield return ("HKLM", $@"{adapters}\{sub}", name);
        }
    }

    private static IEnumerable<string> SubKeys(RegistryKey hive, string path)
    {
        try { using var key = hive.OpenSubKey(path); return key?.GetSubKeyNames() ?? []; }
        catch { return []; }
    }

    private static readonly (string Hive, string Path, string Name)[] StaticTargets =
    [
        ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled"),
        ("HKCU", @"System\GameConfigStore", "GameDVR_Enabled"),
        ("HKCU", @"System\GameConfigStore", "GameDVR_FSEBehaviorMode"),
        ("HKCU", @"Software\Microsoft\GameBar", "AutoGameModeEnabled"),
        ("HKCU", @"Control Panel\Desktop", "MenuShowDelay"),
        ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec"),
        ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "WaitForIdleState"),
        ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting"),
        ("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "NetworkThrottlingIndex"),
        ("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "SystemResponsiveness"),
        ("HKLM", @"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation"),
        ("HKLM", @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode"),
        ("HKLM", @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "DisablePagingExecutive"),
        ("HKLM", @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "LargeSystemCache"),
        ("HKLM", @"SYSTEM\CurrentControlSet\Services\Psched", "NonBestEffortLimit"),
        ("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\Psched", "NonBestEffortLimit"),
        ("HKLM", @"SYSTEM\CurrentControlSet\Services\DiagTrack", "Start"),
        ("HKLM", @"SYSTEM\CurrentControlSet\Services\SysMain", "Start"),
        ("HKLM", @"SYSTEM\CurrentControlSet\Services\WSearch", "Start"),
        ("HKLM", @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters", "EnablePrefetcher"),
        ("HKLM", @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters", "EnableSuperfetch"),
        ("HKLM", @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff"),
        ("HKCU", @"Control Panel\Mouse", "MouseSpeed"),
        ("HKCU", @"Control Panel\Mouse", "MouseThreshold1"),
        ("HKCU", @"Control Panel\Mouse", "MouseThreshold2"),
        ("HKCU", @"Control Panel\Accessibility\StickyKeys", "Flags"),
        ("HKCU", @"Control Panel\Accessibility\Keyboard Response", "Flags"),
        ("HKCU", @"Control Panel\Accessibility\ToggleKeys", "Flags"),
        ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency"),
        ("HKCU", @"Control Panel\Desktop", "DragFullWindows"),
        ("HKCU", @"Control Panel\Desktop", "UserPreferencesMask"),
        ("HKCU", @"Control Panel\Desktop", "JPEGImportQuality"),
        ("HKCU", @"Control Panel\Desktop\WindowMetrics", "MinAnimate"),
        ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations"),
        ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarDa"),
        ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarMn"),
        ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt"),
        ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "UseCompactMode"),
        ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_TrackProgs"),
        ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_TrackDocs"),
        ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "EnableAutoTray"),
        ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "DisallowShaking"),
        ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "SnapAssist"),
        ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowSyncProviderNotifications"),
        ("HKCU", @"System\GameConfigStore", "GameDVR_HonorUserFSEBehaviorMode"),
        ("HKCU", @"System\GameConfigStore", "GameDVR_EFSEFeatureFlags"),
        ("HKCU", @"System\GameConfigStore", "GameDVR_DXGIHonorFSEWindowsCompatible"),
        ("HKCU", @"System\GameConfigStore", "GameDVR_FSEBehavior"),
        ("HKCU", @"System\GameConfigStore", "GameDVR_DSEBehavior"),
        ("HKCU", @"Software\Microsoft\Windows\DWM", "EnableAeroPeek"),
        ("HKCU", @"Software\Microsoft\Windows\DWM", "AlwaysHibernateThumbnails"),
        ("HKLM", @"SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode"),
        ("HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA"),
        ("HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "VerboseStatus"),
        ("HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableSmartScreen"),
        ("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry"),
        ("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableWindowsConsumerFeatures"),
        ("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\Windows Search", "AllowCortana"),
        ("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\Windows Search", "AllowCloudSearch"),
        ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers", "DisableAutoplay"),
        ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled"),
        ("HKLM", @"SYSTEM\CurrentControlSet\Control\Remote Assistance", "fAllowToGetHelp"),
        ("HKLM", @"SOFTWARE\Policies\Microsoft\Edge", "StartupBoostEnabled"),
        ("HKLM", @"SOFTWARE\Policies\Microsoft\Edge", "BackgroundModeEnabled"),
        ("HKLM", @"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled"),
        ("HKCU", @"Software\Microsoft\Clipboard", "EnableClipboardHistory"),
        ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled"),
        ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\DeliveryOptimization", "SystemSettingsDownloadMode"),
        ("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\LocationAndSensors", "DisableLocation"),
        ("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis"),
        ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_IrisRecommendations"),
        ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_AccountNotifications"),
        ("HKLM", @"SOFTWARE\Microsoft\DirectX", "SwapEffectUpgradeEnable"),
        ("HKLM", @"SOFTWARE\Microsoft\DirectX", "FlipQueueSize"),
        ("HKCU", @"Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection"),
        ("HKCU", @"Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection"),
        ("HKCU", @"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod"),
        ("HKCU", @"Software\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy", "HasAccepted"),
        ("HKCU", @"Software\Microsoft\Personalization\Settings", "AcceptedPrivacyPolicy"),
        ("HKLM", @"SOFTWARE\Policies\Microsoft\InputPersonalization", "AllowInputPersonalization")
    ];

    private static RegistryKey Root(string hive) => hive == "HKLM" ? Registry.LocalMachine : Registry.CurrentUser;

    private static object Convert(object? data, RegistryValueKind kind)
    {
        if (data is not JsonElement element) return data ?? "";
        return kind switch
        {
            RegistryValueKind.DWord => element.GetInt32(),
            RegistryValueKind.QWord => element.GetInt64(),
            RegistryValueKind.Binary => System.Convert.FromBase64String(element.GetString() ?? ""),
            RegistryValueKind.MultiString => element.EnumerateArray().Select(v => v.GetString() ?? "").ToArray(),
            _ => element.GetString() ?? ""
        };
    }

    private static string? ReadPowerPlan()
    {
        try
        {
            if (PowerGetActiveScheme(IntPtr.Zero, out var pointer) != 0 || pointer == IntPtr.Zero) return null;
            try { return Marshal.PtrToStructure<Guid>(pointer).ToString("D"); }
            finally { LocalFree(pointer); }
        }
        catch { return null; }
    }

    [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);
    [DllImport("powrprof.dll")] private static extern uint PowerSetActiveScheme(IntPtr userRootPowerKey, ref Guid schemeGuid);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr hMem);
}
