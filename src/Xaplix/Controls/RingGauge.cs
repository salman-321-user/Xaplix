using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Xaplix.Helpers;

namespace Xaplix.Controls;

/// <summary>
/// A circular progress ring for a value from 0 to 100. Changes glide to the new value,
/// and the arc has a soft glow and a bright end cap so it looks raised.
/// </summary>
public sealed class RingGauge : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(RingGauge),
        new FrameworkPropertyMetadata(0d, OnValueChanged));

    /// <summary>The value being drawn right now; it follows <see cref="Value"/> with an animation.</summary>
    private static readonly DependencyProperty DisplayValueProperty = DependencyProperty.Register(
        "DisplayValue", typeof(double), typeof(RingGauge),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness), typeof(double), typeof(RingGauge),
        new FrameworkPropertyMetadata(10d, FrameworkPropertyMetadataOptions.AffectsRender, OnLookChanged));

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(RingGauge),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnLookChanged));

    public static readonly DependencyProperty FillBrushProperty = DependencyProperty.Register(
        nameof(FillBrush), typeof(Brush), typeof(RingGauge),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnLookChanged));

    private static readonly Brush InnerShade = CreateFrozen(new SolidColorBrush(Color.FromArgb(0x55, 0, 0, 0)));
    private static readonly Brush CapBrush = CreateFrozen(new SolidColorBrush(Colors.White));

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double StrokeThickness
    {
        get => (double)GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    public Brush? TrackBrush
    {
        get => (Brush?)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public Brush? FillBrush
    {
        get => (Brush?)GetValue(FillBrushProperty);
        set => SetValue(FillBrushProperty, value);
    }

    private static Brush CreateFrozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    private static readonly Pen InnerShadePen = CreateFrozenPen(InnerShade, 1.5);
    private static readonly IEasingFunction Ease = CreateEase();

    /// <summary>Pens built once per brush and thickness, not on every frame of an animation.</summary>
    private PenSet? _pens;

    private static Pen CreateFrozenPen(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness);
        pen.Freeze();
        return pen;
    }

    private static IEasingFunction CreateEase()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        ease.Freeze();
        return ease;
    }

    private static void OnLookChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((RingGauge)d)._pens = null;

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var gauge = (RingGauge)d;
        var to = Math.Clamp((double)e.NewValue, 0, 100);
        var from = (double)gauge.GetValue(DisplayValueProperty);

        // A change too small to see is not worth animating (and redrawing) for.
        // On slow PCs the ring jumps straight to the new value.
        if (Math.Abs(to - from) < 0.5 || !Fx.Animations)
        {
            gauge.BeginAnimation(DisplayValueProperty, null);
            gauge.SetValue(DisplayValueProperty, to);
            return;
        }

        // A ring needs no more than 30 frames a second to look smooth, so ask for that and save half the redraws.
        var animation = new DoubleAnimation(to, TimeSpan.FromMilliseconds(600)) { EasingFunction = Ease };
        Timeline.SetDesiredFrameRate(animation, 30);
        gauge.BeginAnimation(DisplayValueProperty, animation);
    }

    private sealed class PenSet
    {
        public PenSet(Brush? track, Brush? fill, double thickness)
        {
            Track = track is null ? null : Create(track, thickness, round: false);
            if (fill is not null)
            {
                GlowWide = Create(fill, thickness + 10, round: true);
                GlowNear = Create(fill, thickness + 4, round: true);
                Fill = Create(fill, thickness, round: true);
            }
        }

        public Pen? Track { get; }
        public Pen? GlowWide { get; }
        public Pen? GlowNear { get; }
        public Pen? Fill { get; }

        private static Pen Create(Brush brush, double thickness, bool round)
        {
            var pen = new Pen(brush, thickness);
            if (round)
            {
                pen.StartLineCap = PenLineCap.Round;
                pen.EndLineCap = PenLineCap.Round;
            }

            if (pen.CanFreeze)
            {
                pen.Freeze();
            }

            return pen;
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        double thickness = StrokeThickness;
        double radius = (size - thickness) / 2 - 4; // room for the glow
        if (radius <= 0)
        {
            return;
        }

        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var pens = _pens ??= new PenSet(TrackBrush, FillBrush, thickness);

        // Recessed track with a darker inner edge.
        if (TrackBrush is not null)
        {
            dc.DrawEllipse(null, pens.Track!, center, radius, radius);
            dc.DrawEllipse(null, InnerShadePen, center, radius - thickness / 2 + 0.75, radius - thickness / 2 + 0.75);
        }

        double value = Math.Clamp((double)GetValue(DisplayValueProperty), 0, 100);
        if (FillBrush is null || value <= 0.2)
        {
            return;
        }

        var arc = CreateArc(center, radius, value);

        // Glow: wider, faint copies of the arc underneath.
        dc.PushOpacity(0.12);
        dc.DrawGeometry(null, pens.GlowWide!, arc);
        dc.Pop();
        dc.PushOpacity(0.2);
        dc.DrawGeometry(null, pens.GlowNear!, arc);
        dc.Pop();

        dc.DrawGeometry(null, pens.Fill!, arc);

        // Bright cap at the end of the arc.
        double radians = (value / 100 * 360 - 90) * Math.PI / 180;
        var end = new Point(center.X + radius * Math.Cos(radians), center.Y + radius * Math.Sin(radians));
        dc.PushOpacity(0.9);
        dc.DrawEllipse(CapBrush, null, end, thickness * 0.22, thickness * 0.22);
        dc.Pop();
    }

    /// <summary>An arc from 12 o'clock, clockwise, covering <paramref name="value"/> percent of the circle.</summary>
    private static Geometry CreateArc(Point center, double radius, double value)
    {
        if (value >= 99.99)
        {
            var circle = new EllipseGeometry(center, radius, radius);
            circle.Freeze();
            return circle;
        }

        double angle = value / 100 * 360;
        double radians = (angle - 90) * Math.PI / 180;
        var start = new Point(center.X, center.Y - radius);
        var end = new Point(center.X + radius * Math.Cos(radians), center.Y + radius * Math.Sin(radians));

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(start, isFilled: false, isClosed: false);
            ctx.ArcTo(end, new Size(radius, radius), 0, isLargeArc: angle > 180, SweepDirection.Clockwise, isStroked: true, isSmoothJoin: false);
        }

        geometry.Freeze();
        return geometry;
    }
}
