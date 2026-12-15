using System;
using System.Windows;
using System.Windows.Controls;
using AstraTweak.Services;

namespace AstraTweak.Views;

public partial class SettingsPage : UserControl
{
    private readonly MainWindow _shell;
    private bool _init = true;

    public SettingsPage(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;

        var s = App.Current.Settings;
        RbDark.IsChecked = s.Theme == "dark";
        RbLight.IsChecked = s.Theme == "light";
        RbSystem.IsChecked = s.Theme == "system";
        RbTr.IsChecked = s.Language != "en";
        RbEn.IsChecked = s.Language == "en";
        MotionToggle.IsChecked = s.Animations;
        CompactToggle.IsChecked = s.Compact;
        LiveToggle.IsChecked = s.LiveMetrics;

        _init = false;
    }

    public void SyncCompact(bool compact)
    {
        _init = true;
        CompactToggle.IsChecked = compact;
        _init = false;
    }

    public void SyncTheme(string mode)
    {
        _init = true;
        RbDark.IsChecked = mode == "dark";
        RbLight.IsChecked = mode == "light";
        RbSystem.IsChecked = mode == "system";
        _init = false;
    }

    private void OnThemeChanged(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        var mode = ReferenceEquals(sender, RbLight) ? "light" : ReferenceEquals(sender, RbSystem) ? "system" : "dark";
        App.Current.ApplyTheme(mode);
    }

    private void OnLanguageChanged(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        var language = RbEn.IsChecked == true ? "en" : "tr";
        if (language == Loc.Current) return;

        App.Current.Settings.Language = language;
        Loc.SetLanguage(language);
        App.Current.ReloadShell("settings");
    }

    private void OnMotionChanged(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        App.Current.Settings.Animations = MotionToggle.IsChecked == true;
        App.Current.SaveSettings();
        _shell.ApplyMotion();
    }

    private void OnCompactChanged(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        App.Current.Settings.Compact = CompactToggle.IsChecked == true;
        App.Current.SaveSettings();
        _shell.ApplyCompact();
        _shell.ShowToast(Loc.T(App.Current.Settings.Compact ? "Kompakt görünüm açık" : "Kompakt görünüm kapalı"));
    }

    private void OnLiveChanged(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        App.Current.Settings.LiveMetrics = LiveToggle.IsChecked == true;
        App.Current.SaveSettings();
        App.Current.NotifyLiveMetricsChanged();
    }

    private void OnTourClick(object sender, RoutedEventArgs e) => _shell.StartTour();


