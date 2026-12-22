using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace AstraTweak.Controls;

/// <summary>Circular analysis visual: orbiting nodes, progress arc and a rotating dot-matrix sphere.</summary>
public sealed class AnalysisOrbit : FrameworkElement
{
    public static readonly DependencyProperty ProgressProperty =
        DependencyProperty.Register(nameof(Progress), typeof(double), typeof(AnalysisOrbit),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ActiveProperty =
        DependencyProperty.Register(nameof(Active), typeof(bool), typeof(AnalysisOrbit),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, OnActiveChanged));

    public static readonly DependencyProperty CompletedNodesProperty =
        DependencyProperty.Register(nameof(CompletedNodes), typeof(int), typeof(AnalysisOrbit),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SpinProperty =
        DependencyProperty.Register(nameof(Spin), typeof(bool), typeof(AnalysisOrbit),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender, OnActiveChanged));

    public double Progress
    {
        get => (double)GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    public bool Active
    {
        get => (bool)GetValue(ActiveProperty);
        set => SetValue(ActiveProperty, value);
    }

    public int CompletedNodes
    {
        get => (int)GetValue(CompletedNodesProperty);
        set => SetValue(CompletedNodesProperty, value);
    }

    public bool Spin
    {
        get => (bool)GetValue(SpinProperty);
        set => SetValue(SpinProperty, value);
    }

    private readonly DispatcherTimer _timer;
    private double _angle;
    private Window? _window;
    private bool _hooked;

    private static readonly Geometry[] Icons =
    [
        Geometry.Parse("M3 4 H21 V16 H3 Z M8 20 H16 M12 16 V20"),                    // system / monitor
        Geometry.Parse("M7 7 H17 V17 H7 Z M9 3 V7 M15 3 V7 M9 17 V21 M15 17 V21 M3 9 H7 M3 15 H7 M17 9 H21 M17 15 H21"), // cpu
        Geometry.Parse("M3 8 H21 V17 H3 Z M6 11 H8 M11 11 H13 M16 11 H18 M6 14 V19 M18 14 V19"), // memory
        Geometry.Parse("M4 7 H20 V17 H4 Z M7 10 H17 M7 14 H13"),                    // storage
        Geometry.Parse("M3 5 H21 V16 H3 Z M8 20 H16 M12 16 V20 M7 9 L10 12 L7 12"), // graphics
        Geometry.Parse("M2 12 H6 L9 5 L13 19 L16 12 H22")                           // processes
    ];

    public AnalysisOrbit()
    {
        IsHitTestVisible = false;
        ClipToBounds = false;
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
        _timer.Tick += (_, _) =>
        {
            _angle += 0.012;
            InvalidateVisual();
        };
        Loaded += (_, _) => { HookWindow(); Sync(); };
        Unloaded += (_, _) => { Sync(); };
    }

    private static void OnActiveChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is AnalysisOrbit orbit) orbit.Sync();
    }

    private void HookWindow()
    {
        if (_hooked) return;
        _window = Window.GetWindow(this);
        if (_window == null) return;
        _window.Activated += OnWindowState;
        _window.Deactivated += OnWindowState;
        _window.StateChanged += OnWindowState;
        _hooked = true;
    }

    private void OnWindowState(object? sender, EventArgs e) => Sync();

    public void SyncNow() => Sync();

    private void Sync()
    {
        var run = (Active || Spin) && IsLoaded && IsVisible && _window is { WindowState: not WindowState.Minimized };
        if (run) { if (!_timer.IsEnabled) _timer.Start(); }
        else if (_timer.IsEnabled) _timer.Stop();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 40 || h < 40) return;

        var cx = w / 2;
        var cy = h / 2;
        var radius = Math.Min(w, h) * 0.41;

        // subtle glow behind the sphere
        var core = new RadialGradientBrush(Color.FromArgb(40, 229, 52, 42), Color.FromArgb(0, 229, 52, 42));
        dc.DrawEllipse(core, null, new Point(cx, cy), radius * 0.62, radius * 0.62);

        // background orbit circle
        var dim = new Pen(new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)), 1.2);
        dc.DrawEllipse(null, dim, new Point(cx, cy), radius, radius);

        // progress arc (starts at top, goes clockwise)
        var p = Math.Clamp(Progress, 0, 100) / 100.0;
        if (p > 0.001)
        {
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(240, 255, 255, 255)), 2.4)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            var glow = new Pen(new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)), 8)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            var geo = BuildArc(cx, cy, radius, p);
            dc.DrawGeometry(null, glow, geo);
            dc.DrawGeometry(null, pen, geo);

            // leading dot
            var a = (-90 + 360 * p) * Math.PI / 180;
            var pt = new Point(cx + Math.Cos(a) * radius, cy + Math.Sin(a) * radius);
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), null, pt, 8, 8);
            dc.DrawEllipse(Brushes.White, null, pt, 3.2, 3.2);
        }

        // nodes
        const int nodeCount = 6;
        var nodeRadius = Math.Max(15, radius * 0.115);
        for (var i = 0; i < nodeCount; i++)
        {
            var ang = (-90 + i * (360.0 / nodeCount)) * Math.PI / 180;
            var center = new Point(cx + Math.Cos(ang) * radius, cy + Math.Sin(ang) * radius);
            var done = i < CompletedNodes;
            var active = Active && i == CompletedNodes;

            var bg = new SolidColorBrush(done ? Color.FromArgb(255, 38, 40, 44) : Color.FromArgb(235, 22, 23, 26));
            var border = new Pen(new SolidColorBrush(done ? Color.FromArgb(230, 255, 255, 255) : Color.FromArgb(70, 255, 255, 255)), done ? 1.6 : 1.0);
            dc.DrawEllipse(bg, border, center, nodeRadius, nodeRadius);

            // icon
            var iconColor = done || active ? Colors.White : Color.FromArgb(120, 255, 255, 255);
            var iconPen = new Pen(new SolidColorBrush(iconColor), 1.5)
            {
                LineJoin = PenLineJoin.Round,
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            var scale = (nodeRadius * 1.05) / 24.0;
            dc.PushTransform(new TranslateTransform(center.X - 12 * scale, center.Y - 12 * scale));
            dc.PushTransform(new ScaleTransform(scale, scale));
            dc.DrawGeometry(null, iconPen, Icons[i]);
            dc.Pop();
            dc.Pop();

            // check badge on done nodes
            if (done)
            {
                var bp = new Point(center.X + nodeRadius * 0.72, center.Y - nodeRadius * 0.72);
                dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xE5, 0x34, 0x2A)), null, bp, nodeRadius * 0.46, nodeRadius * 0.46);
                var check = new Pen(Brushes.White, 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                var cg = Geometry.Parse($"M{bp.X - 3.2} {bp.Y} L{bp.X - 0.8} {bp.Y + 2.6} L{bp.X + 3.6} {bp.Y - 2.4}");
                dc.DrawGeometry(null, check, cg);
            }
        }

        // rotating dot-matrix sphere
        var sphereR = radius * 0.46;
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)), null, new Point(cx, cy), sphereR * 1.04, sphereR * 1.04);
        const int dots = 190;
        var golden = Math.PI * (3 - Math.Sqrt(5));
        for (var i = 0; i < dots; i++)
        {
            var y = 1 - (i / (double)(dots - 1)) * 2;
            var r = Math.Sqrt(Math.Max(0, 1 - y * y));
            var theta = golden * i + _angle * 2.2;
            var x3 = Math.Cos(theta) * r;
            var z3 = Math.Sin(theta) * r;
            var px = cx + x3 * sphereR;
            var py = cy + y * sphereR;
            var depth = (z3 + 1) / 2; // 0 back .. 1 front
            var alpha = (byte)(28 + depth * 215);
            var dotR = 0.7 + depth * 1.25;
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(alpha, 255, 255, 255)), null, new Point(px, py), dotR, dotR);
        }
    }

    private static StreamGeometry BuildArc(double cx, double cy, double r, double fraction)
    {
        var geo = new StreamGeometry();
        using var ctx = geo.Open();
        var start = new Point(cx, cy - r);
        var endAngle = (-90 + 360 * fraction) * Math.PI / 180;
        var end = new Point(cx + Math.Cos(endAngle) * r, cy + Math.Sin(endAngle) * r);
        ctx.BeginFigure(start, false, false);
        ctx.ArcTo(end, new Size(r, r), 0, fraction > 0.5, SweepDirection.Clockwise, true, false);
        geo.Freeze();
        return geo;
    }
}
