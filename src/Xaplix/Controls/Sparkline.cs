using System.Windows;
using System.Windows.Media;

namespace Xaplix.Controls;

/// <summary>A small line graph of recent values (for example the last 60 seconds of CPU use).</summary>
public sealed class Sparkline : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(double[]), typeof(Sparkline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Highest value on the scale. 0 means "scale to the biggest value shown".</summary>
    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(Sparkline),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(Sparkline),
        new FrameworkPropertyMetadata(Brushes.CornflowerBlue, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((Sparkline)d)._fill = null));

    private Brush? _fill;
    private Pen? _pen;

    public double[]? Values
    {
        get => (double[]?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public Brush Stroke
    {
        get => (Brush)GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var values = Values;
        double w = ActualWidth, h = ActualHeight;
        if (values is null || values.Length < 2 || w <= 0 || h <= 0)
        {
            return;
        }

        double max = Maximum > 0 ? Maximum : Math.Max(1, values.Max() * 1.15);
        double step = w / (values.Length - 1);
        Point At(int i) => new(i * step, h - Math.Clamp(values[i] / max, 0, 1) * (h - 2) - 1);

        var line = new StreamGeometry();
        using (var ctx = line.Open())
        {
            ctx.BeginFigure(At(0), false, false);
            for (int i = 1; i < values.Length; i++)
            {
                ctx.LineTo(At(i), true, true);
            }
        }

        line.Freeze();

        var area = new StreamGeometry();
        using (var ctx = area.Open())
        {
            ctx.BeginFigure(new Point(0, h), true, true);
            for (int i = 0; i < values.Length; i++)
            {
                ctx.LineTo(At(i), true, false);
            }

            ctx.LineTo(new Point(w, h), true, false);
        }

        area.Freeze();

        if (_fill is null)
        {
            var color = Stroke is SolidColorBrush s ? s.Color
                : Stroke is GradientBrush g && g.GradientStops.Count > 0 ? g.GradientStops[0].Color
                : Colors.CornflowerBlue;
            var fill = new LinearGradientBrush(Color.FromArgb(90, color.R, color.G, color.B), Color.FromArgb(0, color.R, color.G, color.B), 90);
            fill.Freeze();
            _fill = fill;
            _pen = new Pen(Stroke, 2) { LineJoin = PenLineJoin.Round };
            _pen.Freeze();
        }

        dc.DrawGeometry(_fill, null, area);
        dc.DrawGeometry(null, _pen, line);
    }
}
