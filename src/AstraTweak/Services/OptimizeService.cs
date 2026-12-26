using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace AstraTweak.Services;

/// <summary>"Oyun modu" tek tık: uygulanan her şey (optimize et butonu.md). Geri alma state.json yedeğinden yapılır.</summary>
public static class OptimizeService
{
    private static readonly string StateDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AstraTweak");
    private static readonly string StateFile = Path.Combine(StateDir, "optimize-state.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public sealed class RegState
    {
        public string Hive { get; set; } = "";
        public string Path { get; set; } = "";
        public string Name { get; set; } = "";
        public bool Exists { get; set; }
        public int Kind { get; set; }
        public string? Value { get; set; }
    }

    public sealed class OptimizeState
    {
        public int Version { get; set; } = 1;
        public DateTime CreatedAt { get; set; }
        public List<RegState> Registry { get; set; } = [];
        public Dictionary<string, int> Services { get; set; } = new();
        public Dictionary<string, string?> Bcd { get; set; } = new();
        public bool BcdApplied { get; set; }
        public bool WasLaptop { get; set; }
        public List<string> MsiKeys { get; set; } = [];
        public string PreviousPowerPlan { get; set; } = "";
    }

    public readonly record struct OptimizeResult(bool Ok, string Message);

    private sealed record RegEntry(string Hive, string Path, string Name, int Kind, object Value);

    private const int REG_DWORD = 4;
    private const int REG_SZ = 1;

    private static readonly string[] DisabledServices =
    [
        "AJRouter","AppVClient","AssignedAccessManagerSvc","CscService","diagnosticshub.standardcollector.service","DiagTrack","dmwappushservice","DPS","Fax","icssvc",
        "InventorySvc","lfsvc","MapsBroker","MsKeyboardFilter","NcdAutoSetup","NetTcpPortSharing","PcaSvc","perceptionsimulation","PhoneSvc","PrintNotify",
        "RemoteAccess","RemoteRegistry","RetailDemo","SCardSvr","ScDeviceEnum","SCPolicySvc","SEMgrSvc","SensorDataService","SensrSvc","SharedAccess",
        "shpamsvc","SmsRouter","SNMPTrap","Spooler","stisvc","SysMain","TrkWks","UevAgentService","uhssvc","WalletService",
        "WdiServiceHost","WdiSystemHost","WebClient","wercplsupport","WerSvc","wisvc","WMPNetworkSvc","workfolderssvc","WpcMonSvc","WSearch"
    ];

    private static readonly string[] ManualServices =
    [
        "CDPSvc","edgeupdate","edgeupdatem","GoogleChromeElevationService","gupdate","gupdatem","LanmanServer","lltdsvc","MicrosoftEdgeElevationService","MSiSCSI",
        "PushToInstall","SessionEnv","StorSvc","TapiSrv","TermService","UmRdpService","Wecsvc","whesvc","WSAIFabricSvc"
    ];

    public static bool HasState => File.Exists(StateFile);

    public static bool IsWindows11 => Environment.OSVersion.Version.Build >= 22000;

    public static bool IsLaptop()
    {
        try
        {
            if (GetSystemPowerStatus(out var sps))
                return (sps.BatteryFlag & 128) == 0 && sps.BatteryFlag != 255;
        }
        catch { }
        return false;
    }

    public static OptimizeResult Optimize(IProgress<string>? progress = null, Action<string>? stage = null)
    {
        try
        {
            // 1) Geri yükleme noktası (oluşturulamazsa uyarı loglanır, state.json yedeği yine alınır)
            stage?.Invoke("restore");
            progress?.Report(Loc.T("Geri yükleme noktası oluşturuluyor..."));
            RestorePointMessage = TryCreateRestorePoint();

            // 2) Daha önce bir mod uygulanmışsa önce o geri alınır.
            if (HasState)
            {
                stage?.Invoke("revert");
                progress?.Report(Loc.T("Önceki mod geri alınıyor..."));
                Revert(progress);
            }

            Directory.CreateDirectory(StateDir);
            var state = new OptimizeState { CreatedAt = DateTime.UtcNow, WasLaptop = IsLaptop() };
            var laptop = state.WasLaptop;
            var ramGb = SystemInfo.RamTotalBytes / 1024.0 / 1024.0 / 1024.0;
            var oldGpu = IsOldGpu(SystemInfo.GpuName);
            AppLog.Write($"Optimize facts: laptop={laptop}, ramGb={ramGb:0.#}, oldGpu={oldGpu}, gpu={SystemInfo.GpuName}");

            var entries = BuildRegistryEntries(laptop, oldGpu);
            var touched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            stage?.Invoke("services");
            progress?.Report(Loc.T("Servisler ayarlanıyor..."));
            var disabledList = DisabledServices.ToList();
            var manualList = ManualServices.ToList();

            foreach (var svc in disabledList.Concat(manualList))
            {
                var start = ReadServiceStart(svc);
                if (start == null) continue;
                state.Services[svc] = start.Value;
            }
            SaveState(state);

            foreach (var svc in disabledList)
                TrySetServiceStart(svc, 4);
            foreach (var svc in manualList)
                TrySetServiceStart(svc, 3);

            stage?.Invoke("registry");
            progress?.Report(Loc.T("Kayıt defteri ayarları uygulanıyor..."));
            foreach (var e in entries)
            {
                var id = e.Hive + "|" + e.Path + "|" + e.Name;
                if (touched.Add(id))
                    state.Registry.Add(CaptureRegistry(e.Hive, e.Path, e.Name));
                WriteRegistry(e);
            }

            // TCP: IP adresi olan her ağ kartına
            try
            {
                const string ifaces = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";
                using var root = Registry.LocalMachine.OpenSubKey(ifaces);
                if (root != null)
                {
                    foreach (var nic in root.GetSubKeyNames())
                    {
                        using var k = root.OpenSubKey(nic);
                        if (k == null) continue;
                        var ip = k.GetValue("DhcpIPAddress") as string;
                        var ips = k.GetValue("IPAddress") as string[];
                        var hasIp = (!string.IsNullOrWhiteSpace(ip) && ip != "0.0.0.0") ||
                                    (ips != null && ips.Any(x => !string.IsNullOrWhiteSpace(x) && x != "0.0.0.0"));
                        if (!hasIp) continue;
                        foreach (var name in new[] { "TcpAckFrequency", "TCPNoDelay" })
                        {
                            var path = ifaces + "\\" + nic;
                            var id = "HKLM|" + path + "|" + name;
                            if (touched.Add(id)) state.Registry.Add(CaptureRegistry("HKLM", path, name));
                            WriteRegistry(new RegEntry("HKLM", path, name, REG_DWORD, 1));
                        }
                    }
                }
            }
            catch (Exception ex) { AppLog.Write("Optimize TCP NIC: " + ex.Message); }

            // 5) Açılış (BCD) ayarları — BitLocker açıksa/okunamazsa atlanır
            stage?.Invoke("bcd");
            progress?.Report(Loc.T("Açılış (BCD) ayarları..."));
            if (!BitLockerOnOrUnknown())
            {
                var bcdTargets = new List<(string name, string value)>
                {
                    ("useplatformclock", "No"),
                    ("tscsyncpolicy", "Enhanced"),
                    ("bootmenupolicy", "Legacy"),
                    ("quietboot", "Yes")
                };
                if (!laptop) bcdTargets.Insert(0, ("disabledynamictick", "Yes"));

                foreach (var (name, value) in bcdTargets)
                {
                    state.Bcd[name] = ReadBcdValue(name);
                    Run("bcdedit", $"/set {{current}} {name} {value}");
                }
                state.BcdApplied = true;
            }
            else AppLog.Write("Optimize: BitLocker açık/okunamaz, BCD ayarları atlandı.");

            stage?.Invoke("msi");
            progress?.Report(Loc.T("MSI modu ayarlanıyor..."));
            TryApplyMsi(state);

            // Astra Performance güç planı (ekran görüntülerindeki tüm değerler)
            stage?.Invoke("power");
            progress?.Report(Loc.T("Astra Performance güç planı uygulanıyor..."));
            var plan = PowerPlanService.EnsureAndApply();
            state.PreviousPowerPlan = plan.PreviousGuid;
            AppLog.Write("PowerPlan apply: " + (plan.Ok ? "ok" : "partial"));

            SaveState(state);

            // 6) Görsel efektler + Explorer
            stage?.Invoke("visual");
            progress?.Report(Loc.T("Görsel efektler uygulanıyor..."));
            ApplyVisualEffects();
            RestartExplorer();

            // 7) OneDrive kaldırılır
            stage?.Invoke("onedrive");
            progress?.Report(Loc.T("OneDrive kaldırılıyor..."));
            try { RemoveOneDrive(); } catch (Exception ex) { AppLog.Write("Optimize OneDrive: " + ex.Message); }

            stage?.Invoke("done");
            AppLog.Write("Optimize tamamlandı.");
            return new OptimizeResult(true, Loc.T("Oyun modu uygulandı."));
        }
        catch (Exception ex)
        {
            AppLog.Write("Optimize hata: " + ex);
            return new OptimizeResult(false, ex.Message);
        }
    }

    public static string RestorePointMessage { get; private set; } = "";

    private static string TryCreateRestorePoint()
    {
        try
        {
            var psi = new ProcessStartInfo("powershell",
                "-NoProfile -ExecutionPolicy Bypass -Command \"try { Checkpoint-Computer -Description 'Astra Tweak' -RestorePointType 'MODIFY_SETTINGS' -ErrorAction Stop; 'OK' } catch { $_.Exception.Message }\"")
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8
            };
            using var p = Process.Start(psi);
            if (p == null) return "Geri yükleme noktası: PowerShell başlatılamadı.";
            var output = (p.StandardOutput.ReadToEnd() + " " + p.StandardError.ReadToEnd()).Trim();
            p.WaitForExit(30000);
            if (output.Contains("OK")) return "Geri yükleme noktası oluşturuldu.";
            AppLog.Write("Restore point not created: " + output);
            return "Geri yükleme noktası oluşturulamadı (Sistem Koruması kapalı veya 24 saat sınırı).";
        }
        catch (Exception ex) { AppLog.Write("Restore point: " + ex.Message); return "Geri yükleme noktası oluşturulamadı."; }
    }

