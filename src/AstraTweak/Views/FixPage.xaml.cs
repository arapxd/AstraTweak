using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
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
        return Loc.T("Windows Search ve SysMain etkinleştirildi.");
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
        TweakEngine.Apply("classic-context", false);
        OptimizeService.RestartExplorer();
        return Loc.T("Sağ tık varsayılana alındı, Explorer yenilendi.");
    });

    private void OnFixAllTweaksClick(object sender, RoutedEventArgs e) => _ = RunFix(Loc.T("Tüm ayarlar"), () =>
    {
        var r = TweakEngine.TurnOffAll();
        return r.Ok ? Loc.T("Tüm tweak ayarları kapatıldı.") : r.Message;
    });

    private void OnFixOptimizeRevertClick(object sender, RoutedEventArgs e) => _ = RunFix(Loc.T("Oyun modu"), () =>
    {
        var r = OptimizeService.Revert();
        return r.Message;
    });

    private void OnGoBackupClick(object sender, RoutedEventArgs e) => _shell.Navigate("backup");

    private void OnRestartExplorerClick(object sender, RoutedEventArgs e) => _ = RunFix(Loc.T("Explorer"), () =>
    {
        OptimizeService.RestartExplorer();
        return Loc.T("Explorer yeniden başlatıldı.");
    });
}
