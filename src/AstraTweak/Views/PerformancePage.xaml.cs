using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using AstraTweak.Models;
using AstraTweak.Services;

namespace AstraTweak.Views;

public partial class PerformancePage : UserControl
{
    private readonly MainWindow _shell;
    private readonly List<TweakGroup> _groups;
    private readonly ObservableCollection<object> _rows = new();
    private string _filter = "all";
    private bool _init = true;

    public PerformancePage(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;
        _groups = TweakCatalog.Build();

        foreach (var item in _groups.SelectMany(g => g.Items))
        {
            item.PropertyChanged += OnItemChanged;
        }

        GroupsList.ItemsSource = _rows;

        var detected = SystemInfo.ProfileKey;
        DetectedWin10.Visibility = detected == "win10" ? Visibility.Visible : Visibility.Collapsed;
        DetectedWin11.Visibility = detected == "win11" ? Visibility.Visible : Visibility.Collapsed;
        DetectedWin8.Visibility = detected == "win8" ? Visibility.Visible : Visibility.Collapsed;
        DetectedWin7.Visibility = detected == "win7" ? Visibility.Visible : Visibility.Collapsed;

        var profile = App.Current.Settings.Profile == "auto" ? detected : App.Current.Settings.Profile;
        foreach (var child in FindVisualChildren<RadioButton>(this))
        {
            if (child.GroupName == "Profile" && child.Tag as string == profile) child.IsChecked = true;
        }

        ApplyProfileSupport(profile);
        RebuildRows();
        UpdateSummary();
        _init = false;
        _ = ProbeAllAsync();
    }

    /// <summary>Reads applied/not-applied state off the UI thread so the page opens instantly.</summary>
    private async Task ProbeAllAsync()
    {
        try
        {
            var ids = _groups.SelectMany(g => g.Items).Select(i => i.Id).ToList();
            var map = await Task.Run(() => ids.ToDictionary(id => id, TweakEngine.Probe));
            foreach (var item in _groups.SelectMany(g => g.Items))
                if (map.TryGetValue(item.Id, out var status)) item.Status = status;
            if (_filter == "notapplied") RebuildRows();
        }
        catch { }
    }

