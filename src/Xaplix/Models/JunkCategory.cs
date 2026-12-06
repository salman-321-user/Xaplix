using Xaplix.Core;

namespace Xaplix.Models;

public enum JunkKind
{
    Files,
    RecycleBin,
}

/// <summary>A folder to look for junk in.</summary>
/// <param name="Folder">The folder to search.</param>
/// <param name="Pattern">File name pattern, for example *.tmp.</param>
/// <param name="Recursive">Whether to include sub folders.</param>
/// <param name="MinAge">Only files not changed for at least this long are treated as junk.</param>
public sealed record JunkTarget(string Folder, string Pattern = "*", bool Recursive = true, TimeSpan? MinAge = null);

public readonly record struct FileEntry(string Path, long Size);

/// <summary>One kind of junk the cleaner can scan and remove, such as "Temporary files".</summary>
public sealed class JunkCategory : ObservableObject
{
    private bool _isSelected;
    private bool _isAvailable = true;
    private bool _isScanned;
    private long _sizeBytes;
    private int _fileCount;
    private string _status = "Not scanned";

    public JunkCategory(
        string name,
        string description,
        string group,
        string glyph,
        bool requiresAdmin,
        Func<IEnumerable<JunkTarget>> targets,
        JunkKind kind = JunkKind.Files,
        bool defaultSelected = true,
        string? lockingProcess = null)
    {
        Name = name;
        Description = description;
        Group = group;
        Glyph = glyph;
        RequiresAdmin = requiresAdmin;
        GetTargets = targets;
        Kind = kind;
        DefaultSelected = defaultSelected;
        LockingProcess = lockingProcess;
    }

    public string Name { get; }
    public string Description { get; }
    public string Group { get; }
    public string Glyph { get; }
    public bool RequiresAdmin { get; }
    public JunkKind Kind { get; }
    public bool DefaultSelected { get; }

    /// <summary>Process name (without .exe) that keeps these files locked while running, e.g. "chrome".</summary>
    public string? LockingProcess { get; }

    public Func<IEnumerable<JunkTarget>> GetTargets { get; }

    /// <summary>Files found by the last scan.</summary>
    public List<FileEntry> Files { get; set; } = new();

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    /// <summary>False when the category needs administrator rights the app does not have.</summary>
    public bool IsAvailable
    {
        get => _isAvailable;
        set => SetProperty(ref _isAvailable, value);
    }

    public bool IsScanned
    {
        get => _isScanned;
        set => SetProperty(ref _isScanned, value);
    }

    public long SizeBytes
    {
        get => _sizeBytes;
        set => SetProperty(ref _sizeBytes, value);
    }

    public int FileCount
    {
        get => _fileCount;
        set => SetProperty(ref _fileCount, value);
    }

    public string Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }
}
