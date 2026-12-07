using System.Windows.Media;
using Xaplix.Core;
using Xaplix.Helpers;

namespace Xaplix.Models;

/// <summary>An app running in the background with no window open: one or more processes of the same program.</summary>
public sealed class BackgroundApp : ObservableObject
{
    private bool _isSelected;
    private string _status = string.Empty;

    public BackgroundApp(string name, string processName, string path, IReadOnlyList<int> processIds,
        long memoryBytes, string reason, bool recommended, ImageSource? icon)
    {
        Name = name;
        ProcessName = processName;
        Path = path;
        ProcessIds = processIds;
        MemoryBytes = memoryBytes;
        MemoryText = ByteFormatter.Format(memoryBytes);
        Reason = reason;
        IsRecommended = recommended;
        Icon = icon;
        _isSelected = recommended;
    }

    public string Name { get; }
    public string ProcessName { get; }
    public string Path { get; }
    public IReadOnlyList<int> ProcessIds { get; }
    public long MemoryBytes { get; }
    public string MemoryText { get; }

    /// <summary>Why the app is listed, such as "Updater" or "Starts with Windows".</summary>
    public string Reason { get; }
    public bool IsRecommended { get; }
    public ImageSource? Icon { get; }
    public bool HasIcon => Icon is not null;

    public string ProcessCountText => ProcessIds.Count == 1 ? "1 process" : $"{ProcessIds.Count} processes";

    /// <summary>What happened to the app, or how many processes it has.</summary>
    public string DetailText => string.IsNullOrEmpty(_status) ? ProcessCountText : _status;

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public string Status
    {
        get => _status;
        set
        {
            if (SetProperty(ref _status, value))
            {
                OnPropertyChanged(nameof(DetailText));
            }
        }
    }
}
