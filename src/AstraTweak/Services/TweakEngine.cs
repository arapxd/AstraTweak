using System.Diagnostics;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace AstraTweak.Services;

public enum TweakStatus { Ok, Skipped, Failed }

public readonly record struct TweakResult(bool Ok, string Message, TweakStatus Status)
{
    public TweakResult(bool ok, string message) : this(ok, message, ok ? TweakStatus.Ok : TweakStatus.Failed) { }
    public bool Skipped => Status == TweakStatus.Skipped;
}

/// <summary>Applies/reverts named tweaks. Each action is best-effort and reports errors instead of throwing.</summary>
public static class TweakEngine
{
    public static bool IsWindows11 => Environment.OSVersion.Version.Build >= 22000;
    private static readonly object TimerLock = new();
    private static IntPtr _timerHandle;
    private static bool _timerActive;

    public static TweakResult Apply(string id, bool enable)
    {
        try
        {
            // OS guards: avoid applying Windows 11-only tweaks on Windows 10.
            var win11 = IsWindows11;
            if (!win11 && id is "classic-context-menu" or "disable-widgets" or "disable-chat" or "copilot-disable"
                or "recall-off" or "start-recommendations" or "win11-windowed-games")
                return new TweakResult(true, "Bu ayar bu Windows sürümünde desteklenmiyor, atlandı.", TweakStatus.Skipped);
            return id switch
            {
                // ---- Game / existing ----
                "game-mode" => RegDword(@"HKCU\Software\Microsoft\GameBar", "AutoGameModeEnabled", enable ? 1 : 0),
                "gpu-sched" => RegDword(@"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", enable ? 2 : 1),
                "fullscreen-opt" => Chain(
                    RegDword(@"HKCU\System\GameConfigStore", "GameDVR_FSEBehaviorMode", enable ? 2 : 0),
                    RegDword(@"HKCU\System\GameConfigStore", "GameDVR_Enabled", enable ? 0 : 1),
                    RegDword(@"HKCU\System\GameConfigStore", "GameDVR_HonorUserFSEBehaviorMode", enable ? 1 : 0)),
                "game-bar" => Chain(
                    RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", enable ? 0 : 1),
                    RegDword(@"HKCU\System\GameConfigStore", "GameDVR_Enabled", enable ? 0 : 1)),
                "low-latency" => Chain(
                    RegString(@"HKCU\Control Panel\Mouse", "MouseSpeed", enable ? "0" : "1"),
                    RegDword(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "NetworkThrottlingIndex", enable ? unchecked((int)0xFFFFFFFF) : 10)),
                "timer-05" => SetTimerResolution(enable, 5000), // 0.5ms in 100-ns units
                "msi-mode" => Ok("MSI modu donanıma özgü olduğu için bu sürümde yalnızca bilgi amaçlıdır; otomatik uygulanmadı."),
                "core-park" => Run("powercfg", enable
                    ? "/setacvalueindex scheme_current sub_processor CPMINCORES 100"
                    : "/setacvalueindex scheme_current sub_processor CPMINCORES 5",
                    also: "/setactive scheme_current"),

                // ---- System / existing ----
                "power-plan" => PowerPlan(enable),
                "memory-mgmt" => Chain(
                    RegDword(@"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "DisablePagingExecutive", enable ? 1 : 0),
                    RegDword(@"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "LargeSystemCache", enable ? 0 : 1)),
                "background-svc" => Chain(
                    ServiceStart("DiagTrack", enable ? "Disabled" : "Automatic"),
                    ServiceStart("dmwappushservice", enable ? "Disabled" : "Manual")),
                "visual-fx" => Chain(
                    RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", enable ? 2 : 0),
                    RegString(@"HKCU\Control Panel\Desktop\WindowMetrics", "MinAnimate", enable ? "0" : "1"),
                    RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations", enable ? 0 : 1)),
                "menu-delay" => RegString(@"HKCU\Control Panel\Desktop", "MenuShowDelay", enable ? "0" : "400"),
                "startup-delay" => enable
                    ? Chain(
                        RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec", 0),
                        RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "WaitForIdleState", 0))
                    : Chain(
                        RegDeleteValue(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec"),
                        RegDeleteValue(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "WaitForIdleState")),
                "sysmain" => Chain(
                    ServiceStart("SysMain", enable ? "Disabled" : "Automatic"),
                    ServiceStart("WSearch", enable ? "Disabled" : "DelayedAuto")),

                // ---- Network / existing ----
                "dns-cache" => Run("ipconfig", "/flushdns"),
                "net-throttle" => Chain(
                    RegDword(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "NetworkThrottlingIndex", enable ? unchecked((int)0xFFFFFFFF) : 10),
                    RegDword(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "SystemResponsiveness", enable ? 0 : 20)),
                "nagle" => Nagle(enable),
                "qos" => Chain(
                    RegDword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\Psched", "NonBestEffortLimit", enable ? 0 : 80),
                    RegDword(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "Priority", enable ? 6 : 2),
                    RegDword(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "Scheduling Category", enable ? "High" : "Medium", isString: true)),
                "adapter-power" => AdapterPowerSaving(disable: enable),
                "adapter-buffer" => Ok("Adaptör arabellekleri donanıma özgüdür; bu sürümde otomatik değiştirilmedi."),

                // ---- Extra tweaks (from refs, mapped safely) ----
                "hibernate-off" => Run("powercfg", enable ? "/hibernate off" : "/hibernate on"),
                "usb-power" => Run("powercfg", enable
                    ? "/setacvalueindex scheme_current 2a737441-1930-4402-8d77-b2bebba308a3 48e6b7a6-50f5-4782-a5d4-53bb8f07e226 0"
                    : "/setacvalueindex scheme_current 2a737441-1930-4402-8d77-b2bebba308a3 48e6b7a6-50f5-4782-a5d4-53bb8f07e226 1",
                    also: "/setactive scheme_current"),
                "sticky-keys" => Chain(
                    RegString(@"HKCU\Control Panel\Accessibility\StickyKeys", "Flags", enable ? "506" : "510"),
                    RegString(@"HKCU\Control Panel\Accessibility\Keyboard Response", "Flags", enable ? "122" : "126"),
                    RegString(@"HKCU\Control Panel\Accessibility\ToggleKeys", "Flags", enable ? "58" : "62")),
                "mouse-accel" => Chain(
                    RegString(@"HKCU\Control Panel\Mouse", "MouseSpeed", enable ? "0" : "1"),
                    RegString(@"HKCU\Control Panel\Mouse", "MouseThreshold1", enable ? "0" : "6"),
                    RegString(@"HKCU\Control Panel\Mouse", "MouseThreshold2", enable ? "0" : "10")),
                "telemetry" => Chain(
                    RegDword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", enable ? 0 : 1),
                    ServiceStart("DiagTrack", enable ? "Disabled" : "Automatic")),
                "clipboard-sync" => RegDword(@"HKCU\Software\Microsoft\Clipboard", "EnableClipboardHistory", enable ? 0 : 1),
                "activity-history" => Chain(
                    RegDword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities", enable ? 0 : 1),
                    RegDword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\System", "UploadUserActivities", enable ? 0 : 1)),
                "background-apps" => RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", enable ? 1 : 0),
                "delivery-opt" => RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\DeliveryOptimization", "SystemSettingsDownloadMode", enable ? 0 : 1),
                "location" => RegDword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\LocationAndSensors", "DisableLocation", enable ? 1 : 0),
                "nvidia-preference" => Run("powercfg", enable
                    ? "/setacvalueindex scheme_current sub_processor PERFBOOSTMODE 2"
                    : "/setacvalueindex scheme_current sub_processor PERFBOOSTMODE 0",
                    also: "/setactive scheme_current"),

                // ---- Extra (from refs, mapped safely) ----
                "windows-update" => Chain(
                    ServiceStart("UsoSvc", enable ? "Manual" : "Automatic"),
                    ServiceStart("WaaSMedicSvc", enable ? "Manual" : "Automatic"),
                    ServiceStart("DoSvc", enable ? "Manual" : "Automatic")),
                "feedback-tasks" => Chain(
                    TaskSet("\\Microsoft\\Windows\\Customer Experience Improvement Program\\Consolidator", !enable),
                    TaskSet("\\Microsoft\\Windows\\Application Experience\\ProgramDataUpdater", !enable)),
                "cloud-sync" => RegDword(@"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\SettingSync", "SyncPolicy", enable ? 5 : 1),
                "search-cloud" => Chain(
                    RegDword(@"HKCU\SOFTWARE\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", enable ? 1 : 0),
                    RegDword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\Windows Search", "AllowCloudSearch", enable ? 0 : 1)),
                "silent-apps" => RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SilentInstalledAppsEnabled", enable ? 0 : 1),
                "sqm-ceip" => Chain(
                    RegDword(@"HKLM\SOFTWARE\Policies\Microsoft\SQMClient\Windows", "CEIPEnable", enable ? 0 : 1),
                    TaskSet("\\Microsoft\\Windows\\Customer Experience Improvement Program\\Consolidator", !enable)),
                "show-file-ext" => RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt", enable ? 0 : 1),
                "ps7-telemetry" => Chain(
                    SetEnv("POWERSHELL_TELEMETRY_OPTOUT", enable ? "1" : null),
                    SetEnv("DOTNET_CLI_TELEMETRY_OPTOUT", enable ? "1" : null)),
                // ---- Risky/advanced (user requested) ----
                "disable-defender-rt" => Run("powershell", "-NoProfile -ExecutionPolicy Bypass -Command \"try{ Set-MpPreference -DisableRealtimeMonitoring " + (enable ? "$true" : "$false") + " -ErrorAction Stop; 'ok'} catch { $_.Exception.Message }\""),
                "disable-uac" => RegDword(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA", enable ? 0 : 1),
                "disable-memory-integrity" => RegDword(@"HKLM\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", enable ? 0 : 1),
                "disable-core-isolation" => RegDword(@"HKLM\SYSTEM\CurrentControlSet\Control\DeviceGuard", "EnableVirtualizationBasedSecurity", enable ? 0 : 1),
                "disable-mitigations" => Run("bcdedit", enable ? "/set {current} mitigations off" : "/deletevalue {current} mitigations"),
                "disable-mpo" => RegDword(@"HKLM\SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode", enable ? 5 : 0),
                "disable-tdr" => Run("reg", "add \"HKLM\\SYSTEM\\CurrentControlSet\\Control\\GraphicsDrivers\" /v TdrLevel /t REG_DWORD /d " + (enable ? "0" : "2") + " /f"),
                "msi-mode-gpu" => SetGpuMsiMode(enable),

                // ---- Win11 + privacy + power additions ----
                "recall-off" => Chain(
                    RegDword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", enable ? 1 : 0),
                    RegDword(@"HKCU\Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", enable ? 1 : 0)),
                "start-recommendations" => Chain(
                    RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_IrisRecommendations", enable ? 0 : 1),
                    RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_AccountNotifications", enable ? 0 : 1)),
                "win11-windowed-games" => Chain(
                    RegDword(@"HKLM\SOFTWARE\Microsoft\DirectX", "SwapEffectUpgradeEnable", enable ? 1 : 0),
                    RegDword(@"HKLM\SOFTWARE\Microsoft\DirectX", "FlipQueueSize", enable ? 1 : 0)),
                "input-personalization-off" => Chain(
                    RegDword(@"HKCU\Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", enable ? 1 : 0),
                    RegDword(@"HKCU\Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", enable ? 1 : 0),
                    RegDword(@"HKCU\Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", enable ? 0 : 5),
                    RegDword(@"HKCU\Software\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy", "HasAccepted", enable ? 0 : 1),
                    RegDword(@"HKCU\Software\Microsoft\Personalization\Settings", "AcceptedPrivacyPolicy", enable ? 0 : 1),
                    RegDword(@"HKLM\SOFTWARE\Policies\Microsoft\InputPersonalization", "AllowInputPersonalization", enable ? 0 : 1)),
                "wifi-power" => Run("powercfg", enable
                    ? "/setacvalueindex scheme_current 19cbb8fa-5279-450e-9fac-8a3d5fedd0c1 12bbebe6-58d6-4636-95bb-3217ef867c1a 0"
                    : "/setacvalueindex scheme_current 19cbb8fa-5279-450e-9fac-8a3d5fedd0c1 12bbebe6-58d6-4636-95bb-3217ef867c1a 3",
                    also: "/setactive scheme_current"),
                "ahci-lpm" => Run("powercfg", enable
                    ? "/setacvalueindex scheme_current 0012ee47-9041-4b5d-9b77-535fba8b1442 dab60367-53fe-4fbc-825e-521d069d2456 0"
                    : "/setacvalueindex scheme_current 0012ee47-9041-4b5d-9b77-535fba8b1442 dab60367-53fe-4fbc-825e-521d069d2456 2",
                    also: "/setactive scheme_current"),
                "pcie-power" => Run("powercfg", enable
                    ? "/setacvalueindex scheme_current 501a4d13-42af-4429-9fd1-a8218c268e20 ee12f906-d277-404b-b6da-e5fa1a576df5 0"
                    : "/setacvalueindex scheme_current 501a4d13-42af-4429-9fd1-a8218c268e20 ee12f906-d277-404b-b6da-e5fa1a576df5 2",
                    also: "/setactive scheme_current"),
                "no-sleep" => Chain(
                    Run("powercfg", enable ? "/change monitor-timeout-ac 0" : "/change monitor-timeout-ac 10"),
                    Run("powercfg", enable ? "/change standby-timeout-ac 0" : "/change standby-timeout-ac 30")),
                "disk-write-cache" => DiskWriteCache(enable),
                // ---- Added safe tweaks ----
                "disable-last-access" => Run("fsutil", enable ? "behavior set disablelastaccess 1" : "behavior set disablelastaccess 2"),
                "prefetch-off" => Chain(
                    RegDword(@"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters", "EnablePrefetcher", enable ? 0 : 3),
                    RegDword(@"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters", "EnableSuperfetch", enable ? 0 : 3)),
                "power-throttling-off" => RegDword(@"HKLM\SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", enable ? 1 : 0),
                "autoplay-off" => RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers", "DisableAutoplay", enable ? 1 : 0),
                "advertising-id" => RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", enable ? 0 : 1),
                "app-launch-tracking" => RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_TrackProgs", enable ? 0 : 1),
                "recent-docs" => RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_TrackDocs", enable ? 0 : 1),
                "remote-assistance" => RegDword(@"HKLM\SYSTEM\CurrentControlSet\Control\Remote Assistance", "fAllowToGetHelp", enable ? 0 : 1),
                "edge-startup-boost" => Chain(
                    RegDword(@"HKLM\SOFTWARE\Policies\Microsoft\Edge", "StartupBoostEnabled", enable ? 0 : 1),
                    RegDword(@"HKLM\SOFTWARE\Policies\Microsoft\Edge", "BackgroundModeEnabled", enable ? 0 : 1)),
                // ---- Extra safe UI/Privacy tweaks (from screenshots) ----
                "disable-shortcut-suffix" => RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer", "link", enable ? 0 : 1),
                "disable-lock-screen" => RegDword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\Personalization", "NoLockScreen", enable ? 1 : 0),
                "disable-action-center" => RegDword(@"HKCU\Software\Policies\Microsoft\Windows\Explorer", "DisableNotificationCenter", enable ? 1 : 0),
                "disable-transparency" => RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", enable ? 0 : 1),
                "show-all-tray-icons" => RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer", "EnableAutoTray", enable ? 0 : 1),
                "disable-shake" => RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "DisallowShaking", enable ? 1 : 0),
                "disable-snap-assist" => RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "SnapAssist", enable ? 0 : 1),
                "disable-widgets" => RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarDa", enable ? 0 : 1),
                "disable-chat" => RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarMn", enable ? 0 : 1),
                "disable-storage-sense" => RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy", "01", enable ? 0 : 1),
                "verbose-logon" => RegDword(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "VerboseStatus", enable ? 1 : 0),
                "compact-explorer" => RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "UseCompactMode", enable ? 1 : 0),
                "wallpaper-quality" => RegDword(@"HKCU\Control Panel\Desktop", "JPEGImportQuality", enable ? 100 : 85),

                // ---- Optimizer-inspired safe tweaks ----
                "disable-cortana" => RegDword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\Windows Search", "AllowCortana", enable ? 0 : 1),
                "disable-smart-screen" => Chain(
                    RegDword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\System", "EnableSmartScreen", enable ? 0 : 1),
                    RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\AppHost", "EnableWebContentEvaluation", enable ? 0 : 1)),
                "disable-ink" => RegDword(@"HKLM\SOFTWARE\Policies\Microsoft\WindowsInkWorkspace", "AllowWindowsInkWorkspace", enable ? 0 : 1),
                "disable-spell" => Chain(
                    RegDword(@"HKCU\Software\Microsoft\TabletTip\1.7", "EnableSpellchecking", enable ? 0 : 1),
                    RegDword(@"HKCU\Software\Microsoft\TabletTip\1.7", "EnableAutocorrection", enable ? 0 : 1),
                    RegDword(@"HKCU\Software\Microsoft\TabletTip\1.7", "EnableTextPrediction", enable ? 0 : 1)),
                "disable-start-ads" => Chain(
                    RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SystemPaneSuggestionsEnabled", enable ? 0 : 1),
                    RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SubscribedContent-338388Enabled", enable ? 0 : 1),
                    RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowSyncProviderNotifications", enable ? 0 : 1)),
                "disable-error-reporting" => ServiceStart("WerSvc", enable ? "Disabled" : "Manual"),
                "disable-compat-assistant" => ServiceStart("PcaSvc", enable ? "Disabled" : "Automatic"),
                "disable-sensor-services" => Chain(
                    ServiceStart("SensrSvc", enable ? "Disabled" : "Manual"),
                    ServiceStart("SensorService", enable ? "Disabled" : "Manual")),
                // ---- CTT-style safe tweaks ----
                "consumer-features" => RegDword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableWindowsConsumerFeatures", enable ? 1 : 0),
                "windows-tips" => Chain(
                    RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SubscribedContent-338389Enabled", enable ? 0 : 1),
                    RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SubscribedContent-310093Enabled", enable ? 0 : 1),
                    RegDword(@"HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SoftLandingEnabled", enable ? 0 : 1)),
                "copilot-disable" => Chain(
                    RegDword(@"HKCU\Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", enable ? 1 : 0),
                    RegDword(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", enable ? 1 : 0)),
                "classic-context-menu" => ClassicContextMenu(enable),
                "fast-startup-off" => RegDword(@"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", enable ? 0 : 1),

                _ => Ok(Loc.T("Bu ayar bu sürümde uygulanmıyor."))
            };
        }
        catch (Exception ex)
        {
            return Fail(ex.Message);
        }
    }

    // ---------------------------------------------------------------- repair/reset helpers (used by Fix page)

    /// <summary>Restores Windows defaults for tweaks whose original values are not stored in registry (CPU priority, timer, FSE, mouse, etc.).</summary>
    public static TweakResult ResetSystemDefaults()
    {
        try
        {
            var r1 = Apply("fullscreen-opt", false);
            var r2 = Apply("gpu-sched", false);
            var r3 = Apply("core-park", false);
            Apply("nvidia-preference", false);
            Apply("usb-power", false);
            Apply("mouse-accel", false);
            Apply("sticky-keys", false);
            Run("bcdedit", "/deletevalue useplatformclock");
            // delete overridden CPU priority so Windows default (balanced) applies
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\PriorityControl", writable: true);
                k?.DeleteValue("Win32PrioritySeparation", false);
            }
            catch { }
            return Ok(r1.Ok && r2.Ok && r3.Ok ? "Sistem varsayılanları geri yüklendi." : "Bazı varsayılanlar geri yüklenemedi.");
        }
        catch (Exception ex) { return Fail(ex.Message); }
    }

    public static TweakResult ResetPowerDefaults()
    {
        try
        {
            var a = Run("powercfg", "/setactive scheme_balanced");
            Apply("hibernate-off", false);
            Apply("usb-power", false);
            Apply("core-park", false);
            Apply("nvidia-preference", false);
            return Ok(a.Ok ? "Dengeli güç planı etkinleştirildi; hazırda bekletme geri açıldı." : "Güç planı değiştirilemedi.");
        }
        catch (Exception ex) { return Fail(ex.Message); }
    }

    public static TweakResult ResetGpuDefaults()
    {
        try
        {
            Apply("gpu-sched", false);
            Apply("fullscreen-opt", false);
            Apply("disable-mpo", false);
            Apply("disable-tdr", false);
            Apply("msi-mode-gpu", false);
            return Ok("GPU/ekran ayarları varsayılana döndürüldü. Yeniden başlatma gerekebilir.");
        }
        catch (Exception ex) { return Fail(ex.Message); }
    }

    public static TweakResult ResetInputDefaults()
    {
        try
        {
            Apply("mouse-accel", false);
            Apply("sticky-keys", false);
            Apply("usb-power", false);
            return Ok("Fare ivmesi, yapışkan tuşlar ve USB güç ayarı varsayılana döndürüldü.");
        }
        catch (Exception ex) { return Fail(ex.Message); }
    }

    public static TweakResult ResetNetworkTweaks()
    {
        try
        {
            Apply("net-throttle", false);
            Apply("nagle", false);
            Apply("qos", false);
            Apply("adapter-power", false);
            Run("netsh", "int tcp set global autotuninglevel=normal");
            Run("netsh", "int tcp set global ecncapability=default");
            Run("netsh", "int tcp set global rss=enabled");
            Run("ipconfig", "/flushdns");
            return Ok("Ağ tweak'leri varsayılana döndürüldü ve DNS önbelleği temizlendi.");
        }
        catch (Exception ex) { return Fail(ex.Message); }
    }

    public static TweakResult ResetSecurityDefaults()
    {
        try
        {
            Apply("disable-defender-rt", false);
            Apply("disable-uac", false);
            Apply("disable-memory-integrity", false);
            Apply("disable-core-isolation", false);
            Apply("disable-mitigations", false);
            Apply("disable-smart-screen", false);
            Apply("disable-error-reporting", false);
            return Ok("Güvenlik ayarları (Defender, UAC, VBS/HVCI, SmartScreen) geri açıldı. Yeniden başlatma gerekebilir.");
        }
        catch (Exception ex) { return Fail(ex.Message); }
    }

    private static TweakResult DiskWriteCache(bool enable)
    {
        try
        {
            var script = enable
                ? "Get-Disk | Where-Object { $_.BusType -ne 'File Backed Virtual' } | ForEach-Object { try { Set-Disk -Number $_.Number -IsWriteCacheEnabled $true -ErrorAction Stop } catch {} }"
                : "Get-Disk | Where-Object { $_.BusType -ne 'File Backed Virtual' } | ForEach-Object { try { Set-Disk -Number $_.Number -IsWriteCacheEnabled $false -ErrorAction Stop } catch {} }";
            var psi = new ProcessStartInfo("powershell", "-NoProfile -ExecutionPolicy Bypass -Command \"" + script + "\"")
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            if (p == null) return Fail("PowerShell başlatılamadı.");
            var err = p.StandardError.ReadToEnd();
            p.WaitForExit(20000);
            return p.ExitCode == 0
                ? Ok(enable ? "Disk yazma önbelleği açıldı." : "Disk yazma önbelleği kapatıldı.")
                : Fail(string.IsNullOrWhiteSpace(err) ? "Disk yazma önbelleği değiştirilemedi (donanıma bağlı)." : err.Trim());
        }
        catch (Exception ex) { return Fail(ex.Message); }
    }

    /// <summary>Best-effort read of whether a registry tweak is currently applied. Returns "unknown" for command-based or OS-guarded ids.</summary>
    public static string Probe(string id)
    {
        try
        {
            var win11 = IsWindows11;
            if (!win11 && id is "classic-context-menu" or "disable-widgets" or "disable-chat" or "copilot-disable"
                or "recall-off" or "start-recommendations" or "win11-windowed-games")
                return "unknown";

            (string path, string name, int on)[]? checks = id switch
            {
                "game-mode" => [(@"HKCU\Software\Microsoft\GameBar", "AutoGameModeEnabled", 1)],
                "gpu-sched" => [(@"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2)],
                "fullscreen-opt" => [(@"HKCU\System\GameConfigStore", "GameDVR_FSEBehaviorMode", 2)],
                "visual-fx" => [(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 2)],
                "menu-delay" => [(@"HKCU\Control Panel\Desktop", "MenuShowDelay", 0)],
                "transparency" => [],
                "disable-transparency" => [(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0)],
                "usb-power" => [],
                "mouse-accel" => [(@"HKCU\Control Panel\Mouse", "MouseSpeed", 0)],
                "net-throttle" => [(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "SystemResponsiveness", 0)],
                "qos" => [(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "Priority", 6)],
                "telemetry" => [(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0)],
                "background-apps" => [(@"HKCU\Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1)],
                "location" => [(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\LocationAndSensors", "DisableLocation", 1)],
                "show-file-ext" => [(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt", 0)],
                "consumer-features" => [(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableWindowsConsumerFeatures", 1)],
                "classic-context-menu" => [],
                "fast-startup-off" => [(@"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 0)],
                "hibernate-off" => [],
                "recall-off" => [(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1)],
                "start-recommendations" => [(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_IrisRecommendations", 0)],
                "win11-windowed-games" => [(@"HKLM\SOFTWARE\Microsoft\DirectX", "SwapEffectUpgradeEnable", 1)],
                "input-personalization-off" => [(@"HKCU\Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", 1)],
                "advertising-id" => [(@"HKCU\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0)],
                "autoplay-off" => [(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers", "DisableAutoplay", 1)],
                "remote-assistance" => [(@"HKLM\SYSTEM\CurrentControlSet\Control\Remote Assistance", "fAllowToGetHelp", 0)],
                "edge-startup-boost" => [(@"HKLM\SOFTWARE\Policies\Microsoft\Edge", "StartupBoostEnabled", 0)],
                "disable-widgets" => [(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarDa", 0)],
                "disable-chat" => [(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarMn", 0)],
                "copilot-disable" => [(@"HKCU\Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1)],
                _ => null
            };
            if (checks == null) return "unknown";
            if (checks.Length == 0) return "unknown";
            foreach (var (path, name, on) in checks)
            {
                using var key = Registry.CurrentUser.OpenSubKey(path) ?? Registry.LocalMachine.OpenSubKey(path);
                if (key == null) return "not";
                var v = key.GetValue(name);
                int val = v switch { int i => i, string s when int.TryParse(s, out var n) => n, _ => int.MinValue };
                if (val != on) return "not";
            }
            return "applied";
        }
        catch { return "unknown"; }
    }

    // ---------------------------------------------------------------- primitives

    
    private static TweakResult ClassicContextMenu(bool enable)
    {
        const string path = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32";
        if (enable)
        {
            using var key = Registry.CurrentUser.CreateSubKey(path, true) ?? throw new InvalidOperationException("Registry key açılamadı.");
            key.SetValue("", "", RegistryValueKind.String);
            return Ok();
        }
        else
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}", false); } catch { }
            return Ok();
        }
    }private static TweakResult RegDword(string fullPath, string name, int value)
    {
        var (hive, path) = Split(fullPath);
        using var key = hive.CreateSubKey(path, writable: true)
                        ?? throw new InvalidOperationException("Registry key açılamadı.");
        key.SetValue(name, value, RegistryValueKind.DWord);
        return Ok();
    }

    private static TweakResult RegDword(string fullPath, string name, string value, bool isString)
    {
        var (hive, path) = Split(fullPath);
        using var key = hive.CreateSubKey(path, writable: true)
                        ?? throw new InvalidOperationException("Registry key açılamadı.");
        key.SetValue(name, value, RegistryValueKind.String);
        return Ok();
    }


    private static TweakResult RegDeleteValue(string fullPath, string name)
    {
        try
        {
            var (hive, path) = Split(fullPath);
            using var key = hive.OpenSubKey(path, writable: true);
            key?.DeleteValue(name, false);
            return Ok();
        }
        catch (Exception ex) { return Fail(ex.Message); }
    }
    private static TweakResult RegString(string fullPath, string name, string value)
    {
        var (hive, path) = Split(fullPath);
        using var key = hive.CreateSubKey(path, writable: true)
                        ?? throw new InvalidOperationException("Registry key açılamadı.");
        key.SetValue(name, value, RegistryValueKind.String);
        return Ok();
    }

    private static TweakResult ServiceStart(string service, string mode)
    {
        // uses sc.exe to avoid ServiceController limitations on some systems
        var start = mode switch
        {
            "Disabled" => "disabled",
            "Manual" => "demand",
            "Automatic" => "auto",
            "DelayedAuto" => "delayed-auto",
            _ => "demand"
        };
        var r = Exec("sc.exe", $"config \"{service}\" start= {start}");
        if (mode == "Disabled") Exec("sc.exe", $"stop \"{service}\"");
        return r.exitCode == 0 || r.output.Contains("1060") || r.output.Contains("specified service")
            ? Ok()
            : Fail(r.output.Length > 0 ? r.output : "Servis yapılandırılamadı.");
    }

    private static TweakResult Run(string file, string args, string? also = null)
    {
        var r = Exec(file, args);
        if (also != null) Exec(file, also.Trim());
        if (r.exitCode == 0) return Ok();
        return Fail(r.output.Length > 0 ? r.output : Loc.T("Komut başarısız."));
    }

    private static TweakResult TaskSet(string taskPath, bool enable)
    {
        var r = Exec("schtasks", $"/Change /TN \"{taskPath}\" /{(enable ? "ENABLE" : "DISABLE")}");
        // task may not exist on this Windows edition
        return Ok();
    }

    private static TweakResult SetEnv(string name, string? value)
    {
        try
        {
            Environment.SetEnvironmentVariable(name, value, EnvironmentVariableTarget.User);
            return Ok();
        }
        catch (Exception ex) { return Fail(ex.Message); }
    }

    private static TweakResult PowerPlan(bool enable)
    {
        // "Astra Performance" mirrors the active plan's settings (created once, reused after that)
        if (enable)
            return EnsurePowerPlan("Astra Performance")
                ? Ok()
                : Fail(Loc.T("Güç planı oluşturulamadı."));

        // Off: leave the current plan untouched; Astra Performance stays active.
        return Ok();
    }

    private static TweakResult Nagle(bool disable)
    {
        const string tcp = @"HKLM\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";
        var (hive, path) = Split(tcp);
        int count = 0;
        using var root = hive.OpenSubKey(path);
        if (root is null) return Ok();
        foreach (var sub in root.GetSubKeyNames())
        {
            try
            {
                using var k = root.OpenSubKey(sub, writable: true);
                if (k is null) continue;
                if (disable)
                {
                    k.SetValue("TcpAckFrequency", 1, RegistryValueKind.DWord);
                    k.SetValue("TCPNoDelay", 1, RegistryValueKind.DWord);
                }
                else
                {
                    k.DeleteValue("TcpAckFrequency", false);
                    k.DeleteValue("TCPNoDelay", false);
                }
                count++;
            }
            catch { }
        }
        return Ok(count > 0 ? null : "Ağ arayüzü bulunamadı.");
    }

    private static TweakResult AdapterPowerSaving(bool disable)
    {
        // Disable "Allow the computer to turn off this device to save power" via PnPCapabilities.
        const string basePath = @"HKLM\SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";
        var (hive, path) = Split(basePath);
        using var root = hive.OpenSubKey(path);
        if (root is null) return Ok();
        foreach (var sub in root.GetSubKeyNames())
        {
            if (sub.Length != 4) continue;
            try
            {
                using var k = root.OpenSubKey(sub, writable: true);
                if (k is null) continue;
                // only touch real adapters (have DriverDesc)
                if (k.GetValue("DriverDesc") is not string) continue;
                if (disable) k.SetValue("PnPCapabilities", 24, RegistryValueKind.DWord); // 0x18
                else k.DeleteValue("PnPCapabilities", false);
            }
            catch { }
        }
        return Ok();
    }

    // ---------------------------------------------------------------- timer resolution

    public static TweakResult SetTimerResolution(bool enable, int period100Ns = 5000)
    {
        lock (TimerLock)
        {
            if (!enable)
            {
                if (_timerHandle != IntPtr.Zero)
                {
                    NtSetTimerResolution(0, false, out _);
                    _timerHandle = IntPtr.Zero;
                }
                _timerActive = false;
                return Ok();
            }

            var status = NtSetTimerResolution((uint)period100Ns, true, out var actual);
            _timerActive = status == 0;
            return status == 0 ? Ok() : Fail("Timer resolution ayarlanamadı");
        }
    }

    public static bool TimerActive { get { lock (TimerLock) return _timerActive; } }

    public static bool GetThrottlingDisabled()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile");
            var v = key?.GetValue("NetworkThrottlingIndex");
            return v is int i && unchecked((uint)i) == 0xFFFFFFFF;
        }
        catch { return false; }
    }

    public static bool GetNagleEnabledLowLatency()
    {
        try
        {
            const string path = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";
            using var root = Registry.LocalMachine.OpenSubKey(path);
            if (root is null) return false;
            foreach (var name in root.GetSubKeyNames())
            {
                using var k = root.OpenSubKey(name);
                if (k is null) continue;
                var a = k.GetValue("TcpAckFrequency");
                var n = k.GetValue("TCPNoDelay");
                if (a is int ai && ai == 1 && n is int ni && ni == 1) return true;
            }
            return false;
        }
        catch { return false; }
    }

        [DllImport("ntdll.dll")]
    private static extern int NtSetTimerResolution(uint desiredResolution, bool setResolution, out uint currentResolution);

    // ---------------------------------------------------------------- helpers

    private static (RegistryKey hive, string path) Split(string fullPath)
    {        var idx = fullPath.IndexOf('\\');
        var hiveName = idx >= 0 ? fullPath[..idx] : fullPath;
        var path = idx >= 0 ? fullPath[(idx + 1)..] : "";
        RegistryKey hive = hiveName.ToUpperInvariant() switch
        {
            "HKLM" or "HKEY_LOCAL_MACHINE" => Registry.LocalMachine,
            "HKCU" or "HKEY_CURRENT_USER" => Registry.CurrentUser,
            "HKCR" or "HKEY_CLASSES_ROOT" => Registry.ClassesRoot,
            "HKU" or "HKEY_USERS" => Registry.Users,
            _ => throw new ArgumentException("Unknown hive: " + hiveName)
        };
        return (hive, path);
    }

    private static (int exitCode, string output) Exec(string file, string args)
    {
        try
        {
            var psi = new ProcessStartInfo(file, args)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using var p = Process.Start(psi);
            if (p is null) return (-1, "başlatılamadı");
            var output = p.StandardOutput.ReadToEnd();
            var err = p.StandardError.ReadToEnd();
            p.WaitForExit(15000);
            var text = (output + " " + err).Trim();
            return (p.ExitCode, text.Length > 300 ? text[..300] : text);
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }

    private static TweakResult Chain(params TweakResult[] results)
    {
        var bad = results.Where(r => !r.Ok).ToList();
        if (bad.Count == 0) return Ok();
        return Fail(string.Join(" | ", bad.Select(b => b.Message).Distinct()));
    }

    private static TweakResult Ok(string? msg = null) => new(true, msg ?? Loc.T("Uygulandı"));
    private static TweakResult Fail(string msg) => new(false, msg);

    // ---------------- smoothness pack ----------------

    private static readonly System.Text.RegularExpressions.Regex GuidRx =
        new("[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Fullscreen optimizations off (per user), "Astra Performance" plan cloned from the active one, Win32PrioritySeparation 0x26, TSC+LAPIC timer.</summary>
    public static TweakResult ApplySmoothnessPack()
    {
        try
        {
            RegDword(@"HKCU:\System\GameConfigStore", "GameDVR_FSEBehaviorMode", 2);
            RegDword(@"HKCU:\System\GameConfigStore", "GameDVR_HonorUserFSEBehaviorMode", 1);
            RegDword(@"HKCU:\System\GameConfigStore", "GameDVR_EFSEFeatureFlags", 0);
            RegDword(@"HKCU:\System\GameConfigStore", "GameDVR_DXGIHonorFSEWindowsCompatible", 1);
            RegDword(@"HKLM:\SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", 0x26);

            var plan = EnsurePowerPlan("Astra Performance");
            var tsc = ApplyTscTimer();
            return Ok(Loc.F("Tam ekran iyileştirmeleri kapalı · Öncelik 0x26 · Güç planı: {0} · Zamanlayıcı: {1}",
                plan ? "Astra Performance" : Loc.T("değişmedi"), Loc.T(tsc)));
        }
        catch (Exception ex) { return Fail(ex.Message); }
    }

    /// <summary>Best combo per Technopat guide: TSC+LAPIC = no forced platform clock (HPET) in BCD. BIOS HPET must be off too.</summary>
    private static string ApplyTscTimer()
    {
        var q = Exec("bcdedit", "/enum {current}");
        if (q.exitCode != 0) return "durum okunamadı";
        if (!q.output.Contains("useplatformclock", StringComparison.OrdinalIgnoreCase)) return "zaten TSC (BIOS'ta HPET kapalı olmalı)";

        Exec("bcdedit", "/deletevalue useplatformclock");
        return "TSC'ye geçildi (yeniden başlat)";
    }

    /// <summary>Activates the named plan; if missing, duplicates the active plan (same settings) and renames it.</summary>
    private static bool EnsurePowerPlan(string name)
    {
        var list = Exec("powercfg", "/list");
        var existing = GuidRx.Match(list.output.Split('\n').FirstOrDefault(l => l.Contains(name, StringComparison.OrdinalIgnoreCase)) ?? "");
        if (existing.Success) return Exec("powercfg", $"/setactive {existing.Value}").exitCode == 0;

        var active = GuidRx.Match(Exec("powercfg", "/getactivescheme").output);
        if (!active.Success) return false;
        var dup = GuidRx.Match(Exec("powercfg", $"-duplicatescheme {active.Value}").output);
        if (!dup.Success) return false;
        Exec("powercfg", $"-changename {dup.Value} \"{name}\"");
        return Exec("powercfg", $"/setactive {dup.Value}").exitCode == 0;
    }

    /// <summary>Reads the values optimize writes; returns the localized names of settings that are no longer in place.</summary>
    public static List<string> VerifySmoothness()
    {
        var missing = new List<string>();
        try
        {
            if (!Exec("powercfg", "/getactivescheme").output.Contains("Astra Performance", StringComparison.OrdinalIgnoreCase))
                missing.Add("Astra Performance güç planı");

            using (var k = Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore"))
                if (k?.GetValue("GameDVR_FSEBehaviorMode") is not int fse || fse != 2)
                    missing.Add("Tam ekran iyileştirmeleri");

            using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\PriorityControl"))
                if (k?.GetValue("Win32PrioritySeparation") is not int pri || pri != 0x26)
                    missing.Add("CPU önceliği (0x26)");

            if (Exec("bcdedit", "/enum {current}").output.Contains("useplatformclock", StringComparison.OrdinalIgnoreCase))
                missing.Add("TSC/LAPIC zamanlayıcı");
        }
        catch { }
        return missing;
    }

    public static TweakResult ApplyLicanyGamePack(string? profile = null)
    {
        try
        {
            var asm = typeof(TweakEngine).Assembly;
            var name = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("licany-game-pack.json", StringComparison.OrdinalIgnoreCase));
            if (name == null) return new TweakResult(false, "Oyun paketi bulunamadı.");
            using var stream = asm.GetManifestResourceStream(name);
            if (stream == null) return new TweakResult(false, "Oyun paketi okunamadı.");
            using var doc = System.Text.Json.JsonDocument.Parse(stream);
            var root = doc.RootElement;

            int ok = 0, fail = 0; string? lastErr = null;

            if (root.TryGetProperty("Registry", out var reg))
            {
                var entries = reg.EnumerateArray().ToList();
                // Expand per-NIC TcpAckFrequency/TCPNoDelay exactly like licany
                var extras = new List<(string P,string N,string T, object V)>();
                foreach (var e in entries)
                {
                    var P = e.GetProperty("P").GetString() ?? "";
                    var N = e.GetProperty("N").GetString() ?? "";
                    if (P.Equals(@"HKLM:\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters", StringComparison.OrdinalIgnoreCase)
                        && (N == "TcpAckFrequency" || N == "TCPNoDelay"))
                    {
                        try
                        {
                            using var ifaces = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces");
                            if (ifaces != null)
                            {
                                foreach (var nic in ifaces.GetSubKeyNames())
                                {
                                    using var k = ifaces.OpenSubKey(nic);
                                    if (k == null) continue;
                                    var ip = k.GetValue("DhcpIPAddress") as string;
                                    var ips = k.GetValue("IPAddress") as string[];
                                    bool hasIp = (!string.IsNullOrWhiteSpace(ip) && ip != "0.0.0.0") || (ips != null && ips.Any(x => !string.IsNullOrWhiteSpace(x) && x != "0.0.0.0"));
                                    if (!hasIp) continue;
                                    extras.Add((@"HKLM:\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces" + "\\" + nic, N, e.GetProperty("T").GetString() ?? "DWord", e.GetProperty("V")));
                                }
                            }
                        } catch { }
                    }
                }

                void ApplyOne(string P, string N, string T, System.Text.Json.JsonElement V)
                {
                    try
                    {
                        var (hive, sub) = Hive(P);
                        using var key = hive.CreateSubKey(sub);
                        if (key == null) { fail++; lastErr = "Kayıt anahtarı açılamadı: " + P; return; }
                        if (string.Equals(T, "DWord", StringComparison.OrdinalIgnoreCase))
                        {
                            int val = V.ValueKind == System.Text.Json.JsonValueKind.Number ? V.GetInt32() : int.Parse(V.GetString() ?? "0");
                            key.SetValue(N, val, Microsoft.Win32.RegistryValueKind.DWord);
                        }
                        else
                        {
                            string val = V.ValueKind == System.Text.Json.JsonValueKind.String ? (V.GetString() ?? "") : V.ToString();
                            key.SetValue(N, val, Microsoft.Win32.RegistryValueKind.String);
                        }
                        ok++;
                    }
                    catch (Exception ex) { fail++; lastErr = ex.Message; }
                }

                foreach (var e in entries)
                {
                    var P = e.GetProperty("P").GetString() ?? "";
                    var N = e.GetProperty("N").GetString() ?? "";
                    var T = e.GetProperty("T").GetString() ?? "DWord";
                    ApplyOne(P, N, T, e.GetProperty("V"));
                }
                foreach (var ex in extras)
                {
                    try
                    {
                        var (hive, sub) = Hive(ex.P);
                        using var key = hive.CreateSubKey(sub);
                        if (key == null) { fail++; continue; }
                        if (string.Equals(ex.T, "DWord", StringComparison.OrdinalIgnoreCase))
                        {
                            var ve = (System.Text.Json.JsonElement)ex.V;
                            int val = ve.ValueKind == System.Text.Json.JsonValueKind.Number ? ve.GetInt32() : int.Parse(ve.GetString() ?? "0");
                            key.SetValue(ex.N, val, Microsoft.Win32.RegistryValueKind.DWord);
                        }
                        else
                        {
                            var ve = (System.Text.Json.JsonElement)ex.V;
                            string val = ve.ValueKind == System.Text.Json.JsonValueKind.String ? (ve.GetString() ?? "") : ve.ToString();
                            key.SetValue(ex.N, val, Microsoft.Win32.RegistryValueKind.String);
                        }
                        ok++;
                    } catch { fail++; }
                }
            }

            if (root.TryGetProperty("Services", out var svcs))
            {
                foreach (var prop in svcs.EnumerateObject())
                {
                    try
                    {
                        int start = prop.Value.GetInt32();
                        using var key = Microsoft.Win32.Registry.LocalMachine.CreateSubKey(@"SYSTEM\CurrentControlSet\Services\" + prop.Name);
                        key?.SetValue("Start", start, Microsoft.Win32.RegistryValueKind.DWord);
                        ok++;
                    }
                    catch (Exception ex) { fail++; lastErr = ex.Message; }
                }
            }

            // Dynamic parts (same as licany Get-GamePackEntries): shell/visualfx + IRQ/MSI
            // Win11 shell tweaks only on Windows 11 and only when the selected profile allows it.
            var win11Plan = IsWindows11 && (profile is null || profile == "auto" || profile == "win11");
            var extra = ApplyLicanyShellAndIrq(win11Plan);
            ok += extra.ok; fail += extra.fail; if (extra.lastErr != null) lastErr = extra.lastErr;

            return new TweakResult(fail == 0, fail == 0
                ? $"Licany oyun paketi uygulandı ({ok} ayar)."
                : $"Licany oyun paketi uygulandı ({ok} ayar, {fail} hata). {lastErr}");
        }
        catch (Exception ex) { return new TweakResult(false, ex.Message); }
    }



    private static (int ok,int fail,string? lastErr) ApplyLicanyShellAndIrq(bool win11Plan)
    {
        int ok = 0, fail = 0; string? lastErr = null;
        void SetReg(RegistryHive hive, string sub, string name, object value, RegistryValueKind kind)
        {
            try { using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default); using var k = baseKey.CreateSubKey(sub); k?.SetValue(name, value, kind); ok++; }
            catch (Exception ex) { fail++; lastErr = ex.Message; }
        }

        try
        {
            SetReg(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 3, RegistryValueKind.DWord);
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default);
                using var desk = baseKey.OpenSubKey(@"Control Panel\Desktop");
                var mask = desk?.GetValue("UserPreferencesMask") as byte[];
                if (mask != null && mask.Length >= 5)
                {
                    var m = (byte[])mask.Clone();
                    int[] bits = [1,2,3,10,11,13,18,33];
                    foreach (var b in bits)
                    {
                        int i = b / 8;
                        if (i < m.Length) m[i] = (byte)(m[i] & (0xFF ^ (1 << (b % 8))));
                    }
                    SetReg(RegistryHive.CurrentUser, @"Control Panel\Desktop", "UserPreferencesMask", m, RegistryValueKind.Binary);
                }
            } catch (Exception ex) { fail++; lastErr = ex.Message; }

            SetReg(RegistryHive.CurrentUser, @"Control Panel\Desktop", "DragFullWindows", "0", RegistryValueKind.String);
            SetReg(RegistryHive.CurrentUser, @"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0", RegistryValueKind.String);
            SetReg(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations", 0, RegistryValueKind.DWord);
            SetReg(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ListviewAlphaSelect", 0, RegistryValueKind.DWord);
            SetReg(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ListviewShadow", 0, RegistryValueKind.DWord);
            SetReg(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\DWM", "EnableAeroPeek", 0, RegistryValueKind.DWord);
            SetReg(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\DWM", "AlwaysHibernateThumbnails", 0, RegistryValueKind.DWord);

            try
            {
                if (win11Plan)
                {
                    SetReg(RegistryHive.CurrentUser, @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32", "", "", RegistryValueKind.String);
                }
            } catch { }

            try { UpdateVisualFxNow(); } catch { }
        }
        catch (Exception ex) { fail++; lastErr = ex.Message; }

        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Default);
            using var pci = baseKey.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\PCI");
            if (pci != null)
            {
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
                        var im = $@"SYSTEM\CurrentControlSet\Enum\PCI\{dev}\{inst}\Device Parameters\Interrupt Management";
                        SetReg(RegistryHive.LocalMachine, im + @"\MessageSignaledInterruptProperties", "MSISupported", 1, RegistryValueKind.DWord);
                        SetReg(RegistryHive.LocalMachine, im + @"\Affinity Policy", "DevicePriority", 3, RegistryValueKind.DWord);
                    }
                }
            }
        }
        catch (Exception ex) { fail++; lastErr = ex.Message; }

        return (ok, fail, lastErr);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, IntPtr pvParam, uint fWinIni);
    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, int[] pvParam, uint fWinIni);

    private static void UpdateVisualFxNow()
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default);
            using var desk = baseKey.OpenSubKey(@"Control Panel\Desktop");
            var mask = desk?.GetValue("UserPreferencesMask") as byte[];
            if (mask != null)
            {
                int[] bits = [1,2,3,10,11,13,18,33];
                foreach (var b in bits)
                {
                    int i = b / 8;
                    if (i >= mask.Length) continue;
                    bool on = (mask[i] & (1 << (b % 8))) != 0;
                    SystemParametersInfo((uint)(0x1001 + 2 * b), 0, (IntPtr)(on ? 1 : 0), 2);
                }
            }
            var drag = desk?.GetValue("DragFullWindows")?.ToString();
            SystemParametersInfo(0x0025, (uint)(drag != "0" ? 1 : 0), IntPtr.Zero, 2);
            using var wm = baseKey.OpenSubKey(@"Control Panel\Desktop\WindowMetrics");
            var min = wm?.GetValue("MinAnimate")?.ToString();
            SystemParametersInfo(0x0049, 8, new int[] { 8, min != "0" ? 1 : 0 }, 2);
        }
        catch { }
    }
    private static (Microsoft.Win32.RegistryKey hive, string sub) Hive(string path)
    {
        var idx = path.IndexOf((char)92); // backslash
        var prefix = idx > 0 ? path.Substring(0, idx) : path;
        var sub = idx > 0 ? path.Substring(idx + 1) : "";
        if (prefix.Equals("HKCU:", StringComparison.OrdinalIgnoreCase)) return (Microsoft.Win32.Registry.CurrentUser, sub);
        if (prefix.Equals("HKLM:", StringComparison.OrdinalIgnoreCase)) return (Microsoft.Win32.Registry.LocalMachine, sub);
        if (prefix.Equals("HKU:", StringComparison.OrdinalIgnoreCase)) return (Microsoft.Win32.Registry.Users, sub);
        return (Microsoft.Win32.Registry.LocalMachine, path);
    }

    private static TweakResult SetGpuMsiMode(bool enable)
    {
        try
        {
            int changed = 0;
            using var baseKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\PCI");
            if (baseKey == null) return new TweakResult(false, "PCI anahtarı bulunamadı.");
            foreach (var dev in baseKey.GetSubKeyNames())
            {
                using var devKey = baseKey.OpenSubKey(dev);
                if (devKey == null) continue;
                foreach (var inst in devKey.GetSubKeyNames())
                {
                    using var instKey = devKey.OpenSubKey(inst);
                    var cls = instKey?.GetValue("Class") as string;
                    if (!string.Equals(cls, "Display", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(cls, "Net", StringComparison.OrdinalIgnoreCase)) continue;
                    var path = $@"SYSTEM\CurrentControlSet\Enum\PCI\{dev}\{inst}\Device Parameters\Interrupt Management\MessageSignaledInterruptProperties";
                    var r = RegDword("HKLM\\" + path, "MSISupported", enable ? 1 : 0);
                    if (r.Ok) changed++;
                }
            }
            return changed > 0
                ? new TweakResult(true, enable ? $"MSI modu {changed} aygıtta açıldı. Yeniden başlatma gerekebilir." : $"MSI modu {changed} aygıtta kapatıldı.")
                : new TweakResult(false, "Uygun görüntü/ağ aygıtı bulunamadı.");
        }
        catch (Exception ex) { return new TweakResult(false, ex.Message); }
    }


    // ---------------- display refresh rate ----------------

    private const int ENUM_CURRENT_SETTINGS = -1;
    private const int DM_BITSPERPEL = 0x00040000;
    private const int DM_PELSWIDTH = 0x00080000;
    private const int DM_PELSHEIGHT = 0x00100000;
    private const int DM_DISPLAYFREQUENCY = 0x00400000;
    private const uint CDS_UPDATEREGISTRY = 0x00000001;
    private const uint CDS_TEST = 0x00000002;
    private const int DISP_CHANGE_SUCCESSFUL = 0;
    private const int DISPLAY_DEVICE_ATTACHED_TO_DESKTOP = 0x00000001;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion;
        public short dmDriverVersion;
        public short dmSize;
        public short dmDriverExtra;
        public int dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public int dmDisplayOrientation;
        public int dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel;
        public int dmPelsWidth;
        public int dmPelsHeight;
        public int dmDisplayFlags;
        public int dmDisplayFrequency;
        public int dmICMMethod;
        public int dmICMIntent;
        public int dmMediaType;
        public int dmDitherType;
        public int dmReserved1;
        public int dmReserved2;
        public int dmPanningWidth;
        public int dmPanningHeight;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string? device, uint devNum, ref DISPLAY_DEVICE dd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string? deviceName, int modeNum, ref DEVMODE devMode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsEx(string? deviceName, ref DEVMODE devMode, IntPtr hwnd, uint flags, IntPtr lParam);

    /// <summary>Sets each attached display to the highest refresh rate supported at its current resolution.</summary>
    public static (bool ok, string message) SetMaxRefreshRate()
    {
        try
        {
            var changed = new List<string>();
            for (uint i = 0; i < 16; i++)
            {
                var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>(), DeviceName = "", DeviceString = "", DeviceID = "", DeviceKey = "" };
                if (!EnumDisplayDevices(null, i, ref dd, 0)) break;
                if ((dd.StateFlags & DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) == 0) continue;

                var current = new DEVMODE { dmDeviceName = "", dmFormName = "", dmSize = (short)Marshal.SizeOf<DEVMODE>() };
                if (!EnumDisplaySettings(dd.DeviceName, ENUM_CURRENT_SETTINGS, ref current)) continue;

                var best = current;
                for (int m = 0; m < 4096; m++)
                {
                    var dm = new DEVMODE { dmDeviceName = "", dmFormName = "", dmSize = (short)Marshal.SizeOf<DEVMODE>() };
                    if (!EnumDisplaySettings(dd.DeviceName, m, ref dm)) break;
                    if (dm.dmPelsWidth != current.dmPelsWidth || dm.dmPelsHeight != current.dmPelsHeight) continue;
                    if (dm.dmBitsPerPel != current.dmBitsPerPel) continue;
                    if (dm.dmDisplayFrequency <= best.dmDisplayFrequency) continue;
                    best = dm;
                }

                if (best.dmDisplayFrequency <= current.dmDisplayFrequency) continue;

                best.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_BITSPERPEL | DM_DISPLAYFREQUENCY;
                if (ChangeDisplaySettingsEx(dd.DeviceName, ref best, IntPtr.Zero, CDS_TEST, IntPtr.Zero) != DISP_CHANGE_SUCCESSFUL) continue;
                if (ChangeDisplaySettingsEx(dd.DeviceName, ref best, IntPtr.Zero, CDS_UPDATEREGISTRY, IntPtr.Zero) != DISP_CHANGE_SUCCESSFUL) continue;

                changed.Add($"{current.dmDisplayFrequency} → {best.dmDisplayFrequency} Hz");
            }

            return changed.Count > 0
                ? (true, string.Join(", ", changed))
                : (false, "zaten en yüksek");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }
}
