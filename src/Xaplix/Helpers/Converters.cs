using System.Globalization;
using System.Windows;
using System.Windows.Data;
using Xaplix.Models;

namespace Xaplix.Helpers;

/// <summary>true → Collapsed, false → Visible.</summary>
public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Formats a byte count such as 1536 as "1.5 KB".</summary>
public sealed class BytesToStringConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        long l => ByteFormatter.Format(l),
        ulong u => ByteFormatter.Format(u),
        int i => ByteFormatter.Format(i),
        double d => ByteFormatter.Format((long)d),
        _ => string.Empty,
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Maps a <see cref="CheckStatus"/> to its colour. Pass ConverterParameter=soft for a faded background colour.</summary>
public sealed class StatusToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool soft = string.Equals(parameter as string, "soft", StringComparison.OrdinalIgnoreCase);
        return value switch
        {
            CheckStatus.Good => soft ? Palette.GoodSoft : Palette.Good,
            CheckStatus.Warning => soft ? Palette.WarningSoft : Palette.Warning,
            CheckStatus.Bad => soft ? Palette.BadSoft : Palette.Bad,
            _ => soft ? Palette.NeutralSoft : Palette.Neutral,
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Maps a <see cref="CheckStatus"/> to an icon from the Segoe icon font.</summary>
public sealed class StatusToGlyphConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        CheckStatus.Good => "",    // check mark
        CheckStatus.Warning => "", // warning
        CheckStatus.Bad => "",     // cross
        _ => "",                   // info
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>true → false and back, for binding a "not" option such as the first of two tabs.</summary>
public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
}
