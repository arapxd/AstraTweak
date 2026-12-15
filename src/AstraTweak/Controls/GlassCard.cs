using System.Windows;
using System.Windows.Controls;

namespace AstraTweak.Controls;

/// <summary>Simple content control with a configurable corner radius for glass-style cards.</summary>
public sealed class GlassCard : ContentControl
{
    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(
        nameof(CornerRadius), typeof(CornerRadius), typeof(GlassCard),
        new FrameworkPropertyMetadata(new CornerRadius(16)));

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }
}
