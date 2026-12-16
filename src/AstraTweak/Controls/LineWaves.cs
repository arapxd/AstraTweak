using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace AstraTweak.Controls;

/// <summary>Slow diagonal line waves; CPU-drawn emulation of a WebGL background (no GPU interop).</summary>
public sealed class LineWaves : FrameworkElement
{
    public static readonly DependencyProperty LineBrushProperty =
        DependencyProperty.Register(nameof(LineBrush), typeof(Brush), typeof(LineWaves),
            new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush LineBrush
    {
        get => (Brush)GetValue(LineBrushProperty);
        set => SetValue(LineBrushProperty, value);
    }

    private readonly DispatcherTimer _timer;
    private Window? _window;
    private double _t;
    private bool _animate = true;

    public LineWaves()
    {
        IsHitTestVisible = false;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(66) };
        _timer.Tick += (_, _) => { _t += 0.066; InvalidateVisual(); };
        Loaded += (_, _) => Sync();
        Unloaded += (_, _) => Sync();
    }

    public bool Animate
    {
        get => _animate;
        set { _animate = value; Sync(); }
    }

    protected override void OnVisualParentChanged(DependencyObject oldParent)
    {
        base.OnVisualParentChanged(oldParent);
        if (_window != null)
        {
            _window.Activated -= OnWindowChanged;
            _window.Deactivated -= OnWindowChanged;
            _window.StateChanged -= OnWindowChanged;
        }
        _window = Window.GetWindow(this);
        if (_window != null)
        {
            _window.Activated += OnWindowChanged;
            _window.Deactivated += OnWindowChanged;
            _window.StateChanged += OnWindowChanged;
        }
        Sync();
    }

    private void OnWindowChanged(object? sender, EventArgs e) => Sync();

    // stop repainting when motion is off, the window is inactive or minimized
    private void Sync()
    {
        var run = _animate && IsLoaded && IsVisible &&
                  _window is { WindowState: not WindowState.Minimized, IsActive: true };
        if (run) { if (!_timer.IsEnabled) _timer.Start(); }
        else if (_timer.IsEnabled) _timer.Stop();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 4 || h < 4) return;

        var geo = BuildWaves(w, h, _t);
        var pen = new Pen(LineBrush, 1.1) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();

        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));
        dc.DrawGeometry(null, pen, geo);
        dc.Pop();
    }

    private static StreamGeometry BuildWaves(double w, double h, double t)
    {
        double cx = w / 2, cy = h / 2;
        double ang = -45 * Math.PI / 180;
        double dx = Math.Cos(ang), dy = Math.Sin(ang);
        double px = -dy, py = dx;

        double diag = Math.Sqrt(w * w + h * h);
        const double spacing = 34;     // distance between lines
        const double amp = 13;         // wave height
        const double wavelength = 300;
        const double step = 26;        // points per line

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            for (double d = -diag / 2; d <= diag / 2; d += spacing)
            {
                bool started = false;
                for (double u = -diag / 2; u <= diag / 2; u += step)
                {
                    double off = d + amp * Math.Sin(u * (2 * Math.PI / wavelength) + t * 0.9 + d * 0.015);
                    var p = new Point(cx + dx * u + px * off, cy + dy * u + py * off);
                    if (!started) { ctx.BeginFigure(p, false, false); started = true; }
                    else ctx.LineTo(p, true, false);
                }
            }
        }
        geo.Freeze();
        return geo;
    }
}
