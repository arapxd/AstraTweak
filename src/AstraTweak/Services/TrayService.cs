using System.Drawing;
using System.Windows;
using WinForms = System.Windows.Forms;

namespace AstraTweak.Services;

/// <summary>System tray icon with show / Guard toggle / exit menu.</summary>
public sealed class TrayService : IDisposable
{
    private readonly WinForms.NotifyIcon _icon;
    private readonly WinForms.ToolStripMenuItem _guardItem;
    private bool _disposed;

    public TrayService()
    {
        Icon? icon = null;
        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe)) icon = Icon.ExtractAssociatedIcon(exe);
        }
        catch { }

        _icon = new WinForms.NotifyIcon
        {
            Icon = icon ?? SystemIcons.Application,
            Text = "Astra Tweak",
            Visible = true
        };

        var menu = new WinForms.ContextMenuStrip();
        var open = new WinForms.ToolStripMenuItem(Loc.T("Astra Tweak'i Aç"));
        open.Click += (_, _) => App.Current.ShowShell();
        menu.Items.Add(open);

        _guardItem = new WinForms.ToolStripMenuItem(GuardLabel());
        _guardItem.Click += (_, _) => App.Current.ToggleGuard();
        menu.Items.Add(_guardItem);

        menu.Items.Add(new WinForms.ToolStripSeparator());

        var exit = new WinForms.ToolStripMenuItem(Loc.T("Çıkış"));
        exit.Click += (_, _) => App.Current.ExitApp();
        menu.Items.Add(exit);

        _icon.ContextMenuStrip = menu;
        _icon.DoubleClick += (_, _) => App.Current.ShowShell();

        GuardService.Instance.StatusChanged += OnGuardChanged;
    }

    private string GuardLabel() =>
        "Astra Guard: " + Loc.T(GuardService.Instance.Running ? "Açık" : "Kapalı");

    private void OnGuardChanged()
    {
        try
        {
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                _guardItem.Text = GuardLabel();
                _icon.Text = GuardService.Instance.GameActive
                    ? $"Astra Tweak · {GuardService.Instance.GameName}"
                    : "Astra Tweak";
            }));
        }
        catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { GuardService.Instance.StatusChanged -= OnGuardChanged; } catch { }
        try { _icon.Visible = false; _icon.Dispose(); } catch { }
    }
}
