using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using AstraTweak.Services;

namespace AstraTweak.Models;

public sealed class TweakItem : INotifyPropertyChanged
{
    private bool _isSelected = true;
    private bool _isApplicable = true;

    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Desc { get; init; }
    public string Risk { get; init; } = "low";
    public bool Recommended { get; init; }
    public bool NeedsRestart { get; init; }
    /// <summary>all | win10 | win11</summary>
    public string Support { get; init; } = "all";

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

    public bool IsApplicable
    {
        get => _isApplicable;
        set
        {
            if (_isApplicable == value) return;
            _isApplicable = value;
            if (!value) _isSelected = false;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsApplicable)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RowOpacity)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NotApplicableVis)));
        }
    }

    public double RowOpacity => IsApplicable ? 1.0 : 0.45;
    public Visibility NotApplicableVis => IsApplicable ? Visibility.Collapsed : Visibility.Visible;

    public bool SupportsProfile(string profileKey)
    {
        if (Support == "all") return true;
        if (profileKey == "win11") return Support == "win11" || Support == "all";
        if (profileKey == "win10") return Support == "win10" || Support == "all";
        // win7/8: only "all"
        return Support == "all";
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

    private string _status = "unknown";
    public string Status
    {
        get => _status;
        set
        {
            if (_status == value) return;
            _status = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Status)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StatusLabel)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StatusFg)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StatusBg)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StatusVis)));
        }
    }

    public Visibility StatusVis => Status is "applied" or "not" ? Visibility.Visible : Visibility.Collapsed;
    public string StatusLabel => Status == "applied" ? Loc.T("Uygulandı") : Status == "not" ? Loc.T("Uygulanmadı") : Loc.T("Bilinmiyor");
    public Brush StatusFg => Resource(Status == "applied" ? "RiskLowFg" : "ChipNeutralFg");
    public Brush StatusBg => Resource(Status == "applied" ? "RiskLowBg" : "ChipNeutralBg");

    public Visibility RecommendedVis => Recommended ? Visibility.Visible : Visibility.Collapsed;
    public Visibility RestartVis => NeedsRestart ? Visibility.Visible : Visibility.Collapsed;

    private static Brush Resource(string key) =>
        Application.Current.TryFindResource(key) as Brush ?? Brushes.Gray;

    public event PropertyChangedEventHandler? PropertyChanged;
}
