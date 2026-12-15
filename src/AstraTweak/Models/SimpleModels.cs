using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace AstraTweak.Models;

public sealed class StartupEntry : INotifyPropertyChanged
{
    private bool _enabled = true;

    public required string Name { get; init; }
    public required string Command { get; init; }
    public required string Source { get; init; }
    public required RegistryKey Hive { get; init; }
    public required string RunPath { get; init; }
    public required string ApprovedPath { get; init; }
    public required string ValueName { get; init; }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Enabled)));
        }
    }

    public string Letter => string.IsNullOrEmpty(Name) ? "?" : Name[..1].ToUpperInvariant();
    public System.Windows.Media.ImageSource? Icon { get; set; }
    public string Impact { get; set; } = "Orta";
    public string ImpactLabel => Impact switch { "Yüksek" => Services.Loc.T("Yüksek etki"), "Düşük" => Services.Loc.T("Düşük etki"), _ => Services.Loc.T("Orta etki") };

    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class PaletteCommand
{
    public required string Title { get; init; }
    public required string Category { get; init; }
    public string? Page { get; init; }
    public string? Action { get; init; }
    public string Shortcut { get; init; } = "";
    public Visibility ShortcutVis => string.IsNullOrEmpty(Shortcut) ? Visibility.Collapsed : Visibility.Visible;
    public required Geometry Icon { get; init; }
}
