using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AstraTweak.Models;
using AstraTweak.Services;

namespace AstraTweak.Views;

public partial class ServicesPage : UserControl
{
    private readonly MainWindow _shell;
    private List<ServiceGroup> _groups = [];

    public ServicesPage(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;
        Loaded += async (_, _) => { try { await LoadAsync(); } catch { } };
    }

    private async Task LoadAsync()
    {
        try
        {
            SummaryText.Text = Loc.T("Servisler okunuyor...");
            ShowSkeleton();
            var groups = await Task.Run(ServicesCatalog.Build);
            _groups = groups;
            Render(FilterBox.Text ?? "");
        }
        catch (Exception ex)
        {
            SummaryText.Text = Loc.T("Servisler okunamadı.");
            GroupsHost.Children.Clear();
            GroupsHost.Children.Add(new TextBlock { Text = ex.Message, Style = (Style)FindResource("Body"), Margin = new Thickness(22, 20, 22, 0), TextWrapping = TextWrapping.Wrap });
        }
    }

    private void ShowSkeleton()
    {
        GroupsHost.Children.Clear();
        var brush = TryFindResource("BgInput") as Brush ?? new SolidColorBrush(Color.FromRgb(0x1B, 0x1D, 0x20));
        for (var i = 0; i < 9; i++)
        {
            GroupsHost.Children.Add(new Border
            {
                Height = 56,
                CornerRadius = new CornerRadius(10),
                Background = brush,
                Opacity = 0.55,
                Margin = new Thickness(20, 5, 20, 0)
            });
        }
    }

    private void Render(string filter)
    {
        GroupsHost.Children.Clear();
        var f = filter.Trim();
        var total = 0;
        var disabled = 0;
        var running = 0;

        foreach (var group in _groups)
        {
            var items = group.Items.Where(i =>
                f.Length == 0 ||
                i.Title.Contains(f, StringComparison.OrdinalIgnoreCase) ||
                i.Id.Contains(f, StringComparison.OrdinalIgnoreCase) ||
                i.Desc.Contains(f, StringComparison.OrdinalIgnoreCase) ||
                i.Note.Contains(f, StringComparison.OrdinalIgnoreCase)).ToList();
            if (items.Count == 0) continue;

            foreach (var it in group.Items) { total++; if (!it.Enabled) disabled++; if (it.Running) running++; }

            GroupsHost.Children.Add(new TextBlock
            {
                Text = group.Name.ToUpperInvariant(),
                Style = (Style)FindResource("SectionLabel"),
                Margin = new Thickness(22, 14, 22, 8)
            });

            foreach (var item in items)
                GroupsHost.Children.Add(Row(item));

            GroupsHost.Children.Add(new Border { Height = 1, Background = (Brush)FindResource("SeparatorBrush"), Margin = new Thickness(18, 8, 18, 0) });
        }

        // when filtered, counts reflect filtered view
        if (f.Length > 0)
        {
            total = 0; disabled = 0; running = 0;
            foreach (var g in _groups)
                foreach (var i in g.Items.Where(i => i.Title.Contains(f, StringComparison.OrdinalIgnoreCase) || i.Id.Contains(f, StringComparison.OrdinalIgnoreCase) || i.Desc.Contains(f, StringComparison.OrdinalIgnoreCase) || i.Note.Contains(f, StringComparison.OrdinalIgnoreCase)))
                { total++; if (!i.Enabled) disabled++; if (i.Running) running++; }
        }

        SummaryText.Text = Loc.F("{0} servis  ·  {1} çalışıyor  ·  {2} kapalı", total, running, disabled);

        if (GroupsHost.Children.Count == 0)
        {
            GroupsHost.Children.Add(new TextBlock
            {
                Text = Loc.T("Eşleşen servis bulunamadı."),
                Style = (Style)FindResource("Body"),
                Margin = new Thickness(22, 20, 22, 0)
            });
        }
    }

