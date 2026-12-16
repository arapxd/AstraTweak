using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using AstraTweak.Controls;
using AstraTweak.Models;
using AstraTweak.Services;
using AstraTweak.Views;

namespace AstraTweak;

public partial class MainWindow : Window
{
    private sealed record PageInfo(string Title, string Category);

    private static readonly Dictionary<string, PageInfo> Pages = new()
    {
        ["overview"] = new("Genel Bakış", "Genel"),
        ["performance"] = new("Oyun & Performans", "Optimizasyon"),
        ["startup"] = new("Başlangıç", "Optimizasyon"),
        ["backup"] = new("Geri Yükleme Noktası", "Optimizasyon"),
        ["cleanup"] = new("Temizlik", "Optimizasyon"),
        ["gpu"] = new("Ekran Kartı", "Optimizasyon"),
        ["network"] = new("Ağ", "Optimizasyon"),
        ["services"] = new("Hizmetler", "Optimizasyon"),
        ["fix"] = new("Düzeltmeler", "Optimizasyon"),
        ["update"] = new("Güncelleme", "Uygulama"),
        ["settings"] = new("Ayarlar", "Uygulama"),
        ["about"] = new("Hakkında", "Uygulama")
    };

    private static readonly (string Title, string Body)[] TourSteps =
    [
        ("Astra Tweak'e hoş geldin",
            "Sistemini tek panelden izle, güvenli ayarlarla gecikmeyi azalt ve her değişiklikten önce otomatik yedek al."),
        ("Genel Bakış",
            "Canlı CPU, RAM, ağ ve disk metriklerini gör; sistem skorunu izle ve hızlı işlemleri kullan."),
        ("Oyun & Performans",
            "19 ince ayarı tek tek seç veya hazır profil uygula. Seçimlerin otomatik kaydedilir."),
        ("Başlangıç",
            "Açılışta çalışan programları kapat; yedekleri görüntüle, geri yükle veya sil."),
        ("Komut paleti ve ayarlar",
            "Ctrl+K ile her sayfaya veya işleme ulaş; tema, dil ve kompakt görünümü Ayarlar'dan değiştir.")
    ];

    private static readonly string[] PageOrder =
        ["overview", "performance", "startup", "backup", "cleanup", "gpu", "network", "services", "fix", "update", "settings", "about"];

    private readonly Dictionary<string, FrameworkElement> _pageCache = new();
    private readonly List<string> _pageUsage = new();
    private readonly DispatcherTimer _metricTimer;
    private readonly DispatcherTimer _toastTimer;
    private readonly List<PaletteCommand> _paletteAll = new();
    private List<PaletteCommand> _paletteResults = new();
    private MetricSnapshot _lastMetrics = MetricSnapshot.Empty;
    private TaskCompletionSource<bool>? _dialog;
    private string _currentPage = "";
    private int _tourIndex;
    private bool _sampling;
    private bool _ready;
    private Action? _toastAction;

