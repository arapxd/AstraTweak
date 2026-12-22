using System.Windows;
using System.Windows.Controls;
using AstraTweak.Models;
using AstraTweak.Services;

namespace AstraTweak.Views;

public partial class PerformancePage : UserControl
{
    private readonly MainWindow _shell;
    private readonly List<TweakGroup> _groups;

    public PerformancePage(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;
        _groups = TweakCatalog.Build();
        GroupsList.ItemsSource = _groups;
    }

    private async void OnToggleClick(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { Tag: TweakItem item } box) return;
        var want = box.IsChecked == true;
        item.IsBusy = true;
        try
        {
            var r = await Task.Run(() => TweakEngine.Apply(item.Id, want));
            if (r.Ok)
            {
                item.IsOn = want;
                if (item.Id == "gpu-sched" && want)
                    _shell.ShowToast(Loc.T("Uygulandı. Yeniden başlatma gerekir."));
            }
            else
            {
                box.IsChecked = !want;
                _shell.ShowToast(r.Message, error: true);
            }
        }
        catch (Exception ex)
        {
            box.IsChecked = !want;
            _shell.ShowToast(ex.Message, error: true);
        }
        finally
        {
            item.IsBusy = false;
        }
    }
}
