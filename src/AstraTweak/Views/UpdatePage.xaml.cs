using System.Windows;
using System.Windows.Controls;
using AstraTweak.Services;

namespace AstraTweak.Views;

public partial class UpdatePage : UserControl
{
    private readonly MainWindow _shell;
    private UpdateInfo? _last;

    public UpdatePage(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;
        AutoToggle.IsChecked = App.Current.Settings.UpdateChecks;
        _last = UpdateService.LastResult;
        Render(_last);
    }

    private void Render(UpdateInfo? info)
    {
        var current = UpdateService.CurrentVersion();
        VersionText.Text = Loc.F("Mevcut sürüm: v{0}", current);
        if (info == null)
        {
            StatusText.Text = Loc.T("Henüz kontrol edilmedi.");
            OpenBtn.Visibility = Visibility.Collapsed;
            DownloadBtn.Visibility = Visibility.Collapsed;
            return;
        }
        if (info.Available)
        {
            StatusText.Text = Loc.F("Yeni sürüm: v{0} (mevcut v{1})", info.LatestVersion, info.CurrentVersion);
            OpenBtn.Visibility = Visibility.Visible;
            DownloadBtn.Visibility = Visibility.Visible;
        }
        else
        {
            StatusText.Text = Loc.F("Güncel: v{0}", info.CurrentVersion);
            OpenBtn.Visibility = Visibility.Collapsed;
            DownloadBtn.Visibility = Visibility.Collapsed;
        }

        if (!string.IsNullOrEmpty(info.Digest) && info.Size > 0)
        {
            DigestText.Text = Loc.F("Boyut: {0} MB  •  {1}", (info.Size / 1048576.0).ToString("0.0"), info.Digest);
            DigestText.Visibility = Visibility.Visible;
        }
        else if (!string.IsNullOrEmpty(info.Digest))
        {
            DigestText.Text = info.Digest;
            DigestText.Visibility = Visibility.Visible;
        }
        else
        {
            DigestText.Visibility = Visibility.Collapsed;
        }
    }

    private async void OnCheckClick(object sender, RoutedEventArgs e)
    {
        CheckBtn.IsEnabled = false;
        StatusText.Text = Loc.T("Kontrol ediliyor...");
        try
        {
            _last = await UpdateService.CheckAsync();
            Render(_last);
            if (_last.Available)
                _shell.ShowToast(Loc.F("Yeni sürüm mevcut: v{0}", _last.LatestVersion));
            else
                _shell.ShowToast(Loc.T("Uygulama güncel."));
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
        }
        finally { CheckBtn.IsEnabled = true; }
    }

    private async void OnDownloadClick(object sender, RoutedEventArgs e)
    {
        var info = _last ?? UpdateService.LastResult;
        if (info == null || !info.Available) return;
        DownloadBtn.IsEnabled = false;
        CheckBtn.IsEnabled = false;
        StatusText.Text = Loc.T("İndiriliyor...");
        try
        {
            var progress = new Progress<double>(v => StatusText.Text = Loc.F("İndiriliyor... %{0}", (int)(v * 100)));
            var result = await UpdateService.DownloadAsync(info, progress);
            if (!result.Ok)
            {
                StatusText.Text = result.Message;
                _shell.ShowToast(result.Message, error: true);
                return;
            }
            StatusText.Text = result.Message;
            _shell.ShowToast(result.Message);
            var run = await _shell.ConfirmAsync(Loc.T("Güncelleme"), Loc.T("İndirilen kurulum başlatılsın mı? Uygulama kapanacak."), Loc.T("Başlat"));
            if (run && result.FilePath != null)
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(result.FilePath) { UseShellExecute = true });
                App.Current.Shutdown();
            }
        }
        catch (Exception ex) { StatusText.Text = ex.Message; _shell.ShowToast(ex.Message, error: true); }
        finally { DownloadBtn.IsEnabled = true; CheckBtn.IsEnabled = true; }
    }

    private void OnOpenClick(object sender, RoutedEventArgs e)
    {
        var info = _last ?? UpdateService.LastResult;
        var url = info?.DownloadUrl ?? info?.ReleaseUrl ?? $"https://github.com/{UpdateService.Repo}/releases/latest";
        UpdateService.OpenUrl(url);
    }

    private void OnAutoChanged(object sender, RoutedEventArgs e)
    {
        App.Current.Settings.UpdateChecks = AutoToggle.IsChecked == true;
        App.Current.SaveSettings();
    }
}