    public static OptimizeResult Revert(IProgress<string>? progress = null)
    {
        try
        {
            if (!File.Exists(StateFile)) return new OptimizeResult(false, Loc.T("Geri alınacak kayıt bulunamadı."));
            var state = JsonSerializer.Deserialize<OptimizeState>(File.ReadAllText(StateFile), Json);
            if (state == null) return new OptimizeResult(false, Loc.T("Geri alınacak kayıt bulunamadı."));

            progress?.Report(Loc.T("Kayıt defteri geri yükleniyor..."));
            foreach (var r in state.Registry)
            {
                try
                {
                    if (r.Exists)
                    {
                        using var key = Root(r.Hive).CreateSubKey(r.Path, writable: true);
                        if (key == null) continue;
                        if (r.Kind == REG_DWORD)
                            key.SetValue(r.Name, int.Parse(r.Value ?? "0"), RegistryValueKind.DWord);
                        else
                            key.SetValue(r.Name, r.Value ?? "", RegistryValueKind.String);
                    }
                    else
                    {
                        using var key = Root(r.Hive).OpenSubKey(r.Path, writable: true);
                        key?.DeleteValue(r.Name, false);
                    }
                }
                catch (Exception ex) { AppLog.Write($"Revert reg {r.Path}\\{r.Name}: {ex.Message}"); }
            }

            progress?.Report(Loc.T("Servisler geri yükleniyor..."));
            foreach (var kv in state.Services)
                TrySetServiceStart(kv.Key, kv.Value, force: true);

            if (state.BcdApplied)
            {
                progress?.Report(Loc.T("Önyükleme ayarları geri yükleniyor..."));
                foreach (var kv in state.Bcd)
                {
                    if (kv.Value == null) Run("bcdedit", $"/deletevalue {{current}} {kv.Key}");
                    else Run("bcdedit", $"/set {{current}} {kv.Key} {kv.Value}");
                }
            }

            foreach (var keyPath in state.MsiKeys)
            {
                try
                {
                    using var key = Registry.LocalMachine.OpenSubKey(keyPath, writable: true);
                    key?.DeleteValue("MSISupported", false);
                    key?.DeleteValue("DevicePriority", false);
                }
                catch { }
            }

            RestoreVisualEffects();
            if (!string.IsNullOrWhiteSpace(state.PreviousPowerPlan))
                PowerPlanService.Activate(state.PreviousPowerPlan);
            RestartExplorer();

            try { File.Delete(StateFile); } catch { }
            AppLog.Write("Optimize geri alındı.");
            return new OptimizeResult(true, Loc.T("Oyun modu geri alındı."));
        }
        catch (Exception ex)
        {
            AppLog.Write("Revert hata: " + ex);
            return new OptimizeResult(false, ex.Message);
        }
    }

