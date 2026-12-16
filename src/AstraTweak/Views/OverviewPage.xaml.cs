using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AstraTweak.Services;

namespace AstraTweak.Views;

public partial class OverviewPage : UserControl
{
    private readonly MainWindow _shell;
    private MetricSnapshot _last = MetricSnapshot.Empty;
    private bool _live = true;
    private bool _init = true;
    private int _lastScore = -1;

    public OverviewPage(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;

        Ring.Animate = App.Current.Settings.Animations;

        // First frame paints immediately; slow info fills in after the window is visible.
        SysOs.Text = "…";
        SysCpu.Text = "…";
        SysGpu.Text = "…";
        SysRam.Text = "…";
        SysDisk.Text = "…";
        SysUptime.Text = "…";
        ActivityProfile.Text = "…";
        ActivityStart.Text = "…";

        var profile = App.Current.Settings.Profile == "auto" ? SystemInfo.ProfileKey : App.Current.Settings.Profile;
        foreach (var rb in FindRadios(this))
        {
            if (rb.GroupName == "OsProfile" && rb.Tag as string == profile) rb.IsChecked = true;
        }

        _init = false;
        Loaded += (_, _) => { VerifyPending(); _ = LoadSystemInfoAsync(); };
    }

    private async Task LoadSystemInfoAsync()
    {
        try
        {
            var d = await Task.Run(() => new
            {
                Os = SystemInfo.OsName,
                Cpu = SystemInfo.CpuName,
                Gpu = SystemInfo.GpuName,
                Ram = SystemInfo.RamTotal,
                Disk = SystemInfo.DiskFree,
                Uptime = SystemInfo.Uptime,
                Profile = SystemInfo.ProfileName,
                Key = SystemInfo.ProfileKey
            });
            SetInfo(SysOs, d.Os);
            SetInfo(SysCpu, d.Cpu);
            SetInfo(SysGpu, d.Gpu);
            SysRam.Text = d.Ram;
            SetInfo(SysDisk, d.Disk);
            SysUptime.Text = d.Uptime;
            ActivityProfile.Text = Loc.F("{0} profili algılandı", d.Profile);
            ActivityStart.Text = Loc.F("Uygulama başlatıldı · {0}", DateTime.Now.ToString("HH:mm", Loc.Culture));
            var profile = App.Current.Settings.Profile == "auto" ? d.Key : App.Current.Settings.Profile;
            foreach (var rb in FindRadios(this))
            {
                if (rb.GroupName == "OsProfile" && rb.Tag as string == profile) rb.IsChecked = true;
            }
        }
        catch { }
    }