    private async void OnCopyPowerPlanClick(object sender, RoutedEventArgs e)
    {
        try
        {
            ProfileStatus.Text = Loc.T("Güç planı kopyalanıyor...");
            var result = await System.Threading.Tasks.Task.Run(() =>
            {
                var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powercfg", "/getactivescheme")
                { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true, StandardOutputEncoding = System.Text.Encoding.UTF8 });
                if (p == null) return (false, Loc.T("powercfg başlatılamadı."));
                var output = p.StandardOutput.ReadToEnd();
                p.WaitForExit(5000);
                var m = System.Text.RegularExpressions.Regex.Match(output, @"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})");
                if (!m.Success) return (false, Loc.T("Aktif güç planı bulunamadı."));
                var guid = m.Groups[1].Value;
                var newGuid = Guid.NewGuid().ToString();
                var p2 = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powercfg", $"/duplicatescheme {guid} {newGuid}")
                { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true });
                if (p2 == null) return (false, Loc.T("Kopyalama başlatılamadı."));
                var err = p2.StandardError.ReadToEnd(); var out2 = p2.StandardOutput.ReadToEnd(); p2.WaitForExit(8000);
                var name = "Astra Tweak (Bu PC)";
                var p3 = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powercfg", $"/changename {newGuid} \"{name}\"")
                { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true });
                p3?.WaitForExit(5000);
                if (p2.ExitCode != 0) return (false, string.IsNullOrWhiteSpace(err) ? out2 : err);
                return (true, Loc.F("{0} oluşturuldu ({1}).", name, newGuid));
            });
            ProfileStatus.Text = result.Item2;
            _shell.ShowToast(result.Item2);
        }
        catch (Exception ex) { ProfileStatus.Text = ex.Message; _shell.ShowToast(ex.Message); }
    }

    private static string NvidiaSnapshotPath => System.IO.Path.Combine(AppContext.BaseDirectory, "nvidia-snapshot.json");

    private async void OnSaveNvidiaClick(object sender, RoutedEventArgs e)
    {
        try
        {
            ProfileStatus.Text = Loc.T("NVIDIA ayarları okunuyor...");
            var result = await System.Threading.Tasks.Task.Run(() =>
            {
                var snap = new System.Collections.Generic.Dictionary<string, object?>();
                // Capture common NVIDIA registry settings (best-effort)
                try
                {
                    using var hsch = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers");
                    if (hsch != null) snap["HwSchMode"] = hsch.GetValue("HwSchMode");
                }
                catch { }
                try
                {
                    using var d = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\NVIDIA Corporation\Global\FTS");
                    if (d != null) snap["EnableGR535"] = d.GetValue("EnableGR535");
                }
                catch { }
                try
                {
                    using var nv = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\NVIDIA Corporation\NVControlPanel2\Client");
                    if (nv != null)
                    {
                        snap["OptInOrOutPreference"] = nv.GetValue("OptInOrOutPreference");
                    }
                }
                catch { }
                // Capture all DWORDs under GraphicsDrivers for reference (safe small set)
                try
                {
                    using var gd = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers");
                    if (gd != null)
                    {
                        foreach (var name in new[] { "HwSchMode", "TdrLevel", "TdrDelay", "PlatformSupportMiracast" })
                        {
                            var v = gd.GetValue(name);
                            if (v != null) snap["GD_" + name] = v;
                        }
                    }
                }
                catch { }

                var dir = System.IO.Path.GetDirectoryName(NvidiaSnapshotPath);
                if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);
                var json = System.Text.Json.JsonSerializer.Serialize(snap, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
                System.IO.File.WriteAllText(NvidiaSnapshotPath, json, System.Text.Encoding.UTF8);
                return (true, Loc.F("NVIDIA profili kaydedildi ({0} ayar).", snap.Count));
            });
            ProfileStatus.Text = result.Item2;
            _shell.ShowToast(result.Item2);
        }
        catch (Exception ex) { ProfileStatus.Text = ex.Message; _shell.ShowToast(ex.Message); }
    }

    private async void OnApplyNvidiaClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!System.IO.File.Exists(NvidiaSnapshotPath)) { _shell.ShowToast(Loc.T("Önce NVIDIA ayarlarını kaydedin.")); return; }
            ProfileStatus.Text = Loc.T("NVIDIA ayarları uygulanıyor...");
            var result = await System.Threading.Tasks.Task.Run(() =>
            {
                var json = System.IO.File.ReadAllText(NvidiaSnapshotPath, System.Text.Encoding.UTF8);
                var snap = System.Text.Json.JsonSerializer.Deserialize<System.Collections.Generic.Dictionary<string, System.Text.Json.JsonElement>>(json)
                           ?? new System.Collections.Generic.Dictionary<string, System.Text.Json.JsonElement>();
                int applied = 0;
                foreach (var kv in snap)
                {
                    try
                    {
                        if (kv.Key.StartsWith("GD_"))
                        {
                            var name = kv.Key.Substring(3);
                            if (kv.Value.ValueKind == System.Text.Json.JsonValueKind.Number)
                            {
                                using var key = Microsoft.Win32.Registry.LocalMachine.CreateSubKey(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers");
                                key?.SetValue(name, kv.Value.GetInt32(), Microsoft.Win32.RegistryValueKind.DWord);
                                applied++;
                            }
                        }
                        else if (kv.Key == "HwSchMode" && kv.Value.ValueKind == System.Text.Json.JsonValueKind.Number)
                        {
                            using var key = Microsoft.Win32.Registry.LocalMachine.CreateSubKey(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers");
                            key?.SetValue("HwSchMode", kv.Value.GetInt32(), Microsoft.Win32.RegistryValueKind.DWord);
                            applied++;
                        }
                    }
                    catch { }
                }
                return (true, Loc.F("NVIDIA profili uygulandı ({0} ayar). Yeniden başlatma gerekebilir.", applied));
            });
            ProfileStatus.Text = result.Item2;
            _shell.ShowToast(result.Item2);
        }
        catch (Exception ex) { ProfileStatus.Text = ex.Message; _shell.ShowToast(ex.Message); }
    }
}
