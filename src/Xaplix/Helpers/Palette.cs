using System.Windows.Media;

namespace Xaplix.Helpers;

/// <summary>Status colours used from code (the same values as in Themes/Theme.xaml).</summary>
public static class Palette
{
    public static readonly SolidColorBrush Good = Create(0x22, 0xC5, 0x5E);
    public static readonly SolidColorBrush Warning = Create(0xF5, 0x9E, 0x0B);
    public static readonly SolidColorBrush Bad = Create(0xEF, 0x44, 0x44);
    public static readonly SolidColorBrush Neutral = Create(0x8C, 0x97, 0xAD);

    public static readonly SolidColorBrush GoodSoft = Create(0x22, 0xC5, 0x5E, 0x2E);
    public static readonly SolidColorBrush WarningSoft = Create(0xF5, 0x9E, 0x0B, 0x2E);
    public static readonly SolidColorBrush BadSoft = Create(0xEF, 0x44, 0x44, 0x2E);
    public static readonly SolidColorBrush NeutralSoft = Create(0x8C, 0x97, 0xAD, 0x2E);

    private static SolidColorBrush Create(byte r, byte g, byte b, byte a = 0xFF)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}
