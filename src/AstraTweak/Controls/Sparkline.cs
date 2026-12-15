using System.Windows;
using System.Windows.Media;

namespace AstraTweak.Controls;

public sealed class Sparkline : FrameworkElement
{
    private readonly Queue<double> _values = new();
    private double _autoMax = 1;

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(Sparkline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush? Stroke
    {
        get => (Brush?)GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public int Capacity { get; set; } = 40;

    /// <summary>0 means auto-scale to the current window of values.</summary>
    public double MaxValue { get; set; } = 100;

    public void Push(double value)
    {
        _values.Enqueue(double.IsFinite(value) ? Math.Max(0, value) : 0);
        while (_values.Count > Math.Max(2, Capacity)) _values.Dequeue();
        InvalidateVisual();
    }

    public void Reset()
    {
        _values.Clear();
        _autoMax = 1;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_values.Count < 2 || ActualWidth < 10 || ActualHeight < 8) return;

        var values = _values.ToArray();
        double max;
        if (MaxValue > 0)
        {
            max = MaxValue;
        }
        else
        {
            var windowMax = values.Max();
            _autoMax = Math.Max(windowMax * 1.2, _autoMax * 0.9);
            max = Math.Max(_autoMax, 1);
        }

        var w = ActualWidth;
        var h = ActualHeight;
        const double padTop = 5;
        const double padBottom = 3;
        const double padRight = 6;

        var points = new Point[values.Length];
        var stepX = (w - padRight) / (values.Length - 1);
        for (var i = 0; i < values.Length; i++)
        {
            var y = h - padBottom - Math.Clamp(values[i] / max, 0, 1) * (h - padTop - padBottom);
            points[i] = new Point(i * stepX, y);
        }

        var color = (Stroke as SolidColorBrush)?.Color ?? Color.FromRgb(0xFF, 0x52, 0x30);
        var fill = new LinearGradientBrush(
            Color.FromArgb(0x38, color.R, color.G, color.B),
            Color.FromArgb(0x00, color.R, color.G, color.B), 90);

        var fillGeometry = new StreamGeometry();
        using (var ctx = fillGeometry.Open())
        {
            ctx.BeginFigure(new Point(points[0].X, h), true, true);
            ctx.PolyLineTo(points, true, false);
            ctx.LineTo(new Point(points[^1].X, h), true, false);
        }

        var lineGeometry = new StreamGeometry();
        using (var ctx = lineGeometry.Open())
        {
            ctx.BeginFigure(points[0], false, false);
            ctx.PolyLineTo(points, true, false);
        }

        dc.DrawGeometry(fill, null, fillGeometry);
        if (Stroke is { } stroke)
        {
            var pen = new Pen(stroke, 1.9)
            {
                LineJoin = PenLineJoin.Round,
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            dc.DrawGeometry(null, pen, lineGeometry);
            var last = points[^1];
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x45, color.R, color.G, color.B)), null, last, 5, 5);
            dc.DrawEllipse(stroke, null, last, 2.4, 2.4);
        }
    }
}
