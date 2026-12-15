using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using AstraTweak.Services;

namespace AstraTweak.Views;

public partial class CleanupPage : UserControl
{
    private readonly MainWindow _shell;
    public CleanupPage(MainWindow shell) { InitializeComponent(); _shell = shell; }

    private async void OnScanClick(object sender, RoutedEventArgs e)
    {
        ScanBtn.IsEnabled = CleanBtn.IsEnabled = false;
        ScanText.Text = Loc.T("Taranıyor...");
        try
        {
            var (user, win, wu) = await Task.Run(() => (Measure(TempCleaner.TempRoot), Measure(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp")), Measure(@"C:\Windows\SoftwareDistribution\Download")));
            ScanText.Text = Loc.F("Kullanıcı TEMP: {0} dosya ({1})", user.files, FormatBytes(user.bytes))
                + "\n" + Loc.F("Windows TEMP: {0} dosya ({1})", win.files, FormatBytes(win.bytes))
                + "\n" + Loc.F("Windows Update indirme önbelleği: {0} dosya ({1})", wu.files, FormatBytes(wu.bytes))
                + "\n" + Loc.T("Geri Dönüşüm Kutusu: boyut Windows tarafından yönetilir.");
        }
        catch (Exception ex) { ScanText.Text = ex.Message; }
        finally { ScanBtn.IsEnabled = CleanBtn.IsEnabled = true; }
    }

    private async void OnCleanClick(object sender, RoutedEventArgs e)
    {
        var ok = await _shell.ConfirmAsync(Loc.T("Temizliği başlat"), Loc.T("Seçili güvenli konumlardaki gereksiz dosyalar silinecek. Kullanımda olan dosyalar atlanır."), Loc.T("Temizle"));
        if (!ok) return;

        ScanBtn.IsEnabled = CleanBtn.IsEnabled = false;
        ResultText.Text = Loc.T("Temizleniyor...");
        try
        {
            long files = 0, bytes = 0;
            var notes = new List<string>();

            if (ChkUserTemp.IsChecked == true)
            {
                var r = await Task.Run(() => CleanFolder(TempCleaner.TempRoot));
                files += r.files; bytes += r.bytes; notes.Add("TEMP: " + r.files);
            }
            if (ChkWinTemp.IsChecked == true)
            {
                var winTemp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp");
                var r = await Task.Run(() => CleanFolder(winTemp));
                files += r.files; bytes += r.bytes; notes.Add("Windows Temp: " + r.files);
            }
            if (ChkUpdateCache.IsChecked == true)
            {
                var r = await Task.Run(() => CleanFolder(@"C:\Windows\SoftwareDistribution\Download"));
                files += r.files; bytes += r.bytes; notes.Add("WU Cache: " + r.files);
            }
            if (ChkRecycle.IsChecked == true)
            {
                var hr = SHEmptyRecycleBin(IntPtr.Zero, null, SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);
                notes.Add(Loc.T("Geri Dönüşüm Kutusu") + ": " + (hr == 0 || hr == -2147418113 ? Loc.T("tamam") : Loc.T("atlandı")));
            }

            ResultText.Text = Loc.F("Temizlendi: {0} dosya, {1} boşaltıldı.", files, FormatBytes(bytes)) + "\n" + string.Join(" | ", notes);
            _shell.ShowToast(Loc.T("Temizlik tamamlandı."));
        }
        catch (Exception ex) { ResultText.Text = ex.Message; }
        finally { ScanBtn.IsEnabled = CleanBtn.IsEnabled = true; }
    }

    private static (long files, long bytes) Measure(string root)
    {
        long files = 0, bytes = 0;
        try
        {
            if (!Directory.Exists(root)) return (0, 0);
            foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                try { var fi = new FileInfo(f); bytes += fi.Length; files++; } catch { }
            }
        }
        catch { }
        return (files, bytes);
    }

    private static (long files, long bytes) CleanFolder(string root)
    {
        long files = 0, bytes = 0;
        try
        {
            if (!Directory.Exists(root)) return (0, 0);
            foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                try
                {
                    var fi = new FileInfo(f);
                    var len = fi.Length;
                    File.SetAttributes(f, FileAttributes.Normal);
                    File.Delete(f);
                    files++; bytes += len;
                }
                catch { }
            }
            // remove empty dirs
            foreach (var d in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories).OrderByDescending(x => x.Length))
            {
                try { if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }
            }
        }
        catch { }
        return (files, bytes);
    }

    private static string FormatBytes(long bytes)
    {
        string[] u = ["B", "KB", "MB", "GB"]; double v = bytes; int i = 0;
        while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
        return i == 0 ? $"{bytes} {u[i]}" : $"{v:0.#} {u[i]}";
    }

    private const int SHERB_NOCONFIRMATION = 0x00000001;
    private const int SHERB_NOPROGRESSUI = 0x00000002;
    private const int SHERB_NOSOUND = 0x00000004;
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? pszRootPath, int dwFlags);
}
