using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AstraTweak.Services;

namespace AstraTweak.Views;

public partial class GpuPage : UserControl
{
    private readonly MainWindow _shell;
    private readonly DispatcherTimer _timer;
    private int _step;

    private BitmapImage[]? _stepImages;
    private readonly (string Title, string Hint, string Image)[] _steps =
    [
        ("Adım 1 - Görüntü / 3D ayarları", "NVIDIA Denetim Masası'ndaki ayarları ekran görüntüsündeki gibi uygula.", "pack://application:,,,/Assets/nv/step1.png"),
        ("Adım 2 - Düşük gecikme / güç ayarları", "Düşük gecikme ve performans odaklı seçenekleri kontrol et.", "pack://application:,,,/Assets/nv/step2.png"),
        ("Adım 3 - Görüntü ve ekran ayarları", "Yenileme hızı ve görüntü ayarlarını kontrol et.", "pack://application:,,,/Assets/nv/step3.png"),
        ("Adım 4 - Gelişmiş ayarlar", "Gerekli gelişmiş ayarları aynı şekilde uygula.", "pack://application:,,,/Assets/nv/step4.png"),
        ("Adım 5 - Profile Inspector", "Detaylı sürücü profili için NVIDIA Profile Inspector kullan.", "pack://application:,,,/Assets/nv/step5.png")
    ];

