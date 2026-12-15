using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using AstraTweak.Services;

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
