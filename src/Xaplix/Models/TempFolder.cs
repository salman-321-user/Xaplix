using Xaplix.Core;

namespace Xaplix.Models;

/// <summary>A temp folder the user can empty in one click, whatever the age of its files.</summary>
public sealed class TempFolder : ObservableObject
{
    private long _sizeBytes;
    private bool _isBusy;
    private string _status = "Checking…";

    public TempFolder(string name, string displayPath, string path, bool isAvailable)
    {
        Name = name;
        DisplayPath = displayPath;
        Path = path;
        IsAvailable = isAvailable;
        if (!isAvailable)
        {
            _status = "Needs administrator";
        }
    }

    public string Name { get; }

    /// <summary>How the folder is usually written, such as %TEMP%.</summary>
    public string DisplayPath { get; }
    public string Path { get; }
    public bool IsAvailable { get; }

    public long SizeBytes
    {
        get => _sizeBytes;
        set => SetProperty(ref _sizeBytes, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        set => SetProperty(ref _isBusy, value);
    }

    public string Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }
}