    public GpuPage(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += async (_, _) => await RefreshStatsAsync();
        Loaded += async (_, _) => { ShowStep(0); await RefreshAsync(); _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
    }

    private void ShowStep(int index)
    {
        _step = Math.Max(0, Math.Min(_steps.Length - 1, index));
        var s = _steps[_step];
        StepTitle.Text = Loc.T(s.Title);
        StepHint.Text = Loc.T(s.Hint) + $"  ({_step + 1}/{_steps.Length})";
        _stepImages ??= _steps.Select(x => { var b = new BitmapImage(); b.BeginInit(); b.UriSource = new Uri(x.Image, UriKind.Absolute); b.CacheOption = BitmapCacheOption.OnLoad; b.EndInit(); b.Freeze(); return b; }).ToArray();
        StepImage.Source = _stepImages[_step];
        BtnPrev.IsEnabled = _step > 0;
        BtnNext.IsEnabled = _step < _steps.Length - 1;
        BtnInspector.Visibility = _step == _steps.Length - 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnStepClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string t } && int.TryParse(t, out var i)) ShowStep(i);
        else if (sender is FrameworkElement { Tag: int i2 }) ShowStep(i2);
    }

    private void OnPrevClick(object sender, RoutedEventArgs e) => ShowStep(_step - 1);
    private void OnNextClick(object sender, RoutedEventArgs e) => ShowStep(_step + 1);

    private async Task RefreshAsync()
    {
        try
        {
            var info = await Task.Run(GetGpuInfo);
            GpuName.Text = info.name;
            GpuSub.Text = info.sub;
            StatVram.Text = string.IsNullOrWhiteSpace(info.vram) ? "-" : info.vram;
            await RefreshStatsAsync();
            await RefreshToolBadges();
        }
        catch (Exception ex) { LiveNote.Text = ex.Message; }
    }

    private async Task RefreshToolBadges()
    {
        var items = new (string exe, string hint, string winget, System.Windows.Controls.TextBlock label)[]
        {
            ("MSIAfterburner.exe","MSI Afterburner","Guru3D.Afterburner", TxtAfterburner),
            ("Display Driver Uninstaller.exe","DDU","Wagnardsoft.DisplayDriverUninstaller", TxtDdu),
            ("NVCleanstall.exe","NVCleanstall","TechPowerUp.NVCleanstall", TxtNvCleanstall),
            ("nvidiaProfileInspector.exe","Profile Inspector","Orbmu2k.nvidiaProfileInspector", TxtInspectorTool),
            ("FurMark.exe","FurMark","Geeks3D.FurMark.2", TxtFurmark),
            ("OCCT.exe","OCCT","OCBASE.OCCT.Personal", TxtOcct),
        };
        foreach (var it in items)
        {
            bool found = await Task.Run(() => FindApp(it.exe, it.hint, it.winget) != null);
            it.label.Text = found ? Loc.T("Aç (Kurulu)") : Loc.T("Kur");
        }
    }

    private async Task RefreshStatsAsync()
    {
        try
        {
            var s = await Task.Run(GetLiveStats);
            StatTemp.Text = s.temp; StatUsage.Text = s.usage; StatClock.Text = s.clock;
            StatPower.Text = s.power; StatFan.Text = s.fan;
            if (!string.IsNullOrWhiteSpace(s.vram)) StatVram.Text = s.vram;
            LiveNote.Text = s.note;
        }
        catch { }
    }

    private static (string name, string sub, string vram) GetGpuInfo()
    {
        try
        {
            var p = Process.Start(new ProcessStartInfo("powershell", "-NoProfile -Command \"Get-CimInstance Win32_VideoController | Select-Object -First 1 Name,AdapterRAM,DriverVersion | ConvertTo-Json -Compress\"")
            { UseShellExecute=false, RedirectStandardOutput=true, CreateNoWindow=true, StandardOutputEncoding=System.Text.Encoding.UTF8 });
            if (p == null) return ("Ekran kartı bulunamadı", "", "-");
            var json = p.StandardOutput.ReadToEnd(); p.WaitForExit(5000);
            if (string.IsNullOrWhiteSpace(json)) return ("Ekran kartı bulunamadı", "", "-");
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var root = doc.RootElement;
            var name = root.TryGetProperty("Name", out var n) ? n.GetString() ?? "-" : "-";
            var drv = root.TryGetProperty("DriverVersion", out var d) ? d.GetString() ?? "" : "";
            string vram = "-";
            if (root.TryGetProperty("AdapterRAM", out var r) && r.ValueKind==System.Text.Json.JsonValueKind.Number)
            {
                var bytes = r.GetInt64();
                if (bytes > 0) vram = (bytes / 1024 / 1024).ToString("0") + " MB";
            }
            var sub = string.Join(" • ", new[]{ string.IsNullOrWhiteSpace(drv)?null:("Sürücü: "+drv) }.Where(x=>!string.IsNullOrWhiteSpace(x)));
            return (name, sub, vram);
        }
        catch (Exception ex) { return ("Ekran kartı okunamadı", ex.Message, "-"); }
    }

    private static (string temp,string usage,string clock,string vram,string power,string fan,string note) GetLiveStats()
    {
        try
        {
            var psi = new ProcessStartInfo("nvidia-smi", "--query-gpu=temperature.gpu,utilization.gpu,clocks.gr,memory.used,memory.total,power.draw,fan.speed --format=csv,noheader,nounits")
            { UseShellExecute=false, RedirectStandardOutput=true, RedirectStandardError=true, CreateNoWindow=true };
            var p = Process.Start(psi);
            if (p != null)
            {
                var output = p.StandardOutput.ReadToEnd().Trim();
                p.WaitForExit(4000);
                if (!string.IsNullOrWhiteSpace(output) && !output.Contains("NVIDIA-SMI has failed"))
                {
                    var parts = output.Split(',').Select(x => x.Trim()).ToArray();
                    if (parts.Length >= 6)
                    {
                        string temp = parts[0] != "[N/A]" ? parts[0] + " °C" : "-";
                        string usage = parts[1] != "[N/A]" ? parts[1] + " %" : "-";
                        string clock = parts[2] != "[N/A]" ? parts[2] + " MHz" : "-";
                        string vram = (parts[3] != "[N/A]" && parts[4] != "[N/A]") ? parts[3] + " / " + parts[4] + " MB" : "";
                        string power = parts[5] != "[N/A]" ? parts[5] + " W" : "-";
                        string fan = parts.Length > 6 && parts[6] != "[N/A]" ? parts[6] + " %" : "-";
                        return (temp, usage, clock, vram, power, fan, "Canlı veri: nvidia-smi");
                    }
                }
            }
        }
        catch { }
        return ("-", "-", "-", "", "-", "-", "Canlı izleme için NVIDIA sürücüsü/nvidia-smi gerekebilir.");
    }

    private void OnOpenNcpClick(object sender, RoutedEventArgs e)
    {
        string[] candidates = [
            @"C:WindowsSystem32
vcplui.exe",
            @"C:Program FilesNVIDIA CorporationControl Panel Client
vcplui.exe",
            @"C:Program FilesWindowsAppsNVIDIACorp.NVIDIAControlPanel_56jybvy8sckqj
vcplui.exe"
        ];
        foreach (var c in candidates) { if (File.Exists(c)) { TryStart(c, ""); _shell.ShowToast(Loc.F("{0} açılıyor...", "NVIDIA Denetim Masası")); return; } }
        try { Process.Start(new ProcessStartInfo("nvcplui.exe") { UseShellExecute = true }); _shell.ShowToast(Loc.F("{0} açılıyor...", "NVIDIA Denetim Masası")); return; } catch { }
        try { Process.Start(new ProcessStartInfo("explorer.exe", "shell:AppsFolder\\NVIDIACorp.NVIDIAControlPanel_56jybvy8sckqj!NVIDIACorp.NVIDIAControlPanel") { UseShellExecute = true }); _shell.ShowToast(Loc.F("{0} açılıyor...", "NVIDIA Denetim Masası")); return; } catch { }
        try { Process.Start(new ProcessStartInfo("powershell", "-NoProfile -Command \"Start-Process shell:appsFolder\\NVIDIACorp.NVIDIAControlPanel_56jybvy8sckqj!NVIDIACorp.NVIDIAControlPanel\"") { UseShellExecute = false, CreateNoWindow = true }); _shell.ShowToast(Loc.F("{0} açılıyor...", "NVIDIA Denetim Masası")); return; } catch { }
        _shell.ShowToast(Loc.F("{0} bulunamadı.", "NVIDIA Denetim Masası"));
    }
    private void OnOpenGfxClick(object sender, RoutedEventArgs e) => TryStart("ms-settings:display-advancedgraphics", "");

    private async void OnInspectorClick(object sender, RoutedEventArgs e) => await OpenToolAsync("NVIDIA Profile Inspector", "nvidiaProfileInspector.exe", "Orbmu2k.nvidiaProfileInspector", "Profile Inspector");
    private async void OnOpenInspectorClick(object sender, RoutedEventArgs e) => await OpenToolAsync("NVIDIA Profile Inspector", "nvidiaProfileInspector.exe", "Orbmu2k.nvidiaProfileInspector", "Profile Inspector");
    private async void OnAfterburnerClick(object sender, RoutedEventArgs e) => await OpenToolAsync("MSI Afterburner", "MSIAfterburner.exe", "Guru3D.Afterburner", "MSI Afterburner");
    private async void OnDduClick(object sender, RoutedEventArgs e) => await OpenToolAsync("DDU", "Display Driver Uninstaller.exe", "Wagnardsoft.DisplayDriverUninstaller", "DDU");
    private async void OnNvCleanstallClick(object sender, RoutedEventArgs e) => await OpenToolAsync("NVCleanstall", "NVCleanstall.exe", "TechPowerUp.NVCleanstall", "NVCleanstall");
    private async void OnFurmarkClick(object sender, RoutedEventArgs e) => await OpenToolAsync("FurMark", "FurMark.exe", "Geeks3D.FurMark.2", "FurMark");
    private async void OnOcctClick(object sender, RoutedEventArgs e) => await OpenToolAsync("OCCT", "OCCT.exe", "OCBASE.OCCT.Personal", "OCCT");

    // Licany-like: find shortcut/exe, else winget install, else open again
    private async Task OpenToolAsync(string name, string exeName, string wingetId, string shortcutHint)
    {
        try
        {
            Status(Loc.F("{0} aranıyor...", name));
            var exe = await Task.Run(() => FindApp(exeName, shortcutHint, wingetId));
            if (exe != null) { TryStart(exe, ""); Status(Loc.F("{0} açıldı.", name)); return; }

            Status(Loc.F("{0} bulunamadı, winget ile kuruluyor...", name));
            var ok = await Task.Run(() => InstallWithWinget(wingetId));
            exe = await Task.Run(() => FindApp(exeName, shortcutHint, wingetId));
            if (exe != null) { TryStart(exe, ""); Status(Loc.F("{0} kuruldu ve açıldı.", name)); return; }

            Status(ok ? Loc.F("{0} kuruldu. Başlat menüsünden açabilirsin.", name)
                       : Loc.F("{0} bulunamadı/kurulamadı. winget/App Installer kontrol et.", name));
        }
        catch (Exception ex) { Status(ex.Message); }
    }

    private void Status(string msg) { LiveNote.Text = msg; _shell.ShowToast(msg); }

    private static string? FindApp(string exeName, string shortcutHint, string wingetId)
    {
        // 1) Start Menu shortcut
        var shortcut = FindShortcut(shortcutHint);
        if (shortcut != null) return shortcut;

        // 2) Common exe locations
        var exe = FindExe(exeName);
        if (exe != null) return exe;

        // 3) WinGet package folders / links
        try
        {
            var roots = new[] {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Packages"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WinGet", "Packages"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Links")
            };
            foreach (var root in roots)
            {
                if (!Directory.Exists(root)) continue;
                try
                {
                    var hit = Directory.EnumerateFiles(root, exeName, SearchOption.AllDirectories).FirstOrDefault(f => !f.Contains("unins", StringComparison.OrdinalIgnoreCase));
                    if (hit != null) return hit;
                } catch { }
            }
        } catch { }

        return null;
    }

    private static bool InstallWithWinget(string wingetId)
    {
        try
        {
            var winget = ResolveWinget();
            if (winget == null) return false;
            var psi = new ProcessStartInfo(winget, $"install --id {wingetId} --exact --source winget --accept-package-agreements --accept-source-agreements --disable-interactivity")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            var p = Process.Start(psi);
            if (p == null) return false;
            p.WaitForExit(300000);
            return p.ExitCode == 0;
        }
        catch { return false; }
    }

    private static string? ResolveWinget()
    {
        try
        {
            var cmd = Environment.ExpandEnvironmentVariables(@"%SystemRoot%System32winget.exe");
            if (File.Exists(cmd)) return cmd;
        } catch { }
        return "winget";
    }

    private static string? FindExe(string exeName)
    {
        try
        {
            var paths = new[] {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            };
            foreach (var root in paths)
            {
                if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
                try { var hit = Directory.EnumerateFiles(root, exeName, SearchOption.AllDirectories).FirstOrDefault(f => !f.Contains("unins", StringComparison.OrdinalIgnoreCase)); if (hit != null) return hit; } catch { }
            }
        } catch { }
        return null;
    }

    private static string? FindShortcut(string name)
    {
        try
        {
            foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), Environment.GetFolderPath(Environment.SpecialFolder.StartMenu) })
            {
                if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
                var hit = Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories)
                    .FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Contains(name, StringComparison.OrdinalIgnoreCase)
                        && !f.Contains("uninstall", StringComparison.OrdinalIgnoreCase));
                if (hit != null) return hit;
            }
        } catch { }
        return null;
    }

    private void TryLaunch(string name, string[] candidates)
    {
        foreach (var c in candidates) { if (File.Exists(c)) { TryStart(c, ""); _shell.ShowToast(Loc.F("{0} açılıyor...", name)); return; } }
        _shell.ShowToast(Loc.F("{0} bulunamadı.", name));
    }

    private static void TryStart(string file, string args)
    {
        try { Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true }); } catch { }
    }
}
