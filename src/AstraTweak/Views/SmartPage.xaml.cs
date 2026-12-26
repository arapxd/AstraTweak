using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AstraTweak.Services;

namespace AstraTweak.Views;

public partial class SmartPage : UserControl
{
    private readonly MainWindow _shell;
    private readonly string[] _checks =
    [
        "Sistem", "İşlemci", "Bellek", "Depolama", "Ekran Kartı", "Süreçler"
    ];

    private readonly List<Border> _checkDots = new();
    private readonly List<TextBlock> _checkMarks = new();
    private readonly List<Grid> _checkRows = new();
    private readonly List<Border> _foundCards = new();
    private bool _running;
    private bool _started;
    private double _shown;
    private double _target;
    private int _revealedCards;
    private DispatcherTimer? _ramp;

    public SmartPage(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;
        BuildCheckList();
        BuildFoundList();
        Orbit.Active = false;
        Orbit.Spin = true;
        _wuInit = true;
        ChooseWuMode();
        _wuInit = false;
        GuardToggle.IsChecked = App.Current.Settings.GuardEnabled;
        UpdateGuardStatus();
        GuardService.Instance.StatusChanged += OnGuardChanged;
        Loaded += (_, _) => Orbit.SyncNow();
    }

    private void BuildCheckList()
    {
        for (var i = 0; i < _checks.Length; i++)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 10), Opacity = 0 };
            row.RenderTransform = new TranslateTransform(-10, 0);
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });

            var dot = new Border
            {
                Width = 30, Height = 30, CornerRadius = new CornerRadius(9),
                Background = (Brush)(TryFindResource("BgInput") ?? Brushes.Black),
                BorderBrush = (Brush)(TryFindResource("BorderSubtle") ?? Brushes.Gray),
                BorderThickness = new Thickness(1)
            };
            var glyph = new TextBlock
            {
                Text = "•", FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)(TryFindResource("TextTertiary") ?? Brushes.Gray)
            };
            dot.Child = glyph;
            _checkDots.Add(dot);
            _checkMarks.Add(glyph);
            _checkRows.Add(row);

            var title = new TextBlock
            {
                Text = Loc.T(_checks[i]), FontSize = 13.5,
                Foreground = (Brush)(TryFindResource("TextPrimary") ?? Brushes.White),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0)
            };
            Grid.SetColumn(title, 1);

            var mark = new TextBlock
            {
                Text = "", FontSize = 13, FontWeight = FontWeights.Bold,
                Foreground = (Brush)(TryFindResource("GreenDot") ?? Brushes.LightGreen),
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right
            };
            Grid.SetColumn(mark, 2);

            row.Children.Add(dot); row.Children.Add(title); row.Children.Add(mark);
            CheckList.Children.Add(row);
        }
    }

    private void BuildFoundList()
    {
        void Row(string label, string value)
        {
            var border = new Border
            {
                Background = (Brush)(TryFindResource("BgCard") ?? Brushes.Black),
                BorderBrush = (Brush)(TryFindResource("BorderSubtle") ?? Brushes.Gray),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 10),
                Opacity = 0
            };
            border.RenderTransform = new TranslateTransform(10, 0);
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = label, FontSize = 11, Foreground = (Brush)(TryFindResource("TextTertiary") ?? Brushes.Gray) });
            sp.Children.Add(new TextBlock { Text = value, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = (Brush)(TryFindResource("TextPrimary") ?? Brushes.White), Margin = new Thickness(0, 3, 0, 0) });
            border.Child = sp;
            FoundList.Children.Add(border);
            _foundCards.Add(border);
        }

        Row(Loc.T("Depolama"), "…");
        Row(Loc.T("Bellek"), "…");
        Row(Loc.T("İşlemci"), "…");
        Row(Loc.T("Ekran Kartı"), "…");
        Row(Loc.T("Sistem"), "…");

        _ = LoadFoundAsync();
    }

    private async Task LoadFoundAsync()
    {
        try
        {
            var data = await Task.Run(() => new
            {
                Disk = SystemInfo.DiskFree,
                Ram = SystemInfo.RamTotal,
                Cpu = SystemInfo.CpuName,
                Gpu = SystemInfo.GpuName,
                Os = SystemInfo.OsName
            });
            Dispatcher.Invoke(() =>
            {
                var values = new[] { data.Disk, data.Ram, data.Cpu, data.Gpu, data.Os };
                for (var i = 0; i < values.Length && i < FoundList.Children.Count; i++)
                {
                    if (FoundList.Children[i] is Border { Child: StackPanel sp } && sp.Children.Count > 1 && sp.Children[1] is TextBlock tb)
                        tb.Text = values[i];
                }
            });
        }
        catch { }
    }

    private static void FadeIn(UIElement element, double xFrom = 0)
    {
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(280))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
        if (element.RenderTransform is TranslateTransform tt)
        {
            tt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(xFrom, 0, TimeSpan.FromMilliseconds(300))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
        }
    }

    private void RevealLeft(int count)
    {
        for (var i = 0; i < _checkRows.Count; i++)
        {
            if (i >= count) break;
            if (_checkRows[i].Opacity < 0.5)
            {
                var tt = (TranslateTransform)_checkRows[i].RenderTransform;
                tt.X = -10;
                FadeIn(_checkRows[i], -10);
            }
        }
    }

    private void RevealRight(int count)
    {
        for (var i = _revealedCards; i < count && i < _foundCards.Count; i++)
        {
            FadeIn(_foundCards[i], 10);
        }
        if (count > _revealedCards) _revealedCards = Math.Min(count, _foundCards.Count);
    }

    private void MarkStage(int index)
    {
        for (var i = 0; i < _checkMarks.Count; i++)
        {
            var done = i < index;
            _checkMarks[i].Text = done ? "✓" : (i == index ? "…" : "");
            _checkDots[i].Background = (Brush)(TryFindResource(done ? "BgActive" : "BgInput") ?? Brushes.Black);
            _checkMarks[i].Foreground = (Brush)(TryFindResource(done ? "GreenDot" : "TextTertiary") ?? Brushes.Gray);
        }
        Orbit.CompletedNodes = index;
        // items reveal as they get checked (index+1 while active, capped at 6)
        RevealLeft(Math.Min(6, index + 1));
        if (index >= 6) RevealLeft(6);
    }

    private void OnGuardChanged() => Dispatcher.BeginInvoke(new Action(UpdateGuardStatus));

    private void UpdateGuardStatus()
    {
        var g = GuardService.Instance;
        GuardToggle.IsChecked = App.Current.Settings.GuardEnabled;
        GuardStatus.Text = !App.Current.Settings.GuardEnabled
            ? Loc.T("Kapalı")
            : g.GameActive ? Loc.F("Oyun modu: {0}", g.GameName) : Loc.T("Beklemede");
    }

    private void OnGuardToggleClick(object sender, RoutedEventArgs e)
    {
        var on = GuardToggle.IsChecked == true;
        App.Current.Settings.GuardEnabled = on;
        App.Current.SaveSettings();
        if (on) GuardService.Instance.Start(); else GuardService.Instance.Stop();
        UpdateGuardStatus();
        _shell.ShowToast(Loc.T(on ? "Astra Guard açık." : "Astra Guard kapalı."));
    }

    private bool _wuInit;
    private string _wuMode = "on";

    private void ChooseWuMode()
    {
        _wuMode = OptimizeService.GetWindowsUpdateMode();
        WuOn.IsChecked = _wuMode == "on";
        WuSecurity.IsChecked = _wuMode == "security";
        WuOff.IsChecked = _wuMode == "off";
        UpdateWuTexts(_wuMode);
    }

    private void UpdateWuTexts(string mode)
    {
        WuDesc.Text = mode switch
        {
            "off" => Loc.T("Hiçbir güncelleme inmez; oyun sırasında arka planda indirme ve habersiz yeniden başlatma olmaz."),
            "security" => Loc.T("Sadece kritik güvenlik güncellemeleri gelir; özellik ve sürücü güncellemeleri gelmez."),
            _ => Loc.T("Güncellemeler normal şekilde denetlenir ve yüklenir.")
        };
        WuStatus.Text = Loc.F("Şu an bu bilgisayarda: {0}", Loc.T(mode switch { "off" => "Kapalı", "security" => "Sadece güvenlik", _ => "Açık" }));
    }

    private void OnWuModeChecked(object sender, RoutedEventArgs e)
    {
        if (_wuInit || sender is not RadioButton { Tag: string mode }) return;
        _ = ApplyWuModeAsync(mode);
    }

    private async Task ApplyWuModeAsync(string mode)
    {
        if (_running) { ChooseWuMode(); return; }
        WuOn.IsEnabled = WuSecurity.IsEnabled = WuOff.IsEnabled = false;
        try
        {
            await Task.Run(() => OptimizeService.SetWindowsUpdateMode(mode));
            _wuMode = mode;
            UpdateWuTexts(mode);
            _shell.ShowToast(Loc.T(mode switch
            {
                "off" => "Windows Update kapatıldı.",
                "security" => "Windows Update: sadece güvenlik güncellemeleri.",
                _ => "Windows Update açıldı."
            }));
        }
        catch (Exception ex)
        {
            ChooseWuMode();
            _shell.ShowToast(ex.Message, error: true);
        }
        finally { WuOn.IsEnabled = WuSecurity.IsEnabled = WuOff.IsEnabled = true; }
    }

    private void OnRunClick(object sender, RoutedEventArgs e)
    {
        if (_running) return;
        _running = true;
        RunBtn.IsEnabled = false;
        RunBtnText.Text = Loc.T("Optimize ediliyor...");
        if (!_started)
        {
            _started = true;
            Orbit.Active = true;
            FadeIn(LeftPanel, -10);
            FadeIn(RightPanel, 10);
            FadeIn(PercentBlock);
            // reset any partial reveals
            foreach (var r in _checkRows) { r.Opacity = 0; r.BeginAnimation(OpacityProperty, null); }
            foreach (var c in _foundCards) { c.Opacity = 0; c.BeginAnimation(OpacityProperty, null); }
            _revealedCards = 0;
        }
        Headline.Text = Loc.T("Analiz ediliyor ve optimize ediliyor");
        Subline.Text = Loc.T("6 alan kontrol edilir, ardından optimize edilir.");
        StageText.Text = "";
        MarkStage(0);
        _target = 3;
        _shown = 0;
        StartRamp();
        _ = RunAsync();
    }

    private async Task RunAsync()
    {
        try
        {
            var progress = new Progress<string>(msg => Dispatcher.BeginInvoke(() => StageText.Text = msg));
            var result = await Task.Run(() => OptimizeService.Optimize(progress, stage =>
            {
                var idx = stage switch
                {
                    "restore" => 0,
                    "revert" => 1,
                    "services" => 1,
                    "registry" => 2,
                    "bcd" => 3,
                    "msi" => 3,
                    "power" => 4,
                    "visual" => 4,
                    "onedrive" => 5,
                    "update" => 5,
                    "done" => 6,
                    _ => 0
                };
                Dispatcher.BeginInvoke(() =>
                {
                    MarkStage(Math.Min(idx, 6));
                    _target = Math.Max(_target, Math.Min(100, idx * 100.0 / 6));
                });
            }));

            await Dispatcher.InvokeAsync(() =>
            {
                MarkStage(6);
                _target = 100;
                RevealRight(5);
                Headline.Text = Loc.T("Optimizasyon tamamlandı");
                Subline.Text = result.Message + " — " + OptimizeService.RestorePointMessage;
                StageText.Text = result.Message;
                RunBtnText.Text = Loc.T("Yeniden Optimize Et");
                _shell.ShowToast(result.Message, error: !result.Ok);
            });
        }
        catch (Exception ex)
        {
            await Dispatcher.InvokeAsync(() =>
            {
                StageText.Text = ex.Message;
                _shell.ShowToast(ex.Message, error: true);
                RunBtnText.Text = Loc.T("Tekrar Dene");
            });
        }
        finally
        {
            _running = false;
            await Dispatcher.InvokeAsync(() => RunBtn.IsEnabled = true);
        }
    }

    private void StartRamp()
    {
        _ramp?.Stop();
        _ramp = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _ramp.Tick += (_, _) =>
        {
            if (_shown < _target) _shown = Math.Min(_target, _shown + Math.Max(0.5, (_target - _shown) * 0.08));
            PercentText.Text = $"{(int)Math.Round(_shown)}%";
            Orbit.Progress = _shown;
            var areas = Math.Min(6, (int)Math.Round(_shown / 100.0 * 6));
            PercentSub.Text = Loc.F("{0} / 6 alan kontrol edildi", areas);
            // right side cards appear gradually with progress
            if (_shown > 0)
            {
                var cards = Math.Min(_foundCards.Count, (int)Math.Floor((_shown / 100.0) * (_foundCards.Count + 0.99)));
                if (cards > _revealedCards) RevealRight(cards);
            }
            if (_shown >= 100 && _target >= 100 && !_running) _ramp?.Stop();
        };
        _ramp.Start();
    }
}
