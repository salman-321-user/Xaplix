using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Xaplix.Helpers;

/// <summary>
/// Switches the colours to the light theme. The brushes defined in Themes/Theme.xaml are recoloured in place
/// before any window is created, so every style that uses them picks up the light colours.
/// </summary>
public static class ThemeService
{
    public static void ApplyLight(ResourceDictionary appResources)
    {
        var theme = appResources.MergedDictionaries.First(d => d.Source?.OriginalString.EndsWith("Theme.xaml") == true);

        Solid(theme, "BackgroundBrush", "#EEF1F7");
        Solid(theme, "SidebarBrush", "#FFFFFF");
        Solid(theme, "SurfaceBrush", "#FFFFFF");
        Solid(theme, "Surface2Brush", "#E3E8F1");
        Solid(theme, "HoverBrush", "#E9EDF6");
        Solid(theme, "LineBrush", "#D9DFEA");
        Solid(theme, "TextBrush", "#141A2B");
        Solid(theme, "SubTextBrush", "#586379");
        Solid(theme, "AccentBrush", "#2F6BFF");
        Solid(theme, "AccentHoverBrush", "#2357D8");

        Gradient(theme, "HeroGradient", "#DCE7FF", "#E7E5FF", "#EEDFFF");
        Gradient(theme, "CardBrush", "#FFFFFF", "#F7F9FD");
        Gradient(theme, "CardEdgeBrush", "#FFFFFF", "#E2E7F0", "#D3DAE6");
        Gradient(theme, "SidebarGradient", "#FFFFFF", "#F3F5FA");
        Gradient(theme, "ButtonBrush", "#FFFFFF", "#EDF0F6");
        Gradient(theme, "ButtonEdgeBrush", "#E1E6EE", "#C3CCDA");

        Shadow(theme, "CardShadow", 0.10);
        Shadow(theme, "ControlShadow", 0.12);
        Shadow(theme, "SoftShadow", 0.10);
        Shadow(theme, "AccentGlow", 0.35);
    }

    private static Color Parse(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    // The resources are locked (frozen) once loaded, so each one is replaced by a recoloured copy.
    // Styles look their brushes up the first time they are used, which is after this runs.
    private static void Solid(ResourceDictionary d, string key, string color)
    {
        var brush = new SolidColorBrush(Parse(color));
        brush.Freeze();
        d[key] = brush;
    }

    private static void Gradient(ResourceDictionary d, string key, params string[] colors)
    {
        if (d[key] is not GradientBrush brush)
        {
            return;
        }

        var copy = brush.Clone();
        copy.GradientStops = new GradientStopCollection(brush.GradientStops.Select((s, i) =>
            new GradientStop(Parse(colors[Math.Min(i, colors.Length - 1)]), s.Offset)));
        copy.Freeze();
        d[key] = copy;
    }

    private static void Shadow(ResourceDictionary d, string key, double opacity)
    {
        if (d[key] is DropShadowEffect effect)
        {
            var copy = effect.Clone();
            copy.Opacity = opacity;
            copy.Freeze();
            d[key] = copy;
        }
    }
}