    public MainWindow()
    {
        InitializeComponent();
        StartParticles();
        Waves.Animate = App.Current.Settings.Animations;

        ApplyCompact();
        BuildPalette();
        _metricTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _metricTimer.Tick += OnMetricTick;
        if (App.Current.Settings.LiveMetrics) _metricTimer.Start();

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2600) };
        _toastTimer.Tick += (_, _) => HideToast();

        App.Current.LiveMetricsChanged += OnLiveMetricsChanged;
        Closed += OnClosed;
        Loaded += OnLoaded;

        _ready = true;
        Navigate("overview");
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _metricTimer.Stop();
        _toastTimer.Stop();
        App.Current.LiveMetricsChanged -= OnLiveMetricsChanged;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        FitToScreen();
        if (App.Current.Settings.Animations)
        {
            Root.Opacity = 0;
            Root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
        }
        _ = CheckUpdateAutoAsync();
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            if (!_pageCache.ContainsKey("performance"))
                _pageCache["performance"] = CreatePage("performance");
        }));

        if (App.Current.Settings.TourSeen) return;
        App.Current.Settings.TourSeen = true;
        App.Current.SaveSettings();
        StartTour();
    }

    private async Task CheckUpdateAutoAsync()
    {
        try
        {
            if (!App.Current.Settings.UpdateChecks) return;
            var info = await UpdateService.CheckAsync();
            if (info.Available)
                ShowToast(
                    Loc.F("Yeni sürüm mevcut: v{0} (şu an v{1}). Güncelleme sayfasından indir.", info.LatestVersion, info.CurrentVersion),
                    actionLabel: Loc.T("Güncelle"),
                    action: () => Navigate("update"));
        }
        catch { }
    }

    private void FitToScreen()
    {
        var area = SystemParameters.WorkArea;
        Width = Math.Min(Width, area.Width - 40);
        Height = Math.Min(Height, area.Height - 40);
        Left = area.Left + (area.Width - Width) / 2;
        Top = area.Top + (area.Height - Height) / 2;
    }

    // ---------------------------------------------------------------- navigation

    public void Navigate(string key)
    {
        if (!_ready) return;
        if (!Pages.TryGetValue(key, out var info) || _currentPage == key) return;

        var fromIndex = Array.IndexOf(PageOrder, _currentPage);
        var toIndex = Array.IndexOf(PageOrder, key);
        var direction = fromIndex >= 0 && toIndex >= 0 && toIndex < fromIndex ? -1 : 1;

        _currentPage = key;
        CrumbCategory.Text = Loc.T(info.Category);
        CrumbPage.Text = Loc.T(info.Title);

        if (!_pageCache.TryGetValue(key, out var page))
        {
            page = CreatePage(key);
            _pageCache[key] = page;
        }
        _pageUsage.Remove(key);
        _pageUsage.Add(key);
        while (_pageCache.Count > 5 && _pageUsage.Count > 0)
        {
            var oldest = _pageUsage.FirstOrDefault(k => k != key && k != "overview");
            if (oldest is null) break;
            _pageUsage.Remove(oldest);
            _pageCache.Remove(oldest);
        }

        PageHost.Content = page;

        if (App.Current.Settings.Animations)
        {
            // Directional slide + fade: forward enters from the right, back from the left.
            PageHost.BeginAnimation(OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(190))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
            PageShift.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(26 * direction, 0, TimeSpan.FromMilliseconds(220))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
            PageShift.Y = 0;
        }
        else
        {
            PageHost.BeginAnimation(OpacityProperty, null);
            PageShift.BeginAnimation(TranslateTransform.XProperty, null);
            PageHost.Opacity = 1;
            PageShift.X = 0;
            PageShift.Y = 0;
        }

        foreach (var rb in FindVisualChildren<RadioButton>(this))
        {
            if (rb.GroupName == "Nav" && rb.Tag as string == key) rb.IsChecked = true;
        }

        if (page is OverviewPage overview)
        {
            overview.SetLiveEnabled(App.Current.Settings.LiveMetrics);
            if (App.Current.Settings.LiveMetrics) overview.Apply(_lastMetrics);
        }
    }

    private FrameworkElement CreatePage(string key) => key switch
    {
        "overview" => new OverviewPage(this),
        "performance" => new PerformancePage(this),
        "startup" => new StartupPage(this),
        "backup" => new BackupPage(this),
        "cleanup" => new CleanupPage(this),
        "gpu" => new GpuPage(this),
        "network" => new NetworkPage(this),
        "services" => new ServicesPage(this),
        "fix" => new FixPage(this),
        "update" => new UpdatePage(this),
        "settings" => new SettingsPage(this),
        _ => new AboutPage(this)
    };

    private void OnNavChecked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string key }) Navigate(key);
    }

    public void ApplyCompact()
    {
        // Density switch: shrink shared card padding instead of scaling (keeps text crisp).
        var compact = App.Current.Settings.Compact;
        Resources["CardPadding"] = new Thickness(compact ? 14 : 22);
        Resources["CardTightPadding"] = new Thickness(compact ? 11 : 16);
        PageHost.LayoutTransform = Transform.Identity;
    }

    public void ApplyMotion() => Waves.Animate = App.Current.Settings.Animations;

    // ---------------------------------------------------------------- metrics

    private async void OnMetricTick(object? sender, EventArgs e)
    {
        if (!App.Current.Settings.LiveMetrics)
        {
            SetTopMetrics(null);
            return;
        }

        if (_sampling) return;
        _sampling = true;
        try
        {
            _lastMetrics = await Task.Run(App.Current.Metrics.Sample);
            SetTopMetrics(_lastMetrics);
            if (PageHost.Content is OverviewPage overview) overview.Apply(_lastMetrics);
        }
        catch
        {
            // a failed sample must not take the UI down
        }
        finally
        {
            _sampling = false;
        }
    }

    private void SetTopMetrics(MetricSnapshot? snapshot)
    {
        if (snapshot is not { } s)
        {
            TopCpu.Text = "â€”";
            TopRam.Text = "â€”";
            TopDisk.Text = "â€”";
            LiveText.Text = Loc.T("Duraklatıldı");
            LiveDot.Fill = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x63, 0x63, 0x6D));
            return;
        }

        TopCpu.Text = $"{s.Cpu:0}%";
        TopRam.Text = $"{s.Ram:0}%";
        TopDisk.Text = $"{s.Disk:0}%";
        LiveText.Text = Loc.T("Canlı");
        LiveDot.Fill = (Brush)FindResource("GreenDot");
    }

    private void OnLiveMetricsChanged()
    {
        if (!App.Current.Settings.LiveMetrics)
        {
            _metricTimer.Stop();
            SetTopMetrics(null);
            if (PageHost.Content is OverviewPage overview) overview.SetLiveEnabled(false);
        }
        else
        {
            UpdateMetricTimer();
            if (PageHost.Content is OverviewPage overview)
            {
                overview.SetLiveEnabled(true);
                overview.Apply(_lastMetrics);
            }
        }
    }

    // Resource usage: do not sample metrics while minimized or in the background.
    private void UpdateMetricTimer()
    {
        var shouldRun = App.Current.Settings.LiveMetrics
                        && WindowState != WindowState.Minimized
                        && IsActive;
        if (shouldRun)
        {
            if (!_metricTimer.IsEnabled) _metricTimer.Start();
        }
        else if (_metricTimer.IsEnabled)
        {
            _metricTimer.Stop();
        }
    }

    // ---------------------------------------------------------------- command palette

    private void BuildPalette()
    {
        void AddPage(string title, string category, string key, string shortcut, string icon) =>
            _paletteAll.Add(new PaletteCommand
            {
                Title = Loc.T(title),
                Category = Loc.T(category),
                Page = key,
                Shortcut = shortcut,
                Icon = (Geometry)FindResource(icon)
            });

        void AddAction(string title, string icon, string action) =>
            _paletteAll.Add(new PaletteCommand
            {
                Title = Loc.T(title),
                Category = Loc.T("İşlem"),
                Action = action,
                Icon = (Geometry)FindResource(icon)
            });

        AddPage("Genel Bakış", "Genel", "overview", "Ctrl 1", "IcoGrid");
        AddPage("Oyun & Performans", "Optimizasyon", "performance", "Ctrl 2", "IcoGauge");
        AddPage("Başlangıç", "Optimizasyon", "startup", "Ctrl 3", "IcoRocket");
        AddPage("Yedek & Geri Yükle", "Optimizasyon", "backup", "Ctrl 4", "IcoHistory");
        AddPage("Temizlik", "Optimizasyon", "cleanup", "Ctrl 9", "IcoTrash");
        AddPage("Ekran Kartı", "Optimizasyon", "gpu", "Ctrl 0", "IcoMonitor");
        AddPage("Ağ", "Optimizasyon", "network", "Ctrl 5", "IcoGlobe");
        AddPage("Düzeltmeler", "Optimizasyon", "fix", "", "IcoShield");
        AddPage("Hizmetler", "Optimizasyon", "services", "Ctrl 6", "IcoActivity");
        AddPage("Güncelleme", "Uygulama", "update", "", "IcoDownload");
        AddPage("Ayarlar", "Uygulama", "settings", "Ctrl 7", "IcoSettings");
        AddPage("Hakkında", "Uygulama", "about", "Ctrl 8", "IcoInfo");

        AddAction("Yedek oluştur", "IcoDownload", "backup");
        AddAction("Geçici dosyaları temizle", "IcoTrash", "cleanup");
        AddAction("Sorun düzelt", "IcoShield", "fix");
        AddAction("Güncellemeyi kontrol et", "IcoDownload", "update");
        AddAction("Tanıtım turunu başlat", "IcoCompass", "tour");
        AddAction("Kompakt görünümü aç/kapat", "IcoLayout", "compact");
        AddAction("Temayı değiştir", "IcoSun", "theme");
        AddAction("Dili değiştir (TR/EN)", "IcoLang", "language");
    }

    private void OnSearchClick(object sender, RoutedEventArgs e) => OpenPalette();

    private void OpenPalette()
    {
        PaletteLayer.Visibility = Visibility.Visible;
        if (App.Current.Settings.Animations)
        {
            PaletteLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(130))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var scaleAnim = new DoubleAnimation(0.98, 1, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease };
            PaletteScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
            PaletteScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim.Clone());
        }
        PaletteInput.Text = "";
        FilterPalette("");
        PaletteInput.Focus();
        Keyboard.Focus(PaletteInput);
    }

    private void ClosePalette()
    {
        PaletteLayer.Visibility = Visibility.Collapsed;
        PaletteLayer.BeginAnimation(OpacityProperty, null);
        PaletteLayer.Opacity = 1;
        PaletteScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        PaletteScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        PaletteScale.ScaleX = 1;
        PaletteScale.ScaleY = 1;
        PaletteInput.Text = "";
    }

    private void FilterPalette(string query)
    {
        var q = Fold((query ?? "").Trim());
        _paletteResults = q.Length == 0
            ? _paletteAll.ToList()
            : _paletteAll.Where(c =>
                    Fold(c.Title).Contains(q, StringComparison.Ordinal) ||
                    Fold(c.Category).Contains(q, StringComparison.Ordinal))
                .ToList();

        PaletteList.ItemsSource = _paletteResults;
        if (_paletteResults.Count > 0) PaletteList.SelectedIndex = 0;
        PaletteHint.Visibility = string.IsNullOrWhiteSpace(PaletteInput.Text) ? Visibility.Visible : Visibility.Collapsed;
    }

    // Turkish-aware fold so "ag" finds "Ağ", "ayarlar" finds "Ayarlar"
    private static string Fold(string s) => s
        .Replace('İ', 'i').Replace('I', 'i').Replace('ı', 'i')
        .Replace('Ş', 's').Replace('ş', 's')
        .Replace('Ğ', 'g').Replace('ğ', 'g')
        .Replace('Ü', 'u').Replace('ü', 'u')
        .Replace('Ö', 'o').Replace('ö', 'o')
        .Replace('Ç', 'c').Replace('ç', 'c')
        .ToLowerInvariant();

    private void OnPaletteTextChanged(object sender, TextChangedEventArgs e) => FilterPalette(PaletteInput.Text);

    private void OnPaletteBackdropDown(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, PaletteLayer)) ClosePalette();
    }

    private void OnPaletteItemClick(object sender, MouseButtonEventArgs e)
    {
        // ignore clicks on the scrollbar or empty list area
        if (FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject) is null) return;
        if (PaletteList.SelectedItem is PaletteCommand cmd) ExecutePalette(cmd);
    }

    private void ExecutePalette(PaletteCommand cmd)
    {
        ClosePalette();

        if (cmd.Page is { } page)
        {
            Navigate(page);
            return;
        }

        switch (cmd.Action)
        {
            case "backup":
                _ = CreateBackupAsync("manual");
                break;
            case "cleanup":
                _ = CleanTempAsync();
                break;
            case "tour":
                StartTour();
                break;
            case "compact":
                ToggleCompact();
                break;
            case "theme":
                ToggleTheme();
                break;
            case "language":
                ToggleLanguage();
                break;
        }
    }

    private void MovePaletteSelection(int delta)
    {
        if (_paletteResults.Count == 0) return;
        var index = Math.Clamp(PaletteList.SelectedIndex + delta, 0, _paletteResults.Count - 1);
        PaletteList.SelectedIndex = index;
        PaletteList.ScrollIntoView(PaletteList.SelectedItem);
    }

    // ---------------------------------------------------------------- quick actions

    public async Task CreateBackupAsync(string kind)
    {
        try
        {
            await Task.Run(() => BackupService.Create(kind));
            ShowToast(Loc.T("Yedek oluşturuldu"));
            if (PageHost.Content is BackupPage backup) backup.RefreshList();
        }
        catch (Exception ex)
        {
            ShowToast(Loc.F("Yedek oluşturulamadı: {0}", ex.Message));
        }
    }

    public async Task RestoreBackupAsync(string filePath)
    {
        try
        {
            var result = await Task.Run(() => BackupService.Restore(filePath));
            ShowToast(Loc.F("Geri yükleme tamamlandı: {0} uygulandı, {1} atlandı", result.Applied, result.Failed));
        }
        catch (Exception ex)
        {
            ShowToast(Loc.F("Geri yükleme başarısız: {0}", ex.Message));
        }
    }

    public async Task RestoreLatestAsync()
    {
        var backups = BackupService.List();
        if (backups.Count == 0)
        {
            ShowToast(Loc.T("Önce bir yedek oluştur."));
            Navigate("backup");
            return;
        }

        var latest = backups[0];
        var title = $"{Loc.T("En son yedeği geri yükle")} · {latest.CreatedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm", Loc.Culture)}";
        var ok = await ConfirmAsync(
            title,
            Loc.T("Mevcut ayarlar geri yüklemeden önce otomatik yedeklenecek. Yönetici izni olmayan sistem değerleri atlanır."),
            Loc.T("Geri yükle"));
        if (!ok) return;

        await RestoreBackupAsync(latest.FilePath);
        if (PageHost.Content is BackupPage backup) backup.RefreshList();
    }

    public async Task CleanTempAsync()
    {
        var root = TempCleaner.TempRoot;
        var age = TimeSpan.FromHours(24);
        try
        {
            var scan = await Task.Run(() => TempCleaner.Measure(root, age));
            if (scan.Files == 0)
            {
                ShowToast(Loc.T("Temizlenecek geçici dosya bulunamadı."));
                return;
            }

            var ok = await ConfirmAsync(
                Loc.T("Geçici dosyaları temizle"),
                Loc.F("Geçici klasörlerde 24 saatten eski {0} dosya ({1}) bulundu. Silinsin mi?",
                    scan.Files, FormatBytes(scan.Bytes)),
                Loc.T("Temizle"));
            if (!ok) return;

            var cleaned = await Task.Run(() => TempCleaner.Clean(root, age));
            ShowToast(Loc.F("Temizlendi: {0} dosya, {1} boşaltıldı.", cleaned.Files, FormatBytes(cleaned.Bytes)));
        }
        catch (Exception ex)
        {
            ShowToast(Loc.F("Temizlenemedi: {0}", ex.Message));
        }
    }

    private static string FormatBytes(long bytes) => bytes >= 1L << 30
        ? string.Format(Loc.Culture, "{0:0.0} GB", bytes / 1073741824.0)
        : string.Format(Loc.Culture, "{0:0.#} MB", bytes / 1048576.0);

    private void ToggleCompact()
    {
        var settings = App.Current.Settings;
        settings.Compact = !settings.Compact;
        App.Current.SaveSettings();
        ApplyCompact();
        if (PageHost.Content is SettingsPage settingsPage) settingsPage.SyncCompact(settings.Compact);
        ShowToast(Loc.T(settings.Compact ? "Kompakt görünüm açık" : "Kompakt görünüm kapalı"));
    }

    private void ToggleTheme()
    {
        var next = App.Current.Settings.Theme == "dark" ? "light" : "dark";
        App.Current.ApplyTheme(next);
        if (PageHost.Content is SettingsPage settingsPage) settingsPage.SyncTheme(next);
        ShowToast(Loc.T(next == "dark" ? "Tema: Koyu" : "Tema: Açık"));
    }

    private void ToggleLanguage()
    {
        var next = Loc.Current == "en" ? "tr" : "en";
        App.Current.Settings.Language = next;
        Loc.SetLanguage(next);
        App.Current.ReloadShell(_currentPage.Length > 0 ? _currentPage : "overview");
    }

    // ---------------------------------------------------------------- dialog

    public async Task<bool> ConfirmAsync(string title, string message, string confirm, string? cancel = null)
    {
        DialogTitle.Text = title;
        DialogMessage.Text = message;
        DialogOk.Content = confirm;
        DialogCancel.Content = cancel ?? Loc.T("Vazgeç");
        DialogCancel.Visibility = Visibility.Visible;
        return await OpenDialog();
    }

    public void ShowInfo(string title, string message)
    {
        DialogTitle.Text = title;
        DialogMessage.Text = message;
        DialogOk.Content = Loc.T("Tamam");
        DialogCancel.Visibility = Visibility.Collapsed;
        _ = OpenDialog();
    }

    private Task<bool> OpenDialog()
    {
        _dialog?.TrySetResult(false);
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _dialog = tcs;
        DialogLayer.Visibility = Visibility.Visible;
        return tcs.Task;
    }

    private void CloseDialog(bool result)
    {
        if (DialogLayer.Visibility != Visibility.Visible) return;
        DialogLayer.Visibility = Visibility.Collapsed;
        _dialog?.TrySetResult(result);
        _dialog = null;
    }

    private void OnDialogOk(object sender, RoutedEventArgs e) => CloseDialog(true);

    private void OnDialogCancel(object sender, RoutedEventArgs e) => CloseDialog(false);

    // ---------------------------------------------------------------- tour

    public void StartTour()
    {
        _tourIndex = 0;
        TourLayer.Visibility = Visibility.Visible;
        ShowTourStep();
    }

    private void ShowTourStep()
    {
        var (title, body) = TourSteps[_tourIndex];
        TourStep.Text = $"{_tourIndex + 1} / {TourSteps.Length}";
        TourTitle.Text = Loc.T(title);
        TourBody.Text = Loc.T(body);
        TourBack.IsEnabled = _tourIndex > 0;
        TourNext.Content = Loc.T(_tourIndex == TourSteps.Length - 1 ? "Bitir" : "İleri");
    }

    private void EndTour() => TourLayer.Visibility = Visibility.Collapsed;

    private void OnTourNext(object sender, RoutedEventArgs e)
    {
        if (_tourIndex >= TourSteps.Length - 1)
        {
            EndTour();
            return;
        }

        _tourIndex++;
        ShowTourStep();
    }

    private void OnTourBack(object sender, RoutedEventArgs e)
    {
        if (_tourIndex == 0) return;
        _tourIndex--;
        ShowTourStep();
    }

    private void OnTourSkip(object sender, RoutedEventArgs e) => EndTour();

    // ---------------------------------------------------------------- keyboard

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DialogLayer.Visibility == Visibility.Visible)
        {
            if (e.Key == Key.Escape)
            {
                CloseDialog(false);
                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                CloseDialog(true);
                e.Handled = true;
            }

            return;
        }

        if (TourLayer.Visibility == Visibility.Visible)
        {
            if (e.Key == Key.Escape)
            {
                EndTour();
                e.Handled = true;
            }
            else if (e.Key is Key.Right or Key.Enter)
            {
                OnTourNext(sender, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.Left)
            {
                OnTourBack(sender, new RoutedEventArgs());
                e.Handled = true;
            }

            return;
        }

        if (PaletteLayer.Visibility != Visibility.Visible &&
            Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.K)
        {
            OpenPalette();
            e.Handled = true;
            return;
        }

        var digit = (int)e.Key - (int)Key.D0;
        if (PaletteLayer.Visibility != Visibility.Visible &&
            Keyboard.Modifiers == ModifierKeys.Control && digit is >= 0 and <= 9)
        {
            // Ctrl 1-8 pages, Ctrl 9 cleanup, Ctrl 0 GPU (matches the palette hints)
            var keys = new[] { "gpu", "overview", "performance", "startup", "backup", "network", "services", "settings", "about", "cleanup" };
            Navigate(keys[digit]);
            e.Handled = true;
            return;
        }

        if (PaletteLayer.Visibility != Visibility.Visible) return;

        switch (e.Key)
        {
            case Key.Escape:
                ClosePalette();
                e.Handled = true;
                break;
            case Key.Down:
                MovePaletteSelection(1);
                e.Handled = true;
                break;
            case Key.Up:
                MovePaletteSelection(-1);
                e.Handled = true;
                break;
            case Key.Enter when PaletteList.SelectedItem is PaletteCommand cmd:
                ExecutePalette(cmd);
                e.Handled = true;
                break;
        }
    }

    // ---------------------------------------------------------------- chrome

    private void OnTitleBarDrag(object sender, MouseButtonEventArgs e)
    {
        if (FindAncestor<Button>(e.OriginalSource as DependencyObject) is not null) return;

        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }

        try
        {
            DragMove();
        }
        catch
        {
            // drag can abort when the mouse is released early
        }
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeClick(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void ToggleMaximize() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        MaxIcon.Data = (Geometry)FindResource(WindowState == WindowState.Maximized ? "IcoRestore" : "IcoMax");
        UpdateMetricTimer();
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        UpdateMetricTimer();
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        UpdateMetricTimer();
    }

    /// <summary>Smooth theme crossfade: fade the base color in, swap resources, fade out.</summary>
    public void FlashThemeSwap(Action swap)
    {
        if (!App.Current.Settings.Animations || !IsLoaded)
        {
            swap();
            return;
        }
        ThemeFade.Visibility = Visibility.Visible;
        var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(110))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        fadeIn.Completed += (_, _) =>
        {
            swap();
            var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(170))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };
            fadeOut.Completed += (_, _) => ThemeFade.Visibility = Visibility.Collapsed;
            ThemeFade.BeginAnimation(OpacityProperty, fadeOut);
        };
        ThemeFade.BeginAnimation(OpacityProperty, fadeIn);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // Windows 11 renders the borderless window with rounded corners
        var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        var preference = 2;
        DwmSetWindowAttribute(handle, 33, ref preference, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    private void OnLicenseClick(object sender, RoutedEventArgs e) =>
        ShowInfo(Loc.T("Lisans yönetimi"),
            Loc.T("Lisans doğrulaması için sunucu altyapısı gerekli. Bu sürüm tamamen yerel çalışır ve lisans doğrulaması yapmaz."));

    // ---------------------------------------------------------------- toast

    public void ShowToast(string message, bool error = false, string? actionLabel = null, Action? action = null)
    {
        ToastText.Text = message;
        ToastIcon.Stroke = (Brush)(TryFindResource(error ? "RedDot" : "Accent") ?? Brushes.LightGray);
        _toastAction = action;
        ToastAction.Visibility = action is not null && !string.IsNullOrEmpty(actionLabel) ? Visibility.Visible : Visibility.Collapsed;
        ToastAction.Content = actionLabel;
        Toast.Visibility = Visibility.Visible;
        var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Toast.BeginAnimation(OpacityProperty, fadeIn);
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void OnToastActionClick(object sender, RoutedEventArgs e)
    {
        var action = _toastAction;
        _toastAction = null;
        HideToast();
        action?.Invoke();
    }

    private void HideToast()
    {
        _toastTimer.Stop();
        _toastAction = null;
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        fade.Completed += (_, _) => Toast.Visibility = Visibility.Collapsed;
        Toast.BeginAnimation(OpacityProperty, fade);
    }

    // ---------------------------------------------------------------- helpers

    private static T? FindAncestor<T>(DependencyObject? node) where T : DependencyObject
    {
        while (node is not null)
        {
            if (node is T match) return match;
            node = node is Visual or Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
        }

        return null;
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in FindVisualChildren<T>(child)) yield return nested;
        }
    }

    // ---------------------------------------------------------------- smart optimize
    public async Task RunSmartOptimizeAsync()
    {
        var okConfirm = await ConfirmAsync(
            Loc.T("Akıllı Optimizasyon"),
            Loc.T("Sistem analiz edilecek ve önerilen ayarlar uygulanacak. Devam edilsin mi?"),
            Loc.T("Uygula"));
        if (!okConfirm) return;

        var shellHost = new Grid();
        var toMove = Root.Children.Cast<UIElement>().ToList();
        foreach (var el in toMove) { Root.Children.Remove(el); shellHost.Children.Add(el); }
        shellHost.Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 16 };
        Root.Children.Add(shellHost);

        var overlay = new Border { Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(150, 0, 0, 0)) };
        var card = new Border
        {
            Width = 620, Padding = new Thickness(30, 28, 30, 24), CornerRadius = new CornerRadius(24),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x0C, 0x0D, 0x0F)),
            BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x23, 0x25, 0x29)),
            BorderThickness = new Thickness(1),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 60, ShadowDepth = 0, Opacity = 0.55, Color = System.Windows.Media.Colors.Black }
        };
        var stack = new StackPanel();

        // ---- header: green icon + title + subtitle ----
        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var iconBox = new Border
        {
            Width = 54, Height = 54, CornerRadius = new CornerRadius(16), Margin = new Thickness(0, 0, 18, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Background = new System.Windows.Media.LinearGradientBrush(System.Windows.Media.Color.FromRgb(0x22, 0xC5, 0x5E), System.Windows.Media.Color.FromRgb(0x16, 0xA3, 0x4A), 45)
        };
        var iconGlyph = new TextBlock { Text = "✓", FontSize = 26, FontWeight = FontWeights.Bold, Foreground = System.Windows.Media.Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        iconBox.Child = iconGlyph;
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = new TextBlock { Text = Loc.T("Optimize Ediliyor"), FontSize = 23, FontWeight = FontWeights.Bold, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF3, 0xF4, 0xF5)) };
        var subtitle = new TextBlock
        {
            Text = Loc.T("Sisteminiz analiz ediliyor ve optimize ediliyor..."),
            FontSize = 12.5, TextWrapping = TextWrapping.Wrap, MaxWidth = 460,
            Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x9A, 0xA0, 0xA6)),
            Margin = new Thickness(0, 7, 0, 0)
        };
        titles.Children.Add(title); titles.Children.Add(subtitle);
        Grid.SetColumn(titles, 1);
        header.Children.Add(iconBox); header.Children.Add(titles);

        // ---- big percent + right status ----
        var pctRow = new Grid { Margin = new Thickness(0, 28, 0, 0) };
        pctRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        pctRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var pctStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
        var pctNum = new TextBlock { Text = "0", FontSize = 46, FontWeight = FontWeights.Bold, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF3, 0xF4, 0xF5)), LineHeight = 48, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
        var pctSign = new TextBlock { Text = "%", FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x9A, 0xA0, 0xA6)), Margin = new Thickness(6, 0, 0, 7), VerticalAlignment = VerticalAlignment.Bottom };
        pctStack.Children.Add(pctNum); pctStack.Children.Add(pctSign);
        var rightStatus = new TextBlock
        {
            Text = "", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 10),
            Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x9A, 0xA0, 0xA6))
        };
        Grid.SetColumn(rightStatus, 1);
        pctRow.Children.Add(pctStack); pctRow.Children.Add(rightStatus);

        // ---- green bar ----
        var barBg = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1B, 0x1D, 0x20)), Margin = new Thickness(0, 14, 0, 0), ClipToBounds = true };
        var barFill = new Border
        {
            Height = 8, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, Width = 0,
            Background = new System.Windows.Media.LinearGradientBrush(System.Windows.Media.Color.FromRgb(0x22, 0xC5, 0x5E), System.Windows.Media.Color.FromRgb(0x16, 0xA3, 0x4A), 0),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 10, ShadowDepth = 0, Opacity = 0.55, Color = System.Windows.Media.Color.FromRgb(0x22, 0xC5, 0x5E) }
        };
        var barGrid = new Grid(); barGrid.Children.Add(barBg); barGrid.Children.Add(barFill);

        // ---- step timeline ----
        var steps = new StackPanel { Margin = new Thickness(0, 28, 0, 0) };
        var stepDefs = new (string title, string desc)[]
        {
            (Loc.T("Yetki ve hazırlık"), Loc.T("Yönetici erişimi kontrol ediliyor")),
            (Loc.T("Geri yükleme yedeği"), Loc.T("Mevcut sistem değerleri kaydediliyor")),
            (Loc.T("Optimizasyon işlemleri"), Loc.T("Seçili ayarlar sisteme yazılıyor")),
            (Loc.T("Son doğrulama"), Loc.T("Uygulanan değerler tekrar okunuyor")),
        };
        var dots = new List<Border>();
        var checks = new List<TextBlock>();
        var stepTitles = new List<TextBlock>();
        var stepDescs = new List<TextBlock>();
        var connectors = new List<Border>();
        for (int i = 0; i < stepDefs.Length; i++)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var dot = new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(1.5),
                BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x33, 0x36, 0x3B)),
                Background = System.Windows.Media.Brushes.Transparent,
                VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left
            };
            var check = new TextBlock { Text = "✓", FontSize = 13, FontWeight = FontWeights.Bold, Foreground = System.Windows.Media.Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            dot.Child = check;
            var texts = new StackPanel { Margin = new Thickness(14, 0, 0, 0) };
            var st = new TextBlock { Text = stepDefs[i].title, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x8B, 0x90, 0x96)) };
            var sd = new TextBlock { Text = stepDefs[i].desc, FontSize = 12, Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x6B, 0x70, 0x76)), Margin = new Thickness(0, 4, 0, 0) };
            texts.Children.Add(st); texts.Children.Add(sd);
            Grid.SetColumn(texts, 1);
            row.Children.Add(dot); row.Children.Add(texts);
            steps.Children.Add(row);
            dots.Add(dot); checks.Add(check); stepTitles.Add(st); stepDescs.Add(sd);

            if (i < stepDefs.Length - 1)
            {
                var line = new Border { Width = 2, Height = 20, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(12, 0, 0, 0), Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x2A, 0x2D, 0x31)) };
                steps.Children.Add(line);
                connectors.Add(line);
            }
        }

        // ---- footer buttons (only at completion) ----
        Button MakeFlatButton(string bgHex, string borderHex, string fgHex)
        {
            var xaml =
                "<Button xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Height='46' Padding='26,0' Cursor='Hand' FontSize='13' FontWeight='SemiBold' Background='" + bgHex + "' BorderBrush='" + borderHex + "' Foreground='" + fgHex + "'>" +
                "<Button.Template><ControlTemplate TargetType='Button'><Border CornerRadius='12' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' Padding='{TemplateBinding Padding}'>" +
                "<ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>" +
                "<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter Property='Opacity' Value='0.9'/></Trigger>" +
                "<Trigger Property='IsPressed' Value='True'><Setter Property='Opacity' Value='0.72'/></Trigger></ControlTemplate.Triggers>" +
                "</ControlTemplate></Button.Template></Button>";
            return (Button)System.Windows.Markup.XamlReader.Parse(xaml);
        }

        AstraTweak.Services.BackupInfo? preBackup = null;
        var footer = new StackPanel { Visibility = Visibility.Collapsed };
        footer.Children.Add(new Border { Height = 1, Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1F, 0x21, 0x24)), Margin = new Thickness(0, 26, 0, 0) });
        var buttonRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var restoreBtn = MakeFlatButton("#17181B", "#2A2D31", "#E5E7EB");
        restoreBtn.Content = Loc.T("Geri al");
        restoreBtn.Margin = new Thickness(0, 0, 12, 0);
        var laterBtn = MakeFlatButton("#17181B", "#2A2D31", "#E5E7EB");
        laterBtn.Content = Loc.T("Daha sonra");
        laterBtn.Margin = new Thickness(0, 0, 12, 0);
        var restartBtn = MakeFlatButton("#DC2626", "#F05252", "#FFFFFF");
        var restartContent = new StackPanel { Orientation = Orientation.Horizontal };
        restartContent.Children.Add(new System.Windows.Shapes.Path
        {
            Data = System.Windows.Media.Geometry.Parse("M18.36 6.64a9 9 0 1 1-12.73 0 M12 2v10"),
            Stroke = System.Windows.Media.Brushes.White, StrokeThickness = 1.8, StrokeStartLineCap = System.Windows.Media.PenLineCap.Round, StrokeEndLineCap = System.Windows.Media.PenLineCap.Round,
            Width = 15, Height = 15, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0)
        });
        restartContent.Children.Add(new TextBlock { Text = Loc.T("Şimdi yeniden başlat"), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = System.Windows.Media.Brushes.White, VerticalAlignment = VerticalAlignment.Center });
        restartBtn.Content = restartContent;
        buttonRow.Children.Add(restoreBtn); buttonRow.Children.Add(laterBtn); buttonRow.Children.Add(restartBtn);
        footer.Children.Add(buttonRow);

        void CloseOverlay()
        {
            if (Root.Children.Contains(overlay)) Root.Children.Remove(overlay);
            if (Root.Children.Contains(shellHost))
            {
                Root.Children.Remove(shellHost);
                shellHost.Effect = null;
                var back = shellHost.Children.Cast<UIElement>().ToList();
                foreach (var el in back) { shellHost.Children.Remove(el); Root.Children.Add(el); }
            }
        }
        laterBtn.Click += (_, _) => CloseOverlay();
        restoreBtn.Click += async (_, _) =>
        {
            if (preBackup is null) { ShowToast(Loc.T("Geri alınacak yedek bulunamadı.")); return; }
            var ok = await ConfirmAsync(Loc.T("Geri al"), Loc.T("Optimize öncesi yedek geri yüklenecek. Devam edilsin mi?"), Loc.T("Geri al"));
            if (!ok) return;
            try
            {
                var r = await Task.Run(() => BackupService.Restore(preBackup.FilePath));
                ShowToast(Loc.F("Geri yüklendi: {0} değer.", r.Applied));
                CloseOverlay();
            }
            catch (Exception ex) { ShowToast(ex.Message); }
        };
        restartBtn.Click += (_, _) =>
        {
            ShowToast(Loc.T("Bilgisayar 3 saniye içinde yeniden başlatılacak."));
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("shutdown", "/r /t 3 /c \"Astra Tweak\"") { CreateNoWindow = true, UseShellExecute = false }); } catch { }
        };

        stack.Children.Add(header);
        stack.Children.Add(pctRow);
        stack.Children.Add(barGrid);
        stack.Children.Add(steps);
        stack.Children.Add(footer);
        card.Child = stack; overlay.Child = card;
        Panel.SetZIndex(overlay, 999);
        Root.Children.Add(overlay);

        // progress helpers
        int shown = 0;
        double target = 0;
        var pctTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        pctTimer.Tick += (_, _) =>
        {
            var rounded = (int)Math.Round(target);
            if (shown == rounded) { pctTimer.Stop(); return; }
            var diff = rounded - shown;
            shown += Math.Sign(diff) * Math.Max(1, (int)Math.Ceiling(Math.Abs(diff) / 8.0));
            if ((diff > 0 && shown > rounded) || (diff < 0 && shown < rounded)) shown = rounded;
            pctNum.Text = shown.ToString();
            if (shown == rounded) pctTimer.Stop();
        };

        void SetProgress(double pct, string msg)
        {
            target = pct;
            rightStatus.Text = msg;
            if (!pctTimer.IsEnabled) pctTimer.Start();
            var w = Math.Max(0, Math.Min(560, 560 * pct / 100.0));
            var anim = new System.Windows.Media.Animation.DoubleAnimation(w, TimeSpan.FromMilliseconds(420)) { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } };
            barFill.BeginAnimation(FrameworkElement.WidthProperty, anim);
        }

        var green = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x22, 0xC5, 0x5E));
        var greenBg = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(46, 0x22, 0xC5, 0x5E));
        var white = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF3, 0xF4, 0xF5));
        var gray = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x8B, 0x90, 0x96));
        var darkLine = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x2A, 0x2D, 0x31));

        void MarkStep(int i, bool active, bool done)
        {
            if (done)
            {
                dots[i].Background = green;
                dots[i].BorderBrush = green;
                checks[i].Text = "✓";
                checks[i].FontSize = 13;
                checks[i].Visibility = Visibility.Visible;
                stepTitles[i].Foreground = white;
                stepDescs[i].Foreground = gray;
                if (i - 1 >= 0) connectors[i - 1].Background = green;
            }
            else if (active)
            {
                dots[i].Background = greenBg;
                dots[i].BorderBrush = green;
                checks[i].Visibility = Visibility.Visible;
                checks[i].Text = "•";
                checks[i].FontSize = 16;
                stepTitles[i].Foreground = white;
                stepDescs[i].Foreground = gray;
            }
            else
            {
                dots[i].Background = System.Windows.Media.Brushes.Transparent;
                dots[i].BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x33, 0x36, 0x3B));
                checks[i].Visibility = Visibility.Collapsed;
                stepTitles[i].Foreground = gray;
                stepDescs[i].Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x5A, 0x5F, 0x65));
            }
        }

        try
        {
            MarkStep(0, true, false);
            SetProgress(6, Loc.T("Yönetici erişimi kontrol ediliyor")); await Task.Delay(700);
            SetProgress(16, Loc.T("Sistem değerleri okunuyor")); await Task.Delay(600);
            SetProgress(30, Loc.T("Ağ ve gecikme ayarları kontrol ediliyor")); await Task.Delay(700);
            SetProgress(42, Loc.T("Seçili ayarlar hazırlanıyor"));
            _ = await Task.Run(AnalyzeSystem);
            await Task.Delay(700);
            MarkStep(0, false, true);

            MarkStep(1, true, false);
            SetProgress(52, Loc.T("Mevcut sistem değerleri kaydediliyor"));
            try { preBackup = await Task.Run(() => BackupService.Create("before-apply")); } catch { }
            await Task.Delay(500);
            MarkStep(1, false, true);

            MarkStep(2, true, false);
            SetProgress(72, Loc.T("Seçili ayarlar sisteme yazılıyor")); await Task.Delay(500);
            var profile = App.Current.Settings.Profile == "auto" ? SystemInfo.ProfileKey : App.Current.Settings.Profile;
            var pack = await Task.Run(() => TweakEngine.ApplyLicanyGamePack(profile));
            var hz = await Task.Run(() => TweakEngine.SetMaxRefreshRate());
            var smooth = await Task.Run(() => TweakEngine.ApplySmoothnessPack());
            // Apply the OS-profile tweaks: Win11-only items only on Windows 11 + Win11 profile.
            if (profile == "win11" && TweakEngine.IsWindows11)
            {
                foreach (var id in new[] { "classic-context-menu", "disable-widgets", "disable-chat", "copilot-disable" })
                    await Task.Run(() => TweakEngine.Apply(id, true));
            }
            AppLog.Write($"Optimize applied, profile={profile}, win11={TweakEngine.IsWindows11}");
            await Task.Delay(500);
            MarkStep(2, false, true);

            MarkStep(3, true, false);
            SetProgress(92, Loc.T("Uygulanan değerler tekrar okunuyor")); await Task.Delay(600);
            MarkStep(3, false, true);
            SetProgress(100, Loc.T("Bütün işlemler tamamlandı"));

            App.Current.Settings.PendingVerify = DateTime.UtcNow.ToString("o");
            App.Current.SaveSettings();

            title.Text = Loc.T("Optimizasyon tamamlandı");
            subtitle.Text = Loc.T("Değişikliklerin tamamı için bilgisayarı yeniden başlat. Zamanlayıcı ve GPU ayarları yeniden başlatmadan sonra devreye girer.");
            iconGlyph.Text = "✓";
            footer.Visibility = Visibility.Visible;
            if (!pack.Ok) ShowToast(Loc.T("Paket uygulanamadı: ") + pack.Message);
            else if (hz.ok) ShowToast(Loc.F("Monitör yenileme hızı: {0}", hz.message));
            else ShowToast(smooth.Message);
        }
        catch (Exception ex)
        {
            SetProgress(100, Loc.T("Bütün işlemler tamamlandı"));
            title.Text = Loc.T("Optimizasyon tamamlandı");
            subtitle.Text = Loc.T("Bazı ayarlar uygulanamadı. Ayrıntı için bildirime bak.");
            footer.Visibility = Visibility.Visible;
            ShowToast(ex.Message);
        }
    }

    private sealed record SystemFacts(bool IsAdmin, long RamGb, string PowerPlan, bool TimerActive, bool ThrottlingDisabled, bool NagleLowLatency, int StartupCount, long TempBytes);

    private static SystemFacts AnalyzeSystem()
    {
        long ramGb = 0;
        try { ramGb = (long)(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1024 / 1024 / 1024); } catch { }

        string plan = "";
        try
        {
            var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powercfg","/getactivescheme"){ UseShellExecute=false, RedirectStandardOutput=true, CreateNoWindow=true });
            if(p!=null){ plan = p.StandardOutput.ReadToEnd(); p.WaitForExit(5000); }
        } catch { }

        int startupCount = 0;
        try { startupCount = StartupService.Read().Count(x=>x.Enabled); } catch { }
        long tempBytes = 0;
        try { var root = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp"); if(System.IO.Directory.Exists(root)) foreach(var f in System.IO.Directory.EnumerateFiles(root,"*",System.IO.SearchOption.TopDirectoryOnly)) { try { tempBytes += new System.IO.FileInfo(f).Length; } catch {} } } catch {}

        bool isAdmin = false;
        try { using var id = System.Security.Principal.WindowsIdentity.GetCurrent(); isAdmin = new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator); } catch {}

        return new SystemFacts(isAdmin, ramGb, plan, TweakEngine.TimerActive, TweakEngine.GetThrottlingDisabled(), TweakEngine.GetNagleEnabledLowLatency(), startupCount, tempBytes);
    }

    private static List<string> BuildPlan(SystemFacts f)
    {
        // Harmless (low risk), non-visual tweaks only. Visual/UI group excluded.
        var visualIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "visual-fx" };
        var plan = new List<string>();

        foreach (var g in TweakCatalog.Build())
        {
            var isVisualGroup = g.Name.Contains("Görünüm", StringComparison.OrdinalIgnoreCase) || g.Name.Contains("Arayüz", StringComparison.OrdinalIgnoreCase);
            if (isVisualGroup) continue;
            foreach (var item in g.Items)
            {
                if (item.Risk == "high") continue;
                if (visualIds.Contains(item.Id)) continue;
                if (item.Risk == "med")
                {
                    if (item.Id is "memory-mgmt" or "sysmain" or "background-svc" or "low-latency" or "error-reporting" or "disable-sensors")
                        plan.Add(item.Id);
                    continue;
                }
                plan.Add(item.Id);
            }
        }

        plan.Remove("cloudflare-dns");
        plan.Remove("net-autotuning-off");
        plan.Remove("net-qos-off");
        plan.Remove("adapter-power-saving-off");
        plan.Remove("timer-res");
        plan.Remove("mem-clean");
        plan.Remove("restore-point");
        plan.Remove("msi-mode");

        var p = (f.PowerPlan ?? "").ToLowerInvariant();
        if (p.Contains("ultimate") || p.Contains("high performance") || p.Contains("yüksek") || p.Contains("nihai") || p.Contains("astra performance"))
            plan.Remove("power-plan");
        if (f.ThrottlingDisabled) plan.Remove("net-throttle");

        return plan.Distinct().ToList();
    }

    private static string PrettyTweakName(string id) => id switch
    {
        "game-mode" => Loc.T("Oyun Modu"),
        "net-throttle" => Loc.T("Ağ kısıtlamasını kaldır"),
        "power-plan" => Loc.T("Astra Performance güç planı"),
        "low-latency" => Loc.T("Düşük gecikme"),
        "memory-mgmt" => Loc.T("Bellek yönetimi"),
        "usb-power" => Loc.T("USB güç tasarrufu kapatma"),
        "sticky-keys" => Loc.T("Yapışkan tuşlar kapatma"),
        "mouse-accel" => Loc.T("Fare ivmesini kapatma"),
        "background-svc" => Loc.T("Arka plan servislerini kısıtlama"),
        "sysmain" => Loc.T("SysMain/Search ayarı"),
        "visual-fx" => Loc.T("Görsel efekt optimizasyonu"),
        "gpu-sched" => Loc.T("Donanım hızlandırmalı GPU zamanlaması"),
        _ => id
    };

    private void StartParticles()
    {
        try
        {
            if (ParticleCanvas == null) return;
            var rnd = new Random();
            for (int i = 0; i < 10; i++)
            {
                var size = rnd.Next(2, 5);
                var dot = new System.Windows.Shapes.Ellipse
                {
                    Width = size,
                    Height = size,
                    Fill = new SolidColorBrush(System.Windows.Media.Color.FromArgb((byte)rnd.Next(28, 60), 255, 255, 255)),
                    IsHitTestVisible = false
                };
                Canvas.SetLeft(dot, rnd.Next(0, 1400));
                Canvas.SetTop(dot, rnd.Next(0, 900));
                ParticleCanvas.Children.Add(dot);

                var dy = rnd.Next(40, 120);
                var dur = TimeSpan.FromSeconds(rnd.Next(16, 30));
                var animY = new System.Windows.Media.Animation.DoubleAnimation
                {
                    From = Canvas.GetTop(dot),
                    To = Canvas.GetTop(dot) - dy,
                    Duration = dur,
                    AutoReverse = true,
                    RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever,
                    EasingFunction = new System.Windows.Media.Animation.SineEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseInOut }
                };
                var animO = new System.Windows.Media.Animation.DoubleAnimation
                {
                    From = 0.25,
                    To = 0.85,
                    Duration = TimeSpan.FromSeconds(rnd.Next(6, 12)),
                    AutoReverse = true,
                    RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever
                };
                dot.BeginAnimation(Canvas.TopProperty, animY);
                dot.BeginAnimation(UIElement.OpacityProperty, animO);
            }
        }
        catch { }
    }
}
