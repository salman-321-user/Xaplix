using System.Windows;
using System.Windows.Media;

namespace Xaplix.Models;

/// <summary>A page in the sidebar. IconKey names one of the 3D icons in Themes/Icons.xaml.</summary>
public sealed record NavItem(string Title, string IconKey, object ViewModel)
{
    public ImageSource? Icon => Application.Current?.TryFindResource(IconKey) as ImageSource;
}

public sealed record ToolItem(string Title, string Glyph, string Target);
