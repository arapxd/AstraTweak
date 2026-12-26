using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AstraTweak.Models;
using AstraTweak.Services;

namespace AstraTweak.Views;

public partial class PerformancePage : UserControl
{
    private readonly MainWindow _shell;
    private readonly List<TweakGroup> _groups;
    private string _category = "all";

    public PerformancePage(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;
        _groups = TweakCatalog.Build();
        PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F)
            {
                SearchBox.Focus();
                e.Handled = true;
            }
        };
        Rebuild();
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        Rebuild();
    }

    private void OnCategoryChecked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag })
        {
            _category = tag;
            if (IsLoaded) Rebuild();
        }
    }

    private void Rebuild()
    {
        var q = (SearchBox?.Text ?? "").Trim();
        var result = new List<TweakGroup>();
        var keys = new[] { "game", "privacy", "look" };
        for (var i = 0; i < _groups.Count && i < keys.Length; i++)
        {
            if (_category != "all" && keys[i] != _category) continue;
            var items = _groups[i].Items.Where(it =>
                q.Length == 0 ||
                it.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                it.Desc.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
            if (items.Count == 0) continue;
            result.Add(new TweakGroup { Name = _groups[i].Name, Items = new System.Collections.ObjectModel.ObservableCollection<TweakItem>(items) });
        }
        if (GroupsList == null) return;
        GroupsList.ItemsSource = result;
        if (EmptyText != null) EmptyText.Visibility = result.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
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
