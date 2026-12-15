using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AstraTweak.Controls;

public sealed class ScoreRing : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(ScoreRing),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender, OnValueChanged));

    private static readonly DependencyProperty DisplayValueProperty = DependencyProperty.Register(
        nameof(DisplayValue), typeof(double), typeof(ScoreRing),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeBrushProperty = DependencyProperty.Register(
        nameof(StrokeBrush), typeof(Brush), typeof(ScoreRing),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(ScoreRing),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TickBrushProperty = DependencyProperty.Register(
        nameof(TickBrush), typeof(Brush), typeof(ScoreRing),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    private double DisplayValue
    {
        get => (double)GetValue(DisplayValueProperty);
        set => SetValue(DisplayValueProperty, value);
    }

    public Brush? StrokeBrush
    {
        get => (Brush?)GetValue(StrokeBrushProperty);
        set => SetValue(StrokeBrushProperty, value);
    }

    public Brush? TrackBrush
    {
        get => (Brush?)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public Brush? TickBrush
    {
        get => (Brush?)GetValue(TickBrushProperty);
        set => SetValue(TickBrushProperty, value);
    }

    public bool Animate { get; set; } = true;

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ring = (ScoreRing)d;
        var target = Math.Clamp((double)e.NewValue, 0, 100);
        if (!ring.IsLoaded || !ring.Animate)
        {
            ring.BeginAnimation(DisplayValueProperty, null);
            ring.DisplayValue = target;
            return;
        }

        var animation = new DoubleAnimation(ring.DisplayValue, target, TimeSpan.FromMilliseconds(850))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        ring.BeginAnimation(DisplayValueProperty, animation);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 20) return;

        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var radius = size / 2 - 20;
        const double thickness = 9;

        if (TickBrush is { } tick)
        {
            var tickPen = new Pen(tick, 1.6);
            for (var i = 0; i < 72; i++)
            {
                var angle = i * 5.0;
                var inner = PointAt(center, radius + 12, angle);
                var outer = PointAt(center, radius + 16, angle);
                dc.DrawLine(tickPen, inner, outer);
            }
        }

        if (TrackBrush is { } track)
        {
            dc.DrawEllipse(null, new Pen(track, thickness), center, radius, radius);
        }

        var value = Math.Clamp(DisplayValue, 0, 100);
        if (value <= 0.2 || StrokeBrush is null) return;

        var startAngle = -135.0;
        var sweep = 360.0 * value / 100.0;
        var endAngle = startAngle + sweep;

        dc.PushOpacity(0.18);
        dc.DrawGeometry(null, new Pen(StrokeBrush, thickness + 9) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round },
            ArcGeometry(center, radius, startAngle, endAngle, sweep >= 359.9));
        dc.Pop();

        dc.DrawGeometry(null, new Pen(StrokeBrush, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round },
            ArcGeometry(center, radius, startAngle, endAngle, sweep >= 359.9));
    }

    private static Point PointAt(Point center, double radius, double angle)
    {
        var rad = (angle - 90) * Math.PI / 180;
        return new Point(center.X + radius * Math.Cos(rad), center.Y + radius * Math.Sin(rad));
    }

    private static Geometry ArcGeometry(Point center, double radius, double startAngle, double endAngle, bool full)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            var start = PointAt(center, radius, startAngle);
            if (full)
            {
                ctx.BeginFigure(start, false, true);
                ctx.ArcTo(PointAt(center, radius, startAngle + 180), new Size(radius, radius), 0, false,
                    SweepDirection.Clockwise, true, false);
                ctx.ArcTo(start, new Size(radius, radius), 0, false, SweepDirection.Clockwise, true, false);
            }
            else
            {
                ctx.BeginFigure(start, false, false);
                ctx.ArcTo(PointAt(center, radius, endAngle), new Size(radius, radius), 0,
                    endAngle - startAngle > 180, SweepDirection.Clockwise, true, false);
            }
        }

        geometry.Freeze();
        return geometry;
    }
}