    // ------------------------------------------------------------ registry entries

    private static bool IsOldGpu(string gpuName)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(gpuName)) return true;
            var g = gpuName.ToUpperInvariant();
            // NVIDIA GTX 10xx / 9xx / 7xx / 6xx and older
            var m = System.Text.RegularExpressions.Regex.Match(g, @"GTX\s*(\d{3,4})");
            if (m.Success && int.TryParse(m.Groups[1].Value, out var nv) && nv < 1600) return true;
            if (g.Contains("GT ") || g.Contains("GTX 4") || g.Contains("GTX 5")) return true;
            // AMD RX 5xx / 4xx / 3xx / 2xx, R9/R7/R5
            var rx = System.Text.RegularExpressions.Regex.Match(g, @"RX\s*(\d{3,4})");
            if (rx.Success && int.TryParse(rx.Groups[1].Value, out var amd) && amd < 5000) return true;
            if (g.Contains(" R9 ") || g.Contains(" R7 ") || g.Contains(" R5 ")) return true;
            return false;
        }
        catch { return false; }
    }

    private static List<RegEntry> BuildRegistryEntries(bool laptop, bool oldGpu)
    {
        var list = new List<RegEntry>();
        void D(string hive, string path, string name, int value) => list.Add(new RegEntry(hive, path, name, REG_DWORD, value));
        void S(string hive, string path, string name, string value) => list.Add(new RegEntry(hive, path, name, REG_SZ, value));

        const string sp = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
        D("HKLM", sp, "NetworkThrottlingIndex", -1);
        D("HKLM", sp, "SystemResponsiveness", 0);
        D("HKLM", sp, "NoLazyMode", 1);
        const string games = sp + @"\Tasks\Games";
        D("HKLM", games, "GPU Priority", 8);
        D("HKLM", games, "Priority", 6);
        S("HKLM", games, "Scheduling Category", "High");
        S("HKLM", games, "SFIO Priority", "High");
        D("HKLM", games, "LatencySensitivityHint", 1);

        const string cdm = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
        D("HKCU", cdm, "SubscribedContent-338389Enabled", 0);
        D("HKCU", cdm, "SystemPaneSuggestionsEnabled", 0);
        D("HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\DriverSearching", "SearchOrderConfig", 0);
        D("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0);

        D("HKLM", @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", oldGpu ? 1 : 2);
        D("HKLM", @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "TdrDelay", 10);
        D("HKLM", @"SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode", 5);
        D("HKLM", @"SOFTWARE\Microsoft\DirectX", "MaxFrameLatency", 1);
        D("HKLM", @"SOFTWARE\Microsoft\DirectX", "FlipQueueSize", 1);
        D("HKLM", @"SOFTWARE\Microsoft\DirectX", "SwapEffectUpgradeEnable", 1);
        D("HKLM", @"SYSTEM\CurrentControlSet\Services\DXGKrnl\Parameters", "ThreadPriority", 15);

        D("HKLM", @"SYSTEM\CurrentControlSet\Control", "SvcHostSplitThresholdInKB", -1);
        D("HKLM", @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "GlobalTimerResolutionRequests", 1);
        if (!laptop) D("HKLM", @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", 1);
        if (!laptop) D("HKLM", @"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled", 0);
        D("HKLM", @"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", 38);
        D("HKLM", @"SYSTEM\CurrentControlSet\Control\PriorityControl", "IRQ16Priority", 1);
        D("HKLM", @"SYSTEM\CurrentControlSet\Control\PriorityControl", "IRQ8Priority", 1);

        // Bellek bütünlüğü (HVCI) kapat
        D("HKLM", @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", 0);
        // Spectre/Meltdown azaltmalarını kapat
        D("HKLM", @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "FeatureSettingsOverride", 3);
        D("HKLM", @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "FeatureSettingsOverrideMask", 3);

        S("HKLM", @"SOFTWARE\Classes\AllFilesystemObjects\shellex\ContextMenuHandlers\Copy To", "", "{C2FBB630-2971-11D1-A18C-00C04FD75D13}");
        S("HKLM", @"SOFTWARE\Classes\AllFilesystemObjects\shellex\ContextMenuHandlers\Move To", "", "{C2FBB631-2971-11D1-A18C-00C04FD75D13}");
        const string desktop = @"Control Panel\Desktop";
        S("HKCU", desktop, "HungAppTimeout", "1000");
        S("HKCU", desktop, "WaitToKillAppTimeout", "2000");
        S("HKCU", desktop, "LowLevelHooksTimeout", "1000");
        const string polExplorer = @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer";
        D("HKCU", polExplorer, "NoLowDiskSpaceChecks", 1);
        D("HKCU", polExplorer, "LinkResolveIgnoreLinkInfo", 1);
        D("HKCU", polExplorer, "NoResolveSearch", 1);
        D("HKCU", polExplorer, "NoResolveTrack", 1);
        D("HKCU", polExplorer, "NoInternetOpenWith", 1);
        S("HKCU", @"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0");
        const string dwm = @"Software\Microsoft\Windows\DWM";
        D("HKCU", dwm, "EnableAeroPeek", 0);
        D("HKCU", dwm, "AlwaysHibernateThumbnails", 0);
        const string adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        D("HKCU", adv, "TaskbarAnimations", 0);
        D("HKCU", adv, "ListviewAlphaSelect", 0);
        D("HKCU", adv, "ListviewShadow", 0);
        D("HKCU", adv, "LaunchTo", 1);
        D("HKCU", adv, "HideFileExt", 0);
        D("HKCU", adv, "Start_TrackDocs", 0);
        S("HKCU", desktop, "MenuShowDelay", "0");
        D("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer", "ShowFrequent", 0);
        D("HKCU", @"Software\Microsoft\Windows\CurrentVersion\SearchSettings", "IsDeviceSearchHistoryEnabled", 0);
        D("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\Explorer", "ShowOrHideMostUsedApps", 2);
        D("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\Explorer", "HideRecentlyAddedApps", 1);

        const string nv = @"SYSTEM\CurrentControlSet\Services\nvlddmkm\Parameters";
        D("HKLM", nv, "DisablePreemption", 0);
        D("HKLM", nv, "EnableAggressivePStateControl", 0);
        D("HKLM", nv, "EnableCEPreemption", 1);
        D("HKLM", nv, "IdleDetectionDelayMs", 100);
        D("HKLM", nv, "ThreadPriority", 31);

        const string gcs = @"System\GameConfigStore";
        D("HKCU", @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1);
        D("HKCU", gcs, "GameDVR_Enabled", 0);
        D("HKCU", gcs, "GameDVR_DSEBehavior", 2);
        D("HKCU", gcs, "GameDVR_FSEBehavior", 2);
        D("HKCU", gcs, "GameDVR_FSEBehaviorMode", 2);
        D("HKCU", gcs, "GameDVR_HonorUserFSEBehaviorMode", 1);
        D("HKCU", gcs, "GameDVR_DXGIHonorFSEWindowsCompatible", 0);
        D("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\GameDVR", "AllowGameDVR", 0);
        D("HKLM", @"SOFTWARE\Microsoft\PolicyManager\default\ApplicationManagement\AllowGameDVR", "value", 0);
        D("HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0);
        D("HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\GameDVR", "GameDVR_Enabled", 0);
        const string gameDvr = @"Software\Microsoft\Windows\CurrentVersion\GameDVR";
        D("HKCU", gameDvr, "AppCaptureEnabled", 0);
        D("HKCU", gameDvr, "AudioCaptureEnabled", 0);
        D("HKCU", gameDvr, "HistoricalCaptureEnabled", 0);
        D("HKCU", gameDvr, "CursorCaptureEnabled", 0);
        D("HKCU", gameDvr, "MicrophoneCaptureEnabled", 0);
        D("HKCU", gameDvr, "GameDVR_Enabled", 0);
        const string gameBar = @"Software\Microsoft\GameBar";
        D("HKCU", gameBar, "AutoGameModeEnabled", 0);
        D("HKCU", gameBar, "AllowAutoGameMode", 0);
        D("HKCU", gameBar, "UseNexusForGameBarEnabled", 0);
        D("HKCU", gameBar, "ShowStartupPanel", 0);
        D("HKCU", gameBar, "GamePanelStartupTipIndex", 3);
        D("HKCU", gameBar, "VKToggleGameBar", 0);
        D("HKCU", gameBar, "VKMToggleGameBar", 0);
        D("HKCU", gameBar, "VKSaveHistoricalVideo", 0);
        D("HKCU", gameBar, "VKToggleRecording", 0);
        D("HKCU", gameBar, "VKTakeScreenshot", 0);
        D("HKCU", gameBar, "VKToggleBroadcast", 0);
        D("HKCU", gameBar, "VKMToggleBroadcast", 0);

        D("HKLM", @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters", "TcpAckFrequency", 1);
        D("HKLM", @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters", "TCPNoDelay", 1);

        return list;
    }

    private static RegistryKey Root(string hive) => hive == "HKLM" ? Registry.LocalMachine : Registry.CurrentUser;

    private static RegState CaptureRegistry(string hive, string path, string name)
    {
        try
        {
            using var key = Root(hive).OpenSubKey(path);
            if (key == null) return new RegState { Hive = hive, Path = path, Name = name, Exists = false };
            var data = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (data == null) return new RegState { Hive = hive, Path = path, Name = name, Exists = false };
            var kind = (int)key.GetValueKind(name);
            return new RegState
            {
                Hive = hive, Path = path, Name = name, Exists = true, Kind = kind,
                Value = data is int i ? i.ToString() : data.ToString()
            };
        }
        catch { return new RegState { Hive = hive, Path = path, Name = name, Exists = false }; }
    }

    private static void WriteRegistry(RegEntry e)
    {
        try
        {
            using var key = Root(e.Hive).CreateSubKey(e.Path, writable: true);
            if (key == null) return;
            if (e.Kind == REG_DWORD) key.SetValue(e.Name, Convert.ToInt32(e.Value), RegistryValueKind.DWord);
            else key.SetValue(e.Name, e.Value.ToString() ?? "", RegistryValueKind.String);
        }
        catch (Exception ex) { AppLog.Write($"Optimize reg {e.Path}\\{e.Name}: {ex.Message}"); }
    }

    // ------------------------------------------------------------ services

    private static int? ReadServiceStart(string name)
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + name);
            return k?.GetValue("Start") is int v ? v : null;
        }
        catch { return null; }
    }

    private static void TrySetServiceStart(string name, int start, bool force = false)
    {
        try
        {
            if (!force && ReadServiceStart(name) == null) return;
            using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + name, writable: true);
            k?.SetValue("Start", start, RegistryValueKind.DWord);
        }
        catch (Exception ex) { AppLog.Write($"Service {name}: {ex.Message}"); }
    }

    // ------------------------------------------------------------ BCD

    private static bool BitLockerOnOrUnknown()
    {
        try
        {
            var psi = new ProcessStartInfo("powershell", "-NoProfile -Command \"try { (Get-BitLockerVolume -MountPoint $env:SystemDrive).ProtectionStatus } catch { 'Unknown' }\"")
            {
                UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            if (p == null) return true;
            var output = p.StandardOutput.ReadToEnd().Trim();
            p.WaitForExit(8000);
            if (string.IsNullOrWhiteSpace(output)) return true;
            if (output.Contains("Unknown", StringComparison.OrdinalIgnoreCase)) return true;
            if (output.Contains("On", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        catch { return true; }
    }

    private static string? ReadBcdValue(string name)
    {
        try
        {
            var outText = Run("bcdedit", "/enum {current}");
            foreach (var line in outText.Split('\n'))
            {
                var t = line.Trim();
                if (t.StartsWith(name, StringComparison.OrdinalIgnoreCase))
                {
                    var idx = t.IndexOf(' ');
                    return idx > 0 ? t[(idx + 1)..].Trim() : "";
                }
            }
        }
        catch { }
        return null;
    }

    // ------------------------------------------------------------ MSI

    private static void TryApplyMsi(OptimizeState state)
    {
        try
        {
            const string pciPath = @"SYSTEM\CurrentControlSet\Enum\PCI";
            using var pci = Registry.LocalMachine.OpenSubKey(pciPath);
            if (pci == null) return;
            foreach (var dev in pci.GetSubKeyNames())
            {
                using var devKey = pci.OpenSubKey(dev);
                if (devKey == null) continue;
                foreach (var inst in devKey.GetSubKeyNames())
                {
                    using var instKey = devKey.OpenSubKey(inst);
                    if (instKey == null) continue;
                    var cls = instKey.GetValue("Class") as string;
                    if (cls is not ("Display" or "Net" or "USB")) continue;
                    var msiPath = $@"SYSTEM\CurrentControlSet\Enum\PCI\{dev}\{inst}\Device Parameters\Interrupt Management\MessageSignaledInterruptProperties";
                    var prioPath = $@"SYSTEM\CurrentControlSet\Enum\PCI\{dev}\{inst}\Device Parameters\Interrupt Management\Affinity Policy";
                    try
                    {
                        using var msi = Registry.LocalMachine.CreateSubKey(msiPath);
                        msi?.SetValue("MSISupported", 1, RegistryValueKind.DWord);
                        using var prio = Registry.LocalMachine.CreateSubKey(prioPath);
                        prio?.SetValue("DevicePriority", 3, RegistryValueKind.DWord);
                        state.MsiKeys.Add(msiPath);
                        state.MsiKeys.Add(prioPath);
                    }
                    catch (Exception ex) { AppLog.Write($"MSI {dev}: {ex.Message}"); }
                }
            }
        }
        catch (Exception ex) { AppLog.Write("MSI: " + ex.Message); }
    }

    // ------------------------------------------------------------ visual effects

    private static void ApplyVisualEffects()
    {
        try
        {
            using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", true))
                key?.SetValue("VisualFXSetting", 3, RegistryValueKind.DWord);

            try
            {
                using var desk = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", true);
                if (desk?.GetValue("UserPreferencesMask") is byte[] mask && mask.Length >= 5)
                {
                    var m = (byte[])mask.Clone();
                    int[] bits = [1, 2, 3, 10, 11, 13, 18, 33];
                    foreach (var b in bits)
                    {
                        var i = b / 8;
                        if (i < m.Length) m[i] = (byte)(m[i] & (0xFF ^ (1 << (b % 8))));
                    }
                    desk.SetValue("UserPreferencesMask", m, RegistryValueKind.Binary);
                }
                desk?.SetValue("DragFullWindows", "0", RegistryValueKind.String);
            }
            catch (Exception ex) { AppLog.Write("VisualFX mask: " + ex.Message); }

            using (var wm = Registry.CurrentUser.CreateSubKey(@"Control Panel\Desktop\WindowMetrics", true))
                wm?.SetValue("MinAnimate", "0", RegistryValueKind.String);
            using (var adv = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", true))
            {
                adv?.SetValue("TaskbarAnimations", 0, RegistryValueKind.DWord);
                adv?.SetValue("ListviewAlphaSelect", 0, RegistryValueKind.DWord);
                adv?.SetValue("ListviewShadow", 0, RegistryValueKind.DWord);
            }
            using (var dwm = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\DWM", true))
            {
                dwm?.SetValue("EnableAeroPeek", 0, RegistryValueKind.DWord);
                dwm?.SetValue("AlwaysHibernateThumbnails", 0, RegistryValueKind.DWord);
            }
            if (IsWindows11)
            {
                using var k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32", true);
                k?.SetValue("", "", RegistryValueKind.String);
            }
        }
        catch (Exception ex) { AppLog.Write("VisualFX: " + ex.Message); }
    }

    private static void RestoreVisualEffects()
    {
        try
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", true))
                if (k?.GetValue("VisualFXSetting") is int v && v == 3) k.SetValue("VisualFXSetting", 0, RegistryValueKind.DWord);
            using (var wm = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop\WindowMetrics", true))
                if (wm?.GetValue("MinAnimate")?.ToString() == "0") wm.SetValue("MinAnimate", "1", RegistryValueKind.String);
            using (var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", true))
                if (k?.GetValue("MenuShowDelay")?.ToString() == "0") k.SetValue("MenuShowDelay", "400", RegistryValueKind.String);
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", true))
            {
                if (k?.GetValue("TaskbarAnimations") is int t && t == 0) k.SetValue("TaskbarAnimations", 1, RegistryValueKind.DWord);
                if (k?.GetValue("ListviewAlphaSelect") is int a && a == 0) k.SetValue("ListviewAlphaSelect", 1, RegistryValueKind.DWord);
                if (k?.GetValue("ListviewShadow") is int l && l == 0) k.SetValue("ListviewShadow", 1, RegistryValueKind.DWord);
            }
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM", true))
            {
                if (k?.GetValue("EnableAeroPeek") is int ap && ap == 0) k.SetValue("EnableAeroPeek", 1, RegistryValueKind.DWord);
                if (k?.GetValue("AlwaysHibernateThumbnails") is int ah && ah == 0) k.SetValue("AlwaysHibernateThumbnails", 1, RegistryValueKind.DWord);
            }
        }
        catch (Exception ex) { AppLog.Write("RestoreVisualFX: " + ex.Message); }
    }

    // ------------------------------------------------------------ OneDrive

    private static void RemoveOneDrive()
    {
        try
        {
            foreach (var p in Process.GetProcessesByName("OneDrive")) { try { p.Kill(); } catch { } }
            var setup = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "OneDriveSetup.exe");
            if (File.Exists(setup))
            {
                var psi = new ProcessStartInfo(setup, "/uninstall") { UseShellExecute = false, CreateNoWindow = true };
                using var p = Process.Start(psi);
                p?.WaitForExit(30000);
            }
            TryDeleteDir(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "OneDrive"));
            TryDeleteDir(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "OneDrive"));
            var startMenu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", "OneDrive.lnk");
            if (File.Exists(startMenu)) File.Delete(startMenu);
        }
        catch (Exception ex) { AppLog.Write("OneDrive: " + ex.Message); }
    }

    private static void TryDeleteDir(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
    }

    // ------------------------------------------------------------ Windows Update

    public static bool IsWindowsUpdateDisabled() => GetWindowsUpdateMode() == "off";

    /// <summary>"on" | "security" | "off" — reads from the update policy registry.</summary>
    public static string GetWindowsUpdateMode()
    {
        try
        {
            using var au = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU");
            var noAuto = au?.GetValue("NoAutoUpdate") is int n && n == 1;
            using var wu = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate");
            var exclDrivers = wu?.GetValue("ExcludeWUDriversInQualityUpdate") is int d && d == 1;
            var defer = wu?.GetValue("DeferFeatureUpdates") is int df && df == 1;
            if (noAuto) return "off";
            if (exclDrivers || defer) return "security";
            return "on";
        }
        catch { return "on"; }
    }

    public static void SetWindowsUpdateMode(string mode)
    {
        if (mode == "off") DisableWindowsUpdate();
        else if (mode == "security") SecurityWindowsUpdate();
        else RestoreWindowsUpdate();
    }

    /// <summary>Only critical security updates: automatic updates stay on, feature/driver updates are blocked.</summary>
    public static void SecurityWindowsUpdate()
    {
        try
        {
            RestoreWindowsUpdate();
            using (var wu = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", true))
            {
                wu?.SetValue("ExcludeWUDriversInQualityUpdate", 1, RegistryValueKind.DWord);
                wu?.SetValue("DeferFeatureUpdates", 1, RegistryValueKind.DWord);
                wu?.SetValue("DeferFeatureUpdatesPeriodInDays", 365, RegistryValueKind.DWord);
                wu?.SetValue("BranchReadinessLevel", 20, RegistryValueKind.DWord);
            }
            AppLog.Write("Windows Update mode: security only");
        }
        catch (Exception ex) { AppLog.Write("WU security: " + ex.Message); }
    }

    public static void DisableWindowsUpdate()
    {
        try
        {
            using (var au = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", true))
                au?.SetValue("NoAutoUpdate", 1, RegistryValueKind.DWord);
            using (var wu = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", true))
                wu?.SetValue("ExcludeWUDriversInQualityUpdate", 1, RegistryValueKind.DWord);

            var now = DateTime.UtcNow;
            var end = now.AddDays(3650).ToString("yyyy-MM-ddTHH:mm:ssZ");
            using (var ux = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings", true))
            {
                ux?.SetValue("FlightSettingsMaxPauseDays", 3650, RegistryValueKind.DWord);
                ux?.SetValue("PauseFeatureUpdatesStartTime", now.ToString("yyyy-MM-ddTHH:mm:ssZ"), RegistryValueKind.String);
                ux?.SetValue("PauseFeatureUpdatesEndTime", end, RegistryValueKind.String);
                ux?.SetValue("PauseQualityUpdatesStartTime", now.ToString("yyyy-MM-ddTHH:mm:ssZ"), RegistryValueKind.String);
                ux?.SetValue("PauseQualityUpdatesEndTime", end, RegistryValueKind.String);
                ux?.SetValue("PauseUpdatesExpiryTime", end, RegistryValueKind.String);
            }
            foreach (var s in new[] { "wuauserv", "UsoSvc", "WaaSMedicSvc", "DoSvc" })
                TrySetServiceStart(s, 4, force: true);
            AppLog.Write("Windows Update mode: off");
        }
        catch (Exception ex) { AppLog.Write("WU disable: " + ex.Message); }
    }

    public static void RestoreWindowsUpdate()
    {
        try
        {
            DeleteValue(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "NoAutoUpdate");
            DeleteValue(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "ExcludeWUDriversInQualityUpdate");
            DeleteValue(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "DeferFeatureUpdates");
            DeleteValue(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "DeferFeatureUpdatesPeriodInDays");
            DeleteValue(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "BranchReadinessLevel");
            foreach (var s in new[] { "wuauserv", "UsoSvc", "WaaSMedicSvc", "DoSvc" })
            {
                using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + s, true);
                if (k == null) continue;
                var def = s == "wuauserv" ? 3 : s == "WaaSMedicSvc" ? 3 : 2;
                k.SetValue("Start", def, RegistryValueKind.DWord);
            }
            try { Run("sc.exe", "start wuauserv"); } catch { }
            AppLog.Write("Windows Update mode: on");
        }
        catch (Exception ex) { AppLog.Write("WU restore: " + ex.Message); }
    }

    private static void DeleteValue(string path, string name)
    {
        try { using var k = Registry.LocalMachine.OpenSubKey(path, true); k?.DeleteValue(name, false); } catch { }
    }

    // ------------------------------------------------------------ process helpers

    public static void RestartExplorer()
    {
        try
        {
            foreach (var p in Process.GetProcessesByName("explorer")) { try { p.Kill(); } catch { } }
            Thread.Sleep(400);
            Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });
        }
        catch (Exception ex) { AppLog.Write("Explorer restart: " + ex.Message); }
    }

    private static string Run(string file, string args)
    {
        try
        {
            var psi = new ProcessStartInfo(file, args) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            using var p = Process.Start(psi);
            if (p == null) return "";
            var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit(15000);
            return output;
        }
        catch (Exception ex) { AppLog.Write($"Run {file} {args}: {ex.Message}"); return ""; }
    }

    private static void SaveState(OptimizeState state)
    {
        try
        {
            Directory.CreateDirectory(StateDir);
            File.WriteAllText(StateFile, JsonSerializer.Serialize(state, Json));
        }
        catch (Exception ex) { AppLog.Write("SaveState: " + ex.Message); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);
}
