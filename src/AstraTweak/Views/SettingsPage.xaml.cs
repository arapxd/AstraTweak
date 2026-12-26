using System;
using System.Windows;
using System.Windows.Controls;
using AstraTweak.Services;

namespace AstraTweak.Views;

public partial class SettingsPage : UserControl
{
    private readonly MainWindow _shell;
    private bool _init = true;

    public SettingsPage(MainWindow shell)
    {
        InitializeComponent();
        _shell = shell;

        var s = App.Current.Settings;
        RbDark.IsChecked = s.Theme == "dark";
        RbLight.IsChecked = s.Theme == "light";
        RbSystem.IsChecked = s.Theme == "system";
        RbTr.IsChecked = s.Language != "en";
        RbEn.IsChecked = s.Language == "en";
        MotionToggle.IsChecked = s.Animations;
        HwToggle.IsChecked = s.HardwareAcceleration;
        StartupToggle.IsChecked = s.StartWithWindows;
        CompactToggle.IsChecked = s.Compact;
        LiveToggle.IsChecked = s.LiveMetrics;

        _init = false;
    }

    public void SyncCompact(bool compact)
    {
        _init = true;
        CompactToggle.IsChecked = compact;
        _init = false;
    }

    public void SyncTheme(string mode)
    {
        _init = true;
        RbDark.IsChecked = mode == "dark";
        RbLight.IsChecked = mode == "light";
        RbSystem.IsChecked = mode == "system";
        _init = false;
    }

    private void OnThemeChanged(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        var mode = ReferenceEquals(sender, RbLight) ? "light" : ReferenceEquals(sender, RbSystem) ? "system" : "dark";
        App.Current.ApplyTheme(mode);
    }

    private void OnLanguageChanged(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        var language = RbEn.IsChecked == true ? "en" : "tr";
        if (language == Loc.Current) return;

        App.Current.Settings.Language = language;
        Loc.SetLanguage(language);
        App.Current.ReloadShell("settings");
    }

    private void OnMotionChanged(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        App.Current.Settings.Animations = MotionToggle.IsChecked == true;
        App.Current.SaveSettings();
        _shell.ApplyMotion();
    }

    private void OnStartupChanged(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        App.Current.Settings.StartWithWindows = StartupToggle.IsChecked == true;
        App.Current.SaveSettings();
        App.Current.ApplyStartupRegistration();
    }

    private void OnHwChanged(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        App.Current.Settings.HardwareAcceleration = HwToggle.IsChecked == true;
        App.Current.SaveSettings();
        App.Current.ApplyHardwareAcceleration();
        _shell.ShowToast(Loc.T(App.Current.Settings.HardwareAcceleration ? "Donanım hızlandırma açık" : "Performans modu açık (yazılım render)"));
    }

    private void OnCompactChanged(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        App.Current.Settings.Compact = CompactToggle.IsChecked == true;
        App.Current.SaveSettings();
        _shell.ApplyCompact();
        _shell.ShowToast(Loc.T(App.Current.Settings.Compact ? "Kompakt görünüm açık" : "Kompakt görünüm kapalı"));
    }

    private void OnLiveChanged(object sender, RoutedEventArgs e)
    {
        if (_init) return;
        App.Current.Settings.LiveMetrics = LiveToggle.IsChecked == true;
        App.Current.SaveSettings();
        App.Current.NotifyLiveMetricsChanged();
    }
}
