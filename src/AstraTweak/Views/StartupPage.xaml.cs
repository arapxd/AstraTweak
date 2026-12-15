using System.Windows;
using System.Windows.Controls;
using AstraTweak.Models;
using AstraTweak.Services;

namespace AstraTweak.Views;

public partial class StartupPage : UserControl
{
    private readonly MainWindow _shell;

    public StartupPage(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;
        Refresh();
    }

    private void Refresh()
    {
        var entries = StartupService.Read();
        StartupList.ItemsSource = entries;
        CountText.Text = Loc.F("{0} öğe", entries.Count);
        EmptyText.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => Refresh();

    private void OnToggleClick(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: StartupEntry entry } box) return;
        var want = box.IsChecked == true;

        if (StartupService.TrySetEnabled(entry, want, out var error))
        {
            _shell.ShowToast(Loc.F(want ? "Açılışta çalışacak: {0}" : "Açılışta çalışmayacak: {0}", entry.Name));
            return;
        }

        entry.Enabled = !want;
        box.IsChecked = !want;
        _shell.ShowToast(error);
    }
}
