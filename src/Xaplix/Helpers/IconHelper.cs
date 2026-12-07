using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Xaplix.Helpers;

public static class IconHelper
{
    /// <summary>
    /// Loads an icon from an exe, dll or ico file. Safe to call on a background thread:
    /// the image is frozen so the UI thread can use it. Returns null when there is no icon.
    /// </summary>
    public static ImageSource? Load(string? path, int index = 0)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        var large = new IntPtr[1];
        try
        {
            if (NativeMethods.ExtractIconExW(path, index, large, null, 1) == 0 || large[0] == IntPtr.Zero)
            {
                return null;
            }

            var image = Imaging.CreateBitmapSourceFromHIcon(large[0], Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (large[0] != IntPtr.Zero)
            {
                NativeMethods.DestroyIcon(large[0]);
            }
        }
    }

    /// <summary>Reads a registry icon reference such as "C:\App\app.exe,0" or "\"C:\App\app.ico\"".</summary>
    public static (string Path, int Index) ParseIconReference(string reference)
    {
        var text = reference.Trim();
        int index = 0;

        int comma = text.LastIndexOf(',');
        if (comma > 0 && int.TryParse(text.AsSpan(comma + 1).Trim(), out var parsed))
        {
            index = parsed;
            text = text[..comma];
        }

        return (Environment.ExpandEnvironmentVariables(text.Trim().Trim('"')), index);
    }
}
