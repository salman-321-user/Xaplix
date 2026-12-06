namespace Xaplix.Models;

public sealed record NavItem(string Title, string Glyph, object ViewModel);

public sealed record ToolItem(string Title, string Glyph, string Target);
