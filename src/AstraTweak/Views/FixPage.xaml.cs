using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using AstraTweak.Models;
using AstraTweak.Services;

namespace AstraTweak.Views;

public partial class FixPage : UserControl
{
    private readonly MainWindow _shell;
    private bool _busy;

    public FixPage(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;
    }

    private async Task RunFix(string name, Func<string> action)
    {
        if (_busy) return;
        _busy = true;
        StatusText.Text = Loc.F("Düzeltiliyor: {0}...", name);
        try
        {
            var msg = await Task.Run(action);
            StatusText.Text = msg;
            _shell.ShowToast(msg);
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            _shell.ShowToast(ex.Message, error: true);
        }
        finally { _busy = false; }
    }

    private static string Run(string file, string args, int timeoutMs = 15000)
    {
        try
        {
            var psi = new ProcessStartInfo(file, args)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            if (p == null) return "başlatılamadı";
            p.WaitForExit(timeoutMs);
            return p.ExitCode == 0 ? "ok" : $"kod {p.ExitCode}";
        }
        catch (Exception ex) { return ex.Message; }
    }

    private static string Sc(string args) => Run("sc.exe", args);

    private void OnFixNetworkClick(object sender, RoutedEventArgs e) => _ = RunFix(Loc.T("Ağ"), () =>
    {
        Run("netsh", "winsock reset");
        Run("netsh", "int ip reset");
        Run("ipconfig", "/flushdns");
        Run("netsh", "interface ip set dns name=\"Wi-Fi\" source=dhcp");
        Run("netsh", "interface ip set dns name=\"Ethernet\" source=dhcp");
        // also try active adapter names
        foreach (var name in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up
                        && n.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Loopback)
            .Select(n => n.Name).Distinct())
        {
            Run("netsh", $"interface ip set dns name=\"{name}\" source=dhcp");
        }
        return Loc.T("Ağ sıfırlandı. DNS otomatik yapıldı. Gerekirse yeniden başlat.");
    });

    private void OnFixUpdateClick(object sender, RoutedEventArgs e) => _ = RunFix(Loc.T("Windows Update"), () =>
    {
        Sc("config wuauserv start= demand");
        Sc("config bits start= delayed-auto");
        Sc("config UsoSvc start= delayed-auto");
        Sc("config WaaSMedicSvc start= demand");
        Sc("config DoSvc start= delayed-auto");
        Run("sc.exe", "start bits");
        Run("sc.exe", "start wuauserv");
        return Loc.T("Windows Update servisleri varsayılana alındı.");
    });

    private void OnFixStoreClick(object sender, RoutedEventArgs e) => _ = RunFix(Loc.T("Microsoft Store"), () =>
    {
        Sc("config ClipSVC start= demand");
        Sc("config AppXSvc start= demand");
        Run("cmd.exe", "/c start \"\" wsreset.exe");
        return Loc.T("Store sıfırlama başlatıldı (wsreset). Birkaç saniye sürebilir.");
    });

    private void OnFixSearchClick(object sender, RoutedEventArgs e) => _ = RunFix(Loc.T("Arama"), () =>
    {
        Sc("config WSearch start= delayed-auto");
        Run("sc.exe", "start WSearch");
        Sc("config SysMain start= auto");
        Run("sc.exe", "start SysMain");
        TweakEngine.Apply("search-cloud", false);
        TweakEngine.Apply("disable-cortana", false);
        return Loc.T("Windows Search, SysMain ve bulut arama varsayılana döndürüldü.");
    });

    private void OnFixAudioClick(object sender, RoutedEventArgs e) => _ = RunFix(Loc.T("Ses"), () =>
    {
        Run("cmd.exe", "/c net stop Audiosrv /y & net start Audiosrv");
        Run("cmd.exe", "/c net start AudioEndpointBuilder");
        return Loc.T("Ses servisleri yeniden başlatıldı.");
    });

    private void OnFixPrinterClick(object sender, RoutedEventArgs e) => _ = RunFix(Loc.T("Yazıcı"), () =>
    {
        Sc("config Spooler start= auto");
        Run("sc.exe", "start Spooler");
        return Loc.T("Yazdırma servisi etkinleştirildi.");
    });

    private void OnFixExplorerClick(object sender, RoutedEventArgs e) => _ = RunFix(Loc.T("Sağ tık / Explorer"), () =>
    {
        // revert classic context menu tweak
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}", writable: true);
            // delete InprocServer32 subkey
            try { key?.DeleteSubKeyTree("InprocServer32", false); } catch { }
        }
        catch { }
        // also remove the CLSID key itself if empty-ish
        try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}", false); } catch { }
        Run("cmd.exe", "/c taskkill /f /im explorer.exe & start explorer.exe");
        return Loc.T("Sağ tık varsayılana alındı, Explorer yenilendi.");
    });

    private void OnFixVisualClick(object sender, RoutedEventArgs e) => _ = RunFix(Loc.T("Görsel efektler"), () =>
    {
        // restore defaults (off = false in our engine means default)
        TweakEngine.Apply("visual-fx", false);
        TweakEngine.Apply("disable-transparency", false);
        TweakEngine.Apply("menu-delay", false);
        TweakEngine.Apply("startup-delay", false);
        return Loc.T("Görsel efektler, menü ve başlangıç gecikmesi varsayılana döndürüldü.");
    });

    private void OnGoBackupClick(object sender, RoutedEventArgs e) => _shell.Navigate("backup");

    private void OnRestartExplorerClick(object sender, RoutedEventArgs e) => _ = RunFix(Loc.T("Explorer"), () =>
    {
        Run("cmd.exe", "/c taskkill /f /im explorer.exe & start explorer.exe");
        return Loc.T("Explorer yeniden başlatıldı.");
    });

    private void OnFixAllTweaksClick(object sender, RoutedEventArgs e)
    {
        // Capture ids on the UI thread because TweakCatalog.Build touches WPF resources.
        var ids = TweakCatalog.Build().SelectMany(g => g.Items).Select(i => i.Id).ToList();
        _ = RunFix(Loc.T("Tüm ayarlar"), () =>
        {
            int reverted = 0;
            foreach (var id in ids)
            {
                var r = TweakEngine.Apply(id, false);
                if (r.Ok) reverted++;
            }
            // Also revert Optimize pack writes that have no catalog id (BCD timer, priority,
            // fullscreen/GPU, services, MSI, etc.).
            TweakEngine.ResetSystemDefaults();
            TweakEngine.ResetPowerDefaults();
            TweakEngine.ResetGpuDefaults();
            TweakEngine.ResetInputDefaults();
            TweakEngine.ResetNetworkTweaks();
            TweakEngine.ResetSecurityDefaults();
            Run("cmd.exe", "/c taskkill /f /im explorer.exe & start explorer.exe");
            return Loc.F("{0} ayar varsayılana döndürüldü. Yeniden başlatma önerilir.", reverted);
        });
    }

    private void OnFixSecurityClick(object sender, RoutedEventArgs e) => _ = RunFix(Loc.T("Güvenlik"), () =>
        TweakEngine.ResetSecurityDefaults().Message);

    private void OnFixInputClick(object sender, RoutedEventArgs e) => _ = RunFix(Loc.T("Giriş ayarları"), () =>
        TweakEngine.ResetInputDefaults().Message);

    private void OnFixPowerClick(object sender, RoutedEventArgs e) => _ = RunFix(Loc.T("Güç planı"), () =>
        TweakEngine.ResetPowerDefaults().Message);

    private void OnFixGpuClick(object sender, RoutedEventArgs e) => _ = RunFix(Loc.T("Ekran / GPU"), () =>
        TweakEngine.ResetGpuDefaults().Message);

    private void OnFixPriorityClick(object sender, RoutedEventArgs e) => _ = RunFix(Loc.T("CPU önceliği ve zamanlayıcı"), () =>
        TweakEngine.ResetSystemDefaults().Message);

    private void OnFixNetworkTweaksClick(object sender, RoutedEventArgs e) => _ = RunFix(Loc.T("Ağ tweak'leri"), () =>
        TweakEngine.ResetNetworkTweaks().Message);

    private void OnFixDelayClick(object sender, RoutedEventArgs e) => _ = RunFix(Loc.T("Gecikmeler"), () =>
    {
        TweakEngine.Apply("menu-delay", false);
        TweakEngine.Apply("startup-delay", false);
        return Loc.T("Menü ve başlangıç gecikmesi varsayılana döndürüldü.");
    });
}