    private void OnFilterChecked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string tag }) return;
        if (_filter == tag) return;
        _filter = tag;
        RebuildRows();
    }

    private void RebuildRows()
    {
        _rows.Clear();
        foreach (var group in _groups)
        {
            var items = _filter switch
            {
                "rec" => group.Items.Where(i => i.Recommended).ToList(),
                "low" => group.Items.Where(i => i.Risk == "low").ToList(),
                "notapplied" => group.Items.Where(i => i.Status == "not").ToList(),
                _ => group.Items.ToList()
            };
            if (items.Count == 0) continue;
            _rows.Add(group);
            foreach (var item in items) _rows.Add(item);
        }
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_init) return;
        UpdateSummary();
        SaveSelection();
    }

    private int _displayCount = -1;
    private System.Windows.Threading.DispatcherTimer? _countTimer;
    private int _countTarget;

    private void UpdateSummary()
    {
        var items = _groups.SelectMany(g => g.Items).ToList();
        var selected = items.Count(i => i.IsSelected);

        SelTotal.Text = Loc.F("/ {0} ayar", items.Count);
        var targetVal = items.Count == 0 ? 0 : 100.0 * selected / items.Count;
        SelBar.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty,
            new System.Windows.Media.Animation.DoubleAnimation(targetVal, TimeSpan.FromMilliseconds(280))
            { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } });

        AnimateCount(selected);

        var chosen = items.Where(i => i.IsSelected).ToList();
        AnimateText(LowCount, chosen.Count(i => i.Risk == "low"));
        AnimateText(MedCount, chosen.Count(i => i.Risk == "med"));
        AnimateText(HighCount, chosen.Count(i => i.Risk == "high"));
        AnimateText(RestartCount, chosen.Count(i => i.NeedsRestart));
    }

    private void AnimateCount(int target)
    {
        if (_displayCount < 0)
        {
            _displayCount = target;
            SelCount.Text = target.ToString();
            return;
        }
        _countTarget = target;
        if (_countTimer == null)
        {
            _countTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(18) };
            _countTimer.Tick += (_, _) =>
            {
                if (_displayCount == _countTarget) { _countTimer!.Stop(); return; }
                int step = Math.Max(1, (int)Math.Ceiling(Math.Abs(_countTarget - _displayCount) / 5.0));
                if (_displayCount < _countTarget) _displayCount = Math.Min(_countTarget, _displayCount + step);
                else _displayCount = Math.Max(_countTarget, _displayCount - step);
                SelCount.Text = _displayCount.ToString();
                if (_displayCount == _countTarget) _countTimer!.Stop();
            };
        }
        if (_displayCount != _countTarget) _countTimer.Start();
    }

    private static void AnimateText(System.Windows.Controls.TextBlock tb, int target)
    {
        // simple smooth step without extra timers per field
        if (!int.TryParse(tb.Text, out var current)) current = target;
        if (current == target) { tb.Text = target.ToString(); return; }
        // quick snap with bar already animated; keep it simple
        tb.Text = target.ToString();
    }

    private void SaveSelection()
    {
        App.Current.Settings.SelectedTweaks = _groups.SelectMany(g => g.Items)
            .Where(i => i.IsSelected)
            .Select(i => i.Id)
            .ToList();
        App.Current.SaveSettings();
    }

    private void SetSelection(Func<TweakItem, bool> selector)
    {
        foreach (var item in _groups.SelectMany(g => g.Items))
        {
            item.IsSelected = selector(item);
        }

        UpdateSummary();
        SaveSelection();
    }

    private void OnRecommendClick(object sender, RoutedEventArgs e) => SetSelection(i => i.Recommended);

    private void OnClearClick(object sender, RoutedEventArgs e) => SetSelection(_ => false);

    private void OnSelectAllClick(object sender, RoutedEventArgs e) => SetSelection(_ => true);

    private async void OnApplyClick(object sender, RoutedEventArgs e)
    {
        SaveSelection();
        var selected = _groups.SelectMany(g => g.Items).Where(i => i.IsSelected && i.IsApplicable).ToList();
        if (selected.Count == 0)
        {
            _shell.ShowToast(Loc.T("Önce en az bir ayar seç."));
            return;
        }

        var ok = await _shell.ConfirmAsync(
            Loc.T("Seçili ayarları uygula"),
            Loc.F("{0} ayar uygulanacak. Değişikliklerden önce yedek alınır. Bazı ayarlar yönetici izni veya yeniden başlatma isteyebilir.", selected.Count),
            Loc.T("Uygula"));
        if (!ok) return;

        var originalContent = ApplyBtn.Content;
        ApplyBtn.IsEnabled = false;
        ApplyBtn.Content = Loc.T("Uygulanıyor…");
        try
        {
        try { await Task.Run(() => BackupService.Create("before-apply")); } catch { /* best-effort backup */ }

        var applied = 0;
        var failed = 0;
        var skipped = 0;
        string? lastError = null;
        await Task.Run(() =>
        {
            foreach (var item in selected)
            {
                var r = TweakEngine.Apply(item.Id, enable: true);
                if (r.Skipped) skipped++;
                else if (r.Ok) applied++; else { failed++; lastError = r.Message; AppLog.Write($"Tweak {item.Id} failed: {r.Message}"); }
            }
        });

        await ProbeAllAsync();

        var restart = selected.Any(i => i.NeedsRestart);
        var msg = failed == 0
            ? Loc.F("{0} ayar uygulandı.", applied)
            : Loc.F("{0} ayar uygulandı, {1} başarısız. {2}", applied, failed, lastError ?? "");
        if (skipped > 0) msg += " " + Loc.F("{0} ayar bu sürümde desteklenmediği için atlandı.", skipped);
        if (restart) msg += " " + Loc.T("Bazı ayarlar için bilgisayarı yeniden başlatın.");
        _shell.ShowToast(msg, error: failed > 0);
        }
        finally
        {
            ApplyBtn.IsEnabled = true;
            ApplyBtn.Content = originalContent;
        }
    }

    private void OnProfileChecked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string tag }) return;
        if (!_init)
        {
            App.Current.Settings.Profile = tag;
            App.Current.SaveSettings();
        }
        ApplyProfileSupport(tag);
        if (!_init) { UpdateSummary(); SaveSelection(); }
    }

    private void ApplyProfileSupport(string profileKey)
    {
        foreach (var item in _groups.SelectMany(g => g.Items))
            item.IsApplicable = item.SupportsProfile(profileKey);
    }

    private void OnProfileApplyClick(object sender, RoutedEventArgs e) =>
        _shell.ShowToast(Loc.T("Profil seçimi kaydedildi. Uygulamak için üstteki Uygula butonunu kullan."));

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in FindVisualChildren<T>(child)) yield return nested;
        }
    }
}
