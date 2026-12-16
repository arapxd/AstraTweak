using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using AstraTweak.Models;
using AstraTweak.Services;
using Microsoft.Win32;
using System.IO;
using System.Text.Json;

namespace AstraTweak.Views;

public partial class BackupPage : UserControl
{
    private readonly MainWindow _shell;
    public BackupPage(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;
    }

    public void RefreshList() { }

    private sealed class ProfileFile
    {
        public string Profile { get; set; } = "auto";
        public List<string> SelectedTweaks { get; set; } = [];
    }

    private void OnExportProfileClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var dlg = new SaveFileDialog
            {
                Title = Loc.T("Profili dışa aktar"),
                Filter = "JSON (*.json)|*.json",
                FileName = "astra-tweak-profile.json"
            };
            if (dlg.ShowDialog() != true) return;
            var data = new ProfileFile
            {
                Profile = App.Current.Settings.Profile,
                SelectedTweaks = App.Current.Settings.SelectedTweaks.ToList()
            };
            File.WriteAllText(dlg.FileName, JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
            ProfileStatus.Text = Loc.T("Profil dışa aktarıldı.");
            _shell.ShowToast(Loc.T("Profil dışa aktarıldı."));
        }
        catch (Exception ex) { ProfileStatus.Text = ex.Message; _shell.ShowToast(ex.Message, error: true); }
    }

    private void OnImportProfileClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var dlg = new OpenFileDialog
            {
                Title = Loc.T("Profil içe aktar"),
                Filter = "JSON (*.json)|*.json"
            };
            if (dlg.ShowDialog() != true) return;
            var data = JsonSerializer.Deserialize<ProfileFile>(File.ReadAllText(dlg.FileName));
            if (data == null) { _shell.ShowToast(Loc.T("Geçersiz profil dosyası."), error: true); return; }

            // Validate ids against the known catalog so garbage cannot be stored.
            var known = TweakCatalog.Build().SelectMany(g => g.Items).Select(i => i.Id).ToHashSet();
            var selected = data.SelectedTweaks.Where(known.Contains).Distinct().ToList();
            App.Current.Settings.Profile = string.IsNullOrWhiteSpace(data.Profile) ? "auto" : data.Profile;
            App.Current.Settings.SelectedTweaks = selected;
            App.Current.SaveSettings();
            ProfileStatus.Text = Loc.F("Profil içe aktarıldı ({0} ayar).", selected.Count);
            _shell.ShowToast(Loc.F("Profil içe aktarıldı ({0} ayar).", selected.Count));
            App.Current.ReloadShell("performance");
        }
        catch (Exception ex) { ProfileStatus.Text = ex.Message; _shell.ShowToast(ex.Message, error: true); }
    }

    private async void OnCreateRestorePointClick(object sender, RoutedEventArgs e)
    {
        try
        {
            CreateBtn.IsEnabled = false;
            StatusText.Text = Loc.T("Geri yükleme noktası oluşturuluyor...");
            var result = await Task.Run(() =>
            {
                var psi = new ProcessStartInfo("powershell",
                    "-NoProfile -ExecutionPolicy Bypass -Command \"try { Checkpoint-Computer -Description 'Astra Tweak' -RestorePointType 'MODIFY_SETTINGS'; 'OK' } catch { $_.Exception.Message }\"")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = System.Text.Encoding.UTF8
                };
                var p = Process.Start(psi);
                if (p == null) return (false, "PowerShell başlatılamadı.");
                var output = (p.StandardOutput.ReadToEnd() + " " + p.StandardError.ReadToEnd()).Trim();
                p.WaitForExit(120000);
                if (output.Contains("OK")) return (true, "Windows geri yükleme noktası oluşturuldu.");
                if (string.IsNullOrWhiteSpace(output)) return (false, "Geri yükleme noktası oluşturulamadı.");
                return (false, output);
            });

            StatusText.Text = result.Item2;
            _shell.ShowToast(result.Item2);
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            _shell.ShowToast(ex.Message);
        }
        finally
        {
            CreateBtn.IsEnabled = true;
        }
    }
}