    private FrameworkElement Row(ServiceItem item)
    {
        var grid = new Grid { Margin = new Thickness(22, 10, 22, 10) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
        titleRow.Children.Add(new TextBlock { Text = item.Title, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("TextPrimary"), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });

        titleRow.Children.Add(Badge(ImportanceLabel(item.Importance), ImportanceBrush(item.Importance), ImportanceBg(item.Importance), 10));

        var desc = new TextBlock { Text = item.Desc, Style = (Style)FindResource("Small"), Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
        var note = new TextBlock { Text = item.Note, Style = (Style)FindResource("Caption"), Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
        var meta = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        var statusDot = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        statusDot.Background = item.Enabled ? (item.Running ? Brush("#34D399") : Brush("#FBBF24")) : Brush("#F87171");
        var status = new TextBlock { Text = item.StatusText, Style = (Style)FindResource("Caption"), VerticalAlignment = VerticalAlignment.Center };
        var id = new TextBlock { Text = " · " + item.Id, Style = (Style)FindResource("Caption"), VerticalAlignment = VerticalAlignment.Center };
        meta.Children.Add(statusDot);
        meta.Children.Add(status);
        meta.Children.Add(id);

        var stack = new StackPanel();
        stack.Children.Add(titleRow);
        stack.Children.Add(desc);
        stack.Children.Add(note);
        stack.Children.Add(meta);
        grid.Children.Add(stack);

        var toggle = new CheckBox
        {
            Style = (Style)FindResource("ToggleSwitch"),
            IsChecked = item.Enabled,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(16, 2, 0, 0),
            Tag = item
        };
        toggle.Click += OnToggleClick;
        Grid.SetColumn(toggle, 1);
        grid.Children.Add(toggle);

        return grid;
    }

    private static FrameworkElement Badge(string text, Brush fg, Brush bg, double leftMargin)
    {
        var border = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(leftMargin, 0, 0, 0), Background = bg, VerticalAlignment = VerticalAlignment.Center };
        border.Child = new TextBlock { Text = text, FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = fg };
        return border;
    }

    private static string ImportanceLabel(string key) => key switch
    {
        "safe" => Loc.T("Genelde gereksiz"),
        "caution" => Loc.T("Dikkatli kapat"),
        _ => Loc.T("İsteğe bağlı")
    };

    private static Brush ImportanceBrush(string key) => key switch
    {
        "safe" => Brush("#6EE7A0"),
        "caution" => Brush("#FCD34D"),
        _ => Brush("#A5B4FC")
    };

    private static Brush ImportanceBg(string key) => key switch
    {
        "safe" => Brush("#1A2EEA8A"),
        "caution" => Brush("#1AFBBF24"),
        _ => Brush("#1A818CF8")
    };

    private static SolidColorBrush Brush(string hex)
    {
        var c = (Color)ColorConverter.ConvertFromString(hex);
        return new SolidColorBrush(c);
    }

        private async void OnToggleClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not CheckBox { Tag: ServiceItem item } box) return;
            var want = box.IsChecked == true;
            var (ok, message) = await Task.Run(() => WindowsServiceManager.SetEnabled(item.Id, want));
            if (ok)
            {
                item.Enabled = want;
                item.Running = await Task.Run(() => WindowsServiceManager.IsRunning(item.Id));
                _shell.ShowToast(item.Title + ": " + message);
                Render(FilterBox.Text ?? "");
            }
            else
            {
                box.IsChecked = !want;
                item.Enabled = !want;
                _shell.ShowToast(message);
            }
        }
        catch (Exception ex) { _shell.ShowToast(ex.Message); }
    }
private async void OnRefreshClick(object sender, RoutedEventArgs e) => await LoadAsync();
    private void OnFilterChanged(object sender, TextChangedEventArgs e) { if (IsLoaded) Render(FilterBox.Text ?? ""); }
}
