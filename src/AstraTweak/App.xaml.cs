using System.Diagnostics;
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

    private System.Threading.Mutex? _instanceMutex;
    private TrayService? _tray;
    private System.Threading.EventWaitHandle? _showEvent;
    public bool IsExiting { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Single instance: keep only one Astra Tweak running.
        _instanceMutex = new System.Threading.Mutex(true, @"Local\AstraTweak_SingleInstance", out var isFirst);
        if (!isFirst)
        {
            try { System.Threading.EventWaitHandle.OpenExisting(@"Local\AstraTweak_Show").Set(); } catch { }
            Shutdown();
            return;
        }
        _showEvent = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset, @"Local\AstraTweak_Show");
        var showThread = new System.Threading.Thread(() =>
        {
            try
            {
                while (!IsExiting && _showEvent.WaitOne(500))
                    Dispatcher.BeginInvoke(new Action(ShowShell));
            }
            catch { }
        }) { IsBackground = true };
        showThread.Start();

        var coldStart = Stopwatch.StartNew();
        DispatcherUnhandledException += (_, args) =>
        {
            AppLog.Write("Unhandled UI exception: " + args.Exception);
            args.Handled = true;
            Toast(args.Exception.Message);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            AppLog.Write("Unhandled domain exception: " + args.ExceptionObject);

        Settings = SettingsStore.Load();
        Loc.SetLanguage(Settings.Language);
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(System.Windows.Markup.XmlLanguage.GetLanguage(Loc.Culture.IetfLanguageTag)));

        ApplyTheme(Settings.Theme, persist: false);
        ApplyHardwareAcceleration();
        Metrics = new MetricsService();

        Shell = new MainWindow();
        MainWindow = Shell;
        var startInTray = e.Args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        if (!startInTray) Shell.Show();

        _tray = new TrayService();
        if (Settings.GuardEnabled) GuardService.Instance.Start();
        ApplyStartupRegistration();

        var pageArg = e.Args.FirstOrDefault(a => a.StartsWith("--page=", StringComparison.OrdinalIgnoreCase));
        if (pageArg is not null) Shell.Navigate(pageArg["--page=".Length..]);

        if (!IsAdministrator())
        {
            AppLog.Write("Running without administrator rights; write tweaks will fail.");
            Dispatcher.BeginInvoke(() => Toast(Loc.T("Yönetici izni yok. Bazı ayarlar uygulanamaz; uygulamayı yönetici olarak çalıştır.")));
        }
        coldStart.Stop();
        AppLog.Write($"Startup {coldStart.ElapsedMilliseconds} ms, version {UpdateService.CurrentVersion()}, os build {Environment.OSVersion.Version.Build}");
    }

    private static bool IsAdministrator()
    {
        try
        {
            using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
            return new System.Security.Principal.WindowsPrincipal(id)
                .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        IsExiting = true;
        try { GuardService.Instance.Stop(); } catch { }
        try { _tray?.Dispose(); } catch { }
        Metrics?.Dispose();
        try { _instanceMutex?.ReleaseMutex(); } catch { }
        _instanceMutex?.Dispose();
        base.OnExit(e);
        // Guarantee the process is fully gone (no lingering timers/threads).
        Environment.Exit(0);
    }

    public void ApplyTheme(string mode, bool persist = true)
    {
        var dark = mode switch
        {
            "light" => false,
            "system" => !SystemUsesLightTheme(),
            _ => true
        };

        void Swap()
        {
            var source = new Uri(dark ? "Themes/Theme.Dark.xaml" : "Themes/Theme.Light.xaml", UriKind.Relative);
            Resources.MergedDictionaries[0] = new ResourceDictionary { Source = source };
        }

        if (persist)
        {
            Settings.Theme = mode;
            SettingsStore.Save(Settings);
        }

        if (Shell is not null && persist) Shell.FlashThemeSwap(Swap);
        else Swap();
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

    /// <summary>Shows the main window from the tray (also creates the shell if it was closed).</summary>
    public void ShowShell()
    {
        if (Shell is null || !Shell.IsLoaded)
        {
            Shell = new MainWindow();
            MainWindow = Shell;
        }
        Shell.Show();
        if (Shell.WindowState == WindowState.Minimized) Shell.WindowState = WindowState.Normal;
        Shell.Activate();
        Shell.Focus();
    }

    public void ToggleGuard()
    {
        Settings.GuardEnabled = !Settings.GuardEnabled;
        SaveSettings();
        if (Settings.GuardEnabled) GuardService.Instance.Start(); else GuardService.Instance.Stop();
        Dispatcher.BeginInvoke(new Action(() => Toast(Loc.T(Settings.GuardEnabled ? "Astra Guard açık." : "Astra Guard kapalı."))));
    }

    public void ExitApp()
    {
        IsExiting = true;
        try { GuardService.Instance.Stop(); } catch { }
        _tray?.Dispose();
        _tray = null;
        try { Shell?.Close(); } catch { }
        Shutdown();
    }

    /// <summary>Registers or removes the "start to tray" Run key.</summary>
    public void ApplyStartupRegistration()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
            if (key == null) return;
            if (Settings.StartWithWindows)
            {
                var exe = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exe)) key.SetValue("AstraTweak", $"\"{exe}\" --tray");
            }
            else key.DeleteValue("AstraTweak", false);
        }
        catch (Exception ex) { AppLog.Write("Startup reg: " + ex.Message); }
    }

    /// <summary>Switches between GPU rendering and the safe software performance mode.</summary>
    public void ApplyHardwareAcceleration()
    {
        try
        {
            System.Windows.Media.RenderOptions.ProcessRenderMode = Settings.HardwareAcceleration
                ? System.Windows.Interop.RenderMode.Default
                : System.Windows.Interop.RenderMode.SoftwareOnly;
        }
        catch { }
        Shell?.ApplyMotion();
    }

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