    private void VerifyPending()
    {
        if (string.IsNullOrEmpty(App.Current.Settings.PendingVerify)) return;
        App.Current.Settings.PendingVerify = "";
        App.Current.SaveSettings();

        try
        {
            var missing = TweakEngine.VerifySmoothness();
            WarningCard.Visibility = Visibility.Visible;
            if (missing.Count == 0)
            {
                WarningCard.Background = new SolidColorBrush(Color.FromArgb(0x33, 0x22, 0xC5, 0x5E));
                WarningCard.BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0x22, 0xC5, 0x5E));
                WarningText.Foreground = new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E));
                WarningText.Text = Loc.T("Optimizasyon doğrulandı: güç planı, tam ekran, öncelik ve zamanlayıcı ayarları yerinde.");
            }
            else
            {
                WarningText.Text = Loc.F("Şu ayarlar geri alınmış görünüyor: {0}. Optimize Et'i tekrar çalıştır.", string.Join(", ", missing.ConvertAll(Loc.T)));
            }
        }
        catch { }
    }

    private static void SetInfo(TextBlock target, string value)
    {
        target.Text = value;
        target.ToolTip = value;
    }

    private static IEnumerable<RadioButton> FindRadios(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is RadioButton rb) yield return rb;
            if (child is DependencyObject d)
            {
                foreach (var nested in FindRadios(d)) yield return nested;
            }
        }
    }

    public void SetLiveEnabled(bool enabled)
    {
        _live = enabled;
        if (!enabled)
        {
            CpuValue.Text = "--";
            RamValue.Text = "--";
            NetValue.Text = "--";
            DiskValue.Text = "--";
            RamBar.Value = 0;
            RamHint.Text = "";
            CpuSpark.Reset();
            NetSpark.Reset();
            DiskSpark.Reset();
        }
        else if (_lastScore >= 0)
        {
            Apply(_last);
        }
    }

    public void Apply(MetricSnapshot s)
    {
        _last = s;
        if (!_live) return;

        var cpu = Math.Clamp(s.Cpu, 0, 100);
        var ram = Math.Clamp(s.Ram, 0, 100);
        var disk = Math.Clamp(s.Disk, 0, 100);
        var net = Math.Max(0, s.NetKB);

        CpuValue.Text = $"{cpu:0}";
        RamValue.Text = $"{ram:0}";
        DiskValue.Text = $"{disk:0}";

        if (net >= 1024)
        {
            NetValue.Text = $"{net / 1024:0.0}";
            NetUnit.Text = "MB/s";
        }
        else
        {
            NetValue.Text = $"{net:0}";
            NetUnit.Text = "KB/s";
        }

        RamBar.Value = ram;
        var totalGb = SystemInfo.RamTotalBytes / 1024.0 / 1024.0 / 1024.0;
        RamHint.Text = totalGb > 0
            ? Loc.F("{0} GB kullanımda", (totalGb * ram / 100).ToString("0.#", Loc.Culture))
            : "";

        CpuSpark.Push(cpu);
        NetSpark.Push(net);
        DiskSpark.Push(disk);

        var score = (int)Math.Round(100 - cpu * 0.45 - Math.Max(0, ram - 30) * 0.35 - disk * 0.2);
        score = Math.Clamp(score, 15, 100);

        if (score != _lastScore)
        {
            Ring.Animate = _lastScore < 0 && App.Current.Settings.Animations;
            _lastScore = score;
            ScoreText.Text = score.ToString();
            Ring.Value = score;
        }

        string status, title, desc;
        if (score >= 85)
        {
            status = Loc.T("İyi durum");
            title = Loc.T("Sistem iyi durumda");
            desc = Loc.T("Kaynak kullanımı rahat görünüyor. Yine de profil ayarlarını uygulayarak oyunlarda ek kazanç elde edebilirsin.");
        }
        else if (score >= 60)
        {
            status = Loc.T("Orta yük");
            title = Loc.T("İyileştirme önerilir");
            desc = Loc.T("Seçili profil gereksiz servisleri kapatır ve gecikme ayarlarını uygular. İşlemden önce otomatik yedek alınır.");
        }
        else
        {
            status = Loc.T("Yüksek yük");
            title = Loc.T("Optimizasyon önerilir");
            desc = Loc.T("Arka plan yükü yüksek görünüyor. Gereksiz servisleri kapatıp gecikme ayarlarını uygulamak kare atlamalarını azaltabilir.");
        }

        if (ScoreStatus.Text != status)
        {
            ScoreStatus.Text = status;
            ScoreTitle.Text = title;
            ScoreDesc.Text = desc;
            var good = score >= 85;
            var brush = (Brush)FindResource(good ? "GreenDot" : "Accent");
            ScoreDot.Fill = brush;
            ScoreStatus.Foreground = (Brush)FindResource(good ? "GreenDot" : "AccentText");
        }
    }

    private void OnProfileChecked(object sender, RoutedEventArgs e)
    {
        if (!_init && sender is RadioButton { Tag: string tag })
        {
            App.Current.Settings.Profile = tag;
            App.Current.SaveSettings();
        }
    }

    private async void OnOptimizeClick(object sender, RoutedEventArgs e)
    {
        await _shell.RunSmartOptimizeAsync();
    }

    private void OnRestoreClick(object sender, RoutedEventArgs e) => _ = _shell.RestoreLatestAsync();

    private void OnGoPerformance(object sender, RoutedEventArgs e) => _shell.Navigate("performance");

    private void OnGoStartup(object sender, RoutedEventArgs e) => _shell.Navigate("startup");

    private void OnGoBackup(object sender, RoutedEventArgs e) => _shell.Navigate("backup");

    private void OnCleanTempClick(object sender, RoutedEventArgs e) => _ = _shell.CleanTempAsync();
}
