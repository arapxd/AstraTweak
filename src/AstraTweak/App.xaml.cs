using System.Windows;
using System.Windows.Media;
using AstraTweak.Services;
using Microsoft.Win32;

namespace AstraTweak;

public partial class App : Application
{
    public AppSettings Settings { get; private set; } = new();
    public MetricsService Metrics { get; private set; } = null!;
    public MainWindow? Shell { get; private set; }

    public event Action? LiveMetricsChanged;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        Settings = SettingsStore.Load();
        Loc.SetLanguage(Settings.Language);
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(System.Windows.Markup.XmlLanguage.GetLanguage(Loc.Culture.IetfLanguageTag)));

        ApplyTheme(Settings.Theme, persist: false);
        Metrics = new MetricsService();

        Shell = new MainWindow();
        MainWindow = Shell;
        Shell.Show();

        var pageArg = e.Args.FirstOrDefault(a => a.StartsWith("--page=", StringComparison.OrdinalIgnoreCase));
        if (pageArg is not null) Shell.Navigate(pageArg["--page=".Length..]);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Metrics?.Dispose();
        base.OnExit(e);
    }

    public void ApplyTheme(string mode, bool persist = true)
    {
        var dark = mode switch
        {
            "light" => false,
            "system" => !SystemUsesLightTheme(),
            _ => true
        };

        var source = new Uri(dark ? "Themes/Theme.Dark.xaml" : "Themes/Theme.Light.xaml", UriKind.Relative);
        Resources.MergedDictionaries[0] = new ResourceDictionary { Source = source };

        if (persist)
        {
            Settings.Theme = mode;
            SettingsStore.Save(Settings);
        }
    }

    private static bool SystemUsesLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 1;
        }
        catch
        {
            return false;
        }
    }

    public void SaveSettings() => SettingsStore.Save(Settings);

    /// <summary>Rebuilds the shell so XAML markup extensions pick up a new language.</summary>
    public void ReloadShell(string page)
    {
        var old = Shell;
        SaveSettings();

        var shell = new MainWindow();
        if (old is not null)
        {
            shell.Width = old.Width;
            shell.Height = old.Height;
            shell.Left = old.Left;
            shell.Top = old.Top;
        }

        Shell = shell;
        MainWindow = shell;
        shell.Show();
        shell.Navigate(page);
        old?.Close();
    }

    public void NotifyLiveMetricsChanged() => LiveMetricsChanged?.Invoke();

    public void Toast(string message) => Shell?.ShowToast(message);

    public static new App Current => (App)Application.Current;
}
