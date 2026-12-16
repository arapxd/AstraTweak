using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AstraTweak.Services;
using Microsoft.Win32;

namespace AstraTweak.Views;

public partial class NetworkPage : UserControl
{
    private readonly MainWindow _shell;
    private bool _busy;
    private System.Threading.CancellationTokenSource? _pingCts;

    public NetworkPage(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;
        LoadAdapterInfo();
        TimerToggle.IsChecked = TweakEngine.TimerActive;
        TimerStatus.Text = TweakEngine.TimerActive ? "0.5 ms" : Loc.T("Kapalı");
        _ = LoadCurrentStatusAsync();
    }

    private void LoadAdapterInfo()
    {
        AdapterName.Text = "…";
        AdapterInfo.Text = "";
        _ = LoadAdapterInfoAsync();
    }

    private async Task LoadAdapterInfoAsync()
    {
        try
        {
            var data = await Task.Run(() =>
            {
                var nic = NetworkInterface.GetAllNetworkInterfaces()
                    .FirstOrDefault(n => n.OperationalStatus == OperationalStatus.Up
                                         && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                                         && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel);
                if (nic is null) return (name: Loc.T("Aktif adaptör bulunamadı"), info: "");
                var props = nic.GetIPProperties();
                var gw = props.GatewayAddresses.Select(g => g.Address?.ToString()).FirstOrDefault(a => !string.IsNullOrWhiteSpace(a) && a != "0.0.0.0");
                var ip = props.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString();
                var dns = props.DnsAddresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)?.ToString();
                var name = nic.Name + " · " + nic.Description;
                var info = $"{nic.NetworkInterfaceType} · {nic.Speed / 1_000_000} Mbps" +
                           (ip is null ? "" : $"\nIP: {ip}") +
                           (gw is null ? "" : $"\n{Loc.T("Ağ geçidi")}: {gw}") +
                           (dns is null ? "" : $"\nDNS: {dns}");
                return (name, info);
            });
            AdapterName.Text = data.name;
            AdapterInfo.Text = data.info;
        }
        catch
        {
            AdapterName.Text = Loc.T("Adaptör bilgisi okunamadı");
            AdapterInfo.Text = "";
        }
    }

    private async void OnPingClick(object sender, RoutedEventArgs e)
    {
        if (_busy) { _pingCts?.Cancel(); return; }
        _busy = true;
        _pingCts = new System.Threading.CancellationTokenSource();
        var ct = _pingCts.Token;
        PingBtn.IsEnabled = true;
        PingBtn.Content = Loc.T("İptal");
        PingStatus.Text = Loc.T("Test çalışıyor...");
        QualityText.Text = "";
        ResultsHost.Children.Clear();
        DnsValue.Text = "-";

        try
        {
            var targets = new List<(string label, string host)>
            {
                ("Cloudflare", "1.1.1.1"),
                ("Google DNS", "8.8.8.8"),
                ("Quad9", "9.9.9.9"),
            };

            // add gateway if present
            try
            {
                var nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel);
                var gw = nic?.GetIPProperties().GatewayAddresses.Select(g => g.Address?.ToString()).FirstOrDefault(a => !string.IsNullOrWhiteSpace(a) && a != "0.0.0.0");
                if (gw is not null) targets.Insert(0, (Loc.T("Ağ geçidi"), gw));
            }
            catch { }

            var rows = new List<(string label, string host, long avg, long min, long max, double loss, int okCount)>();
            var allSamples = new List<long>();
            var totalSent = 0;
            var totalLost = 0;

            await Task.Run(() =>
            {
                using var ping = new Ping();
                foreach (var (label, host) in targets)
                {
                    ct.ThrowIfCancellationRequested();
                    var samples = new List<long>();
                    var sent = 0; var lost = 0;
                    for (var i = 0; i < 4; i++)
                    {
                        ct.ThrowIfCancellationRequested();
                        sent++; totalSent++;
                        try
                        {
                            var reply = ping.Send(host, 1500);
                            if (reply.Status == IPStatus.Success) { samples.Add(reply.RoundtripTime); allSamples.Add(reply.RoundtripTime); }
                            else { lost++; totalLost++; }
                        }
                        catch (OperationCanceledException) { throw; }
                    catch { lost++; totalLost++; }
                    }
                    var avg = samples.Count > 0 ? (long)samples.Average() : -1;
                    var min = samples.Count > 0 ? samples.Min() : -1;
                    var max = samples.Count > 0 ? samples.Max() : -1;
                    var lossPct = sent == 0 ? 100.0 : (lost * 100.0 / sent);
                    rows.Add((label, host, avg, min, max, lossPct, samples.Count));
                }
            });

            // DNS resolve timing
            long dnsMs = -1;
            try
            {
                var sw = Stopwatch.StartNew();
                await Dns.GetHostEntryAsync("www.microsoft.com");
                sw.Stop();
                dnsMs = sw.ElapsedMilliseconds;
                DnsValue.Text = dnsMs + " ms";
            }
            catch { DnsValue.Text = Loc.T("başarısız"); }

            foreach (var row in rows)
            {
                var text = row.okCount == 0
                    ? $"{row.label} ({row.host})  —  {Loc.T("yanıt yok")}"
                    : $"{row.label} ({row.host})  —  {row.avg} ms  ({Loc.T("min")} {row.min} / {Loc.T("max")} {row.max}, {Loc.T("kayıp")} %{row.loss:0})";
                ResultsHost.Children.Add(new TextBlock
                {
                    Text = text,
                    Style = TryFindResource("Small") as Style,
                    Margin = new Thickness(0, 0, 0, 4),
                    Foreground = (Brush)(TryFindResource(row.okCount == 0 ? "RedDot" : (row.avg <= 60 ? "TextPrimary" : "TextSecondary")) ?? Foreground)
                });
            }

            if (allSamples.Count == 0)
            {
                PingValue.Text = "—"; JitterValue.Text = "—"; LossValue.Text = "100"; MinMaxValue.Text = "—";
                PingStatus.Text = Loc.T("Yanıt alınamadı. İnternet bağlantını veya güvenlik duvarını kontrol et.");
                QualityText.Text = Loc.T("Bağlantı yok");
                QualityText.Foreground = (Brush)FindResource("RedDot");
                return;
            }

            var avgAll = allSamples.Average();
            var minAll = allSamples.Min();
            var maxAll = allSamples.Max();
            var jitter = allSamples.Count > 1 ? allSamples.Zip(allSamples.Skip(1), (a, b) => Math.Abs(a - b)).Average() : 0;
            var lossAll = totalSent == 0 ? 0 : (totalLost * 100.0 / totalSent);

            PingValue.Text = avgAll.ToString("0");
            JitterValue.Text = jitter.ToString("0");
            LossValue.Text = lossAll.ToString("0");
            MinMaxValue.Text = $"{minAll} / {maxAll}";
            PingStatus.Text = Loc.F("Tamamlandı: {0} başarılı yanıt / {1} deneme.", allSamples.Count, totalSent);

            string quality; string brush;
            if (lossAll > 5 || avgAll > 150) { quality = Loc.T("Zayıf"); brush = "RedDot"; }
            else if (lossAll > 1 || avgAll > 80 || jitter > 25) { quality = Loc.T("Orta"); brush = "AmberDot"; }
            else { quality = Loc.T("İyi"); brush = "GreenDot"; }
            QualityText.Text = quality;
            QualityText.Foreground = (Brush)(TryFindResource(brush) ?? Foreground);
        }
        catch (OperationCanceledException)
        {
            PingStatus.Text = Loc.T("Test iptal edildi.");
        }
        catch (Exception ex)
        {
            PingStatus.Text = ex.Message;
        }
        finally
        {
            _busy = false;
            _pingCts?.Dispose();
            _pingCts = null;
            PingBtn.IsEnabled = true;
            PingBtn.Content = Loc.T("Testi Başlat");
        }
    }

    private void OnFlushDnsClick(object sender, RoutedEventArgs e)
    {
        var r = TweakEngine.Apply("dns-cache", true);
        _shell.ShowToast(r.Message);
    }

    private async void OnRenewIpClick(object sender, RoutedEventArgs e)
    {
        PingStatus.Text = Loc.T("IP yenileniyor...");
        await Task.Run(() => { RunNet("ipconfig", "/release"); RunNet("ipconfig", "/renew"); });
        LoadAdapterInfo();
        _shell.ShowToast(Loc.T("IP yenileme komutu çalıştırıldı."));
        PingStatus.Text = Loc.T("IP yenileme tamamlandı.");
    }

    private async void OnResetNetworkClick(object sender, RoutedEventArgs e)
    {
        var ok = await _shell.ConfirmAsync(
            Loc.T("Ağ sıfırlama"),
            Loc.T("Winsock ve IP yığını sıfırlanacak. Ağ ayarları varsayılana döner ve yeniden başlatma gerekebilir."),
            Loc.T("Sıfırla"));
        if (!ok) return;
        await Task.Run(() => { RunNet("netsh", "winsock reset"); RunNet("netsh", "int ip reset"); });
        _shell.ShowToast(Loc.T("Ağ sıfırlama komutları çalıştırıldı. Değişiklikler için yeniden başlat."));
    }

    private void OnAdapterPowerClick(object sender, RoutedEventArgs e)
    {
        var r = TweakEngine.Apply("adapter-power", true);
        _shell.ShowToast(r.Ok ? Loc.T("Adaptör güç tasarrufu kapatıldı.") : r.Message);
        LoadAdapterInfo();
    }

    private void OnAutotuningClick(object sender, RoutedEventArgs e)
    {
        RunNet("netsh", "int tcp set global autotuninglevel=normal");
        RunNet("netsh", "int tcp set global chimney=disabled");
        RunNet("netsh", "int tcp set global congestionprovider=ctcp");
        RunNet("netsh", "int tcp set global ecncapability=disabled");
        RunNet("netsh", "int tcp set global rss=enabled");
        _shell.ShowToast(Loc.T("TCP ayarları uygulandı."));
    }

    private void OnTimerToggleClick(object sender, RoutedEventArgs e)
    {
        var on = TimerToggle.IsChecked == true;
        var r = TweakEngine.SetTimerResolution(on, 5000);
        if (!r.Ok)
        {
            TimerToggle.IsChecked = !on;
            _shell.ShowToast(r.Message);
            return;
        }
        TimerStatus.Text = on ? "0.5 ms" : Loc.T("Kapalı");
        _shell.ShowToast(on ? Loc.T("Timer 0.5 ms aktif.") : Loc.T("Timer kapatıldı."));
    }

    private void OnLowLatencyNetClick(object sender, RoutedEventArgs e)
    {
        TweakEngine.Apply("net-throttle", true);
        TweakEngine.Apply("nagle", true);
        RunNet("netsh", "int tcp set global autotuninglevel=normal");
        RunNet("netsh", "int tcp set global ecncapability=disabled");
        RunNet("netsh", "int tcp set global rss=enabled");
        _shell.ShowToast(Loc.T("Düşük gecikme ağ ayarları uygulandı."));
    }

    private void OnUltraLowClick(object sender, RoutedEventArgs e)
    {
        TweakEngine.Apply("net-throttle", true);
        TweakEngine.Apply("nagle", true);
        TweakEngine.Apply("adapter-power", true);
        RunNet("netsh", "int tcp set global autotuninglevel=normal");
        RunNet("netsh", "int tcp set global ecncapability=disabled");
        RunNet("netsh", "int tcp set global rss=enabled");
        RunNet("netsh", "int tcp set global dca=enabled");
        RunNet("netsh", "int tcp set global netdma=enabled");
        _shell.ShowToast(Loc.T("Ultra Low ağ ayarları uygulandı."));
    }

    private void OnDefaultNetClick(object sender, RoutedEventArgs e)
    {
        TweakEngine.Apply("net-throttle", false);
        TweakEngine.Apply("nagle", false);
        RunNet("netsh", "int tcp set global autotuninglevel=normal");
        RunNet("netsh", "int tcp set global ecncapability=default");
        _shell.ShowToast(Loc.T("Ağ ayarları varsayılana döndürüldü."));
    }

    private void OnNagleOffClick(object sender, RoutedEventArgs e) => _shell.ShowToast(TweakEngine.Apply("nagle", true).Message);
    private void OnNagleOnClick(object sender, RoutedEventArgs e) => _shell.ShowToast(TweakEngine.Apply("nagle", false).Message);
    private void OnThrottleOffClick(object sender, RoutedEventArgs e) => _shell.ShowToast(TweakEngine.Apply("net-throttle", true).Message);
    private void OnWinsockResetClick(object sender, RoutedEventArgs e) => OnResetNetworkClick(sender, e);


    private async void OnRefreshStatusClick(object sender, RoutedEventArgs e) { LoadAdapterInfo(); await LoadCurrentStatusAsync(); }

    private async Task LoadCurrentStatusAsync()
    {
        try
        {
            CurrentStatusText.Text = Loc.T("Okunuyor...");
            var text = await Task.Run(() =>
            {
                var lines = new List<string>();
                var global = RunNetCapture("netsh", "int tcp show global");

                string Pick(string key)
                {
                    var line = global.Split('\n').FirstOrDefault(l => l.Contains(key, StringComparison.OrdinalIgnoreCase));
                    if (line is null) return "?";
                    var idx = line.IndexOf(':');
                    return idx >= 0 ? line[(idx + 1)..].Trim() : "?";
                }

                var autotune = Pick("Receive Window Auto-Tuning Level");
                if (autotune == "?") autotune = Pick("Otomatik Ayarlama");
                var rss = Pick("Receive-Side Scaling State");
                if (rss == "?") rss = Pick("RSS");
                var ecn = Pick("ECN Capability");
                if (ecn == "?") ecn = Pick("ECN");

                lines.Add(Loc.T("TCP otomatik ayar") + ": " + autotune);
                lines.Add("RSS: " + rss);
                lines.Add("ECN: " + ecn);
                lines.Add(Loc.T("Zamanlayıcı") + ": " + (TweakEngine.TimerActive ? "0.5 ms" : Loc.T("Varsayılan")));
                lines.Add(Loc.T("Nagle (düşük gecikme)") + ": " + (TweakEngine.GetNagleEnabledLowLatency() ? Loc.T("Açık") : Loc.T("Kapalı")));
                lines.Add(Loc.T("Ağ kısıtlama (throttling)") + ": " + (TweakEngine.GetThrottlingDisabled() ? Loc.T("Kapalı (kaldırıldı)") : Loc.T("Varsayılan")));

                return string.Join("\n", lines);
            });
            CurrentStatusText.Text = text;
        }
        catch
        {
            CurrentStatusText.Text = Loc.T("Durum okunamadı.");
        }
    }

    private static string RunNetCapture(string file, string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(file, args)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8
            });
            if (p is null) return "";
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit(10000);
            return text;
        }
        catch { return ""; }
    }

    private static void RunNet(string file, string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(file, args)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            });
            p?.WaitForExit(10000);
        }
        catch { }
    }

    private async void OnDnsCloudflareClick(object sender, RoutedEventArgs e) => await SetDnsPreset("1.1.1.1", "1.0.0.1", "Cloudflare DNS");
    private async void OnDnsGoogleClick(object sender, RoutedEventArgs e) => await SetDnsPreset("8.8.8.8", "8.8.4.4", "Google DNS");
    private async void OnDnsAutoClick(object sender, RoutedEventArgs e) => await SetDnsPreset(null, null, Loc.T("Otomatik DNS"));

    private async Task SetDnsPreset(string? primary, string? secondary, string label)
    {
        try
        {
            var iface = GetActiveInterfaceName();
            if (iface == null) { _shell.ShowToast(Loc.T("Aktif ağ adaptörü bulunamadı.")); return; }
            await Task.Run(() =>
            {
                if (primary == null)
                {
                    RunNet("netsh", $"interface ip set dns name=\"{iface}\" source=dhcp");
                }
                else
                {
                    RunNet("netsh", $"interface ip set dns name=\"{iface}\" static {primary}");
                    if (!string.IsNullOrEmpty(secondary))
                        RunNet("netsh", $"interface ip add dns name=\"{iface}\" {secondary} index=2");
                }
                RunNet("ipconfig", "/flushdns");
            });
            _shell.ShowToast(Loc.F("{0} uygulandı: {1}", label, iface));
        }
        catch (Exception ex) { _shell.ShowToast(ex.Message); }
    }

    private static string? GetActiveInterfaceName()
    {
        return NetworkInterface.GetAllNetworkInterfaces()
            .FirstOrDefault(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
            ?.Name;
    }

}
