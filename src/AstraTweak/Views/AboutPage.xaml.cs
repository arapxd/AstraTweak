using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using AstraTweak.Services;

namespace AstraTweak.Views;

public partial class AboutPage : UserControl
{
    private readonly MainWindow _shell;
    private readonly string _version;
    private readonly string _build;

    public AboutPage(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;

        _version = ReadVersion();
        _build = ReadBuildDate();
        VersionBadge.Text = "v" + _version;
        VersionValue.Text = _version;
        BuildValue.Text = _build;
        LangValue.Text = Loc.Current == "en" ? "English" : "Türkçe";
    }

    private static string ReadVersion()
    {
        var asm = typeof(AboutPage).Assembly;
        var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            var v = info.Split('+', ' ')[0];
            if (!string.IsNullOrWhiteSpace(v)) return v;
        }
        var fv = FileVersionInfo.GetVersionInfo(Environment.ProcessPath ?? System.IO.Path.Combine(AppContext.BaseDirectory, "AstraTweak.exe"));
        return fv.ProductVersion?.Split('+', ' ')[0] ?? asm.GetName().Version?.ToString(3) ?? "1.0.0";
    }

    private static string ReadBuildDate()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
                return File.GetLastWriteTime(path).ToString("dd.MM.yyyy HH:mm");
        }
        catch { }
        return DateTime.Now.ToString("dd.MM.yyyy");
    }

    private void OnCopyDiagClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("Astra Tweak Diagnostics");
            sb.AppendLine($"Version: {_version}");
            sb.AppendLine($"Build: {_build}");
            sb.AppendLine($"OS: {RuntimeInformation.OSDescription}");
            sb.AppendLine($"OS Name: {SystemInfo.OsName}");
            sb.AppendLine($"64-bit OS: {Environment.Is64BitOperatingSystem}");
            sb.AppendLine($"64-bit Process: {Environment.Is64BitProcess}");
            sb.AppendLine($".NET: {RuntimeInformation.FrameworkDescription}");
            sb.AppendLine($"CPU: {SystemInfo.CpuName}");
            sb.AppendLine($"GPU: {SystemInfo.GpuName}");
            sb.AppendLine($"RAM: {SystemInfo.RamTotal}");
            sb.AppendLine($"Disk: {SystemInfo.DiskFree}");
            sb.AppendLine($"Admin: {IsAdmin()}");
            sb.AppendLine($"Language: {Loc.Current}");
            sb.AppendLine($"Theme: {App.Current.Settings.Theme}");
            sb.AppendLine($"Power plan: {ReadActivePlan()}");
            sb.AppendLine($"Selected tweaks: {App.Current.Settings.SelectedTweaks.Count}");
            sb.AppendLine($"Machine: {Environment.MachineName}");
            sb.AppendLine($"User: {Environment.UserName}");
            sb.AppendLine($"Time: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            Clipboard.SetText(sb.ToString());
            _shell.ShowToast(Loc.T("Tanılama bilgisi kopyalandı."));
        }
        catch (Exception ex)
        {
            _shell.ShowToast(ex.Message);
        }
    }

    private void OnOpenLogClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!System.IO.File.Exists(AppLog.FilePath)) { _shell.ShowToast(Loc.T("Henüz log yok.")); return; }
            System.Diagnostics.Process.Start(new ProcessStartInfo("notepad.exe", $"\"{AppLog.FilePath}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { _shell.ShowToast(ex.Message, error: true); }
    }

    private void OnCopyLogClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!System.IO.File.Exists(AppLog.FilePath)) { _shell.ShowToast(Loc.T("Henüz log yok.")); return; }
            var lines = System.IO.File.ReadAllLines(AppLog.FilePath);
            var tail = lines.Skip(Math.Max(0, lines.Length - 200));
            Clipboard.SetText(string.Join(Environment.NewLine, tail));
            _shell.ShowToast(Loc.T("Log kopyalandı."));
        }
        catch (Exception ex) { _shell.ShowToast(ex.Message, error: true); }
    }

    private static bool IsAdmin()
    {
        try
        {
            using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
            return new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    private static string ReadActivePlan()
    {
        try
        {
            var p = Process.Start(new ProcessStartInfo("powercfg", "/getactivescheme")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true
            });
            if (p == null) return "-";
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(3000);
            return output.Trim();
        }
        catch { return "-"; }
    }

    private async void OnUpdateClick(object sender, RoutedEventArgs e)
    {
        try
        {
            _shell.ShowToast(Loc.T("Güncelleme kontrol ediliyor..."));
            var info = await UpdateService.CheckAsync();
            if (info.Available)
            {
                var ok = await _shell.ConfirmAsync(
                    Loc.T("Güncelleme var"),
                    Loc.F("Yeni sürüm: v{0} (mevcut: v{1}). İndirme sayfası açılsın mı?", info.LatestVersion, info.CurrentVersion),
                    Loc.T("Aç"));
                if (ok) UpdateService.OpenUrl(info.DownloadUrl ?? info.ReleaseUrl ?? $"https://github.com/{UpdateService.Repo}/releases/latest");
            }
            else
            {
                var msg = UpdateService.Repo.StartsWith("OWNER/", StringComparison.OrdinalIgnoreCase)
                    ? Loc.T("Güncelleme kontrolü için GitHub deposu ayarlanmadı.")
                    : Loc.F("Güncelsin (v{0}).", info.CurrentVersion);
                _shell.ShowInfo(Loc.T("Güncellemeler"), msg);
            }
        }
        catch (Exception ex)
        {
            _shell.ShowToast(ex.Message);
        }
    }

    private void OnNotesClick(object sender, RoutedEventArgs e) =>
        _shell.ShowInfo(Loc.T("Sürüm notları"),
            Loc.T("v1.0.0\n• Koyu cam arayüz, TR/EN dil desteği\n• Akıllı Optimize: analiz, yedek, gerçek tweak uygulama, ilerleme ekranı\n• Performans/GPU/Ağ/Servisler/Başlangıç/Temizlik sayfaları\n• Oyun paketi, Astra Performance güç planı, TSC zamanlayıcı düzeltmesi\n• Yedek/geri yükleme ve optimize sonrası doğrulama"));

    private void OnLicenseClick(object sender, RoutedEventArgs e) =>
        _shell.ShowInfo(Loc.T("Lisans"),
            Loc.T("Astra Tweak — kişisel kullanım için sağlanır.\n\nBu yazılım \"olduğu gibi\" sunulur; herhangi bir garanti verilmez. Sistem ayarları değiştirildiği için kullanım sorumluluğu kullanıcıya aittir. Önemli değişikliklerden önce yedek oluşturun.\n\nBileşenler: .NET 8, WPF, Segoe Fluent Icons."));

    private void OnPrivacyClick(object sender, RoutedEventArgs e) =>
        _shell.ShowInfo(Loc.T("Gizlilik"),
            Loc.T("Astra Tweak yerel çalışır.\n• Kişisel veri toplamaz, telemetri göndermez.\n• Ayarlar ve yedekler yalnızca bu bilgisayarda saklanır (%LOCALAPPDATA%\\AstraTweak).\n• İnternet bağlantısı gerektirmez; yalnızca dış bağlantıları siz açarsınız."));

    private async void OnResetClick(object sender, RoutedEventArgs e)
    {
        var ok = await _shell.ConfirmAsync(
            Loc.T("Ayarları sıfırla"),
            Loc.T("Tema, dil, seçimler ve uygulama tercihleri varsayılana dönecek. Yedekler silinmez. Devam edilsin mi?"),
            Loc.T("Sıfırla"));
        if (!ok) return;

        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AstraTweak", "settings.json");
            if (File.Exists(path)) File.Delete(path);
            _shell.ShowToast(Loc.T("Ayarlar sıfırlandı. Etki için uygulamayı yeniden açın."));
        }
        catch (Exception ex)
        {
            _shell.ShowToast(ex.Message);
        }
    }
}
