using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using AstraTweak.Services;

namespace AstraTweak.Models;

public sealed class TweakItem : INotifyPropertyChanged
{
    private bool _isSelected = true;

    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Desc { get; init; }
    public string Risk { get; init; } = "low";
    public bool Recommended { get; init; }
    public bool NeedsRestart { get; init; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }

    public string RiskLabel => Loc.T(Risk switch
    {
        "low" => "Düşük risk",
        "med" => "Orta risk",
        _ => "Yüksek risk"
    });

    public Brush RiskFg => Resource(Risk switch
    {
        "low" => "RiskLowFg",
        "med" => "RiskMedFg",
        _ => "RiskHighFg"
    });

    public Brush RiskBg => Resource(Risk switch
    {
        "low" => "RiskLowBg",
        "med" => "RiskMedBg",
        _ => "RiskHighBg"
    });

    public Visibility RecommendedVis => Recommended ? Visibility.Visible : Visibility.Collapsed;
    public Visibility RestartVis => NeedsRestart ? Visibility.Visible : Visibility.Collapsed;

    private static Brush Resource(string key) =>
        Application.Current.TryFindResource(key) as Brush ?? Brushes.Gray;

    public event PropertyChangedEventHandler? PropertyChanged;
}
