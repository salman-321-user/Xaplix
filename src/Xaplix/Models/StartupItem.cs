using Microsoft.Win32;
using Xaplix.Core;

namespace Xaplix.Models;

/// <summary>Where a startup entry lives, and the matching StartupApproved key that Task Manager uses to enable/disable it.</summary>
public sealed record StartupSource(
    string Display,
    RegistryHive Hive,
    string? RunKeyPath,
    string? FolderPath,
    string ApprovedKeyPath)
{
    public bool RequiresAdmin => Hive == RegistryHive.LocalMachine;
}

/// <summary>An app that starts with Windows.</summary>
public sealed class StartupItem : ObservableObject
{
    private bool _isEnabled;

    public StartupItem(string name, string command, string filePath, string publisher, StartupSource source, string approvedValueName, bool isEnabled)
    {
        Name = name;
        Command = command;
        FilePath = filePath;
        Publisher = publisher;
        Source = source;
        ApprovedValueName = approvedValueName;
        _isEnabled = isEnabled;
    }

    public string Name { get; }
    public string Command { get; }
    public string FilePath { get; }
    public string Publisher { get; }
    public StartupSource Source { get; }
    public string ApprovedValueName { get; }

    public string Location => Source.Display;
    public bool RequiresAdmin => Source.RequiresAdmin;

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (SetProperty(ref _isEnabled, value))
            {
                OnPropertyChanged(nameof(StatusText));
            }
        }
    }

    public string StatusText => IsEnabled ? "Enabled" : "Disabled";

    /// <summary>Tells the UI to re-read <see cref="IsEnabled"/>, used to undo a toggle that failed.</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(IsEnabled));
        OnPropertyChanged(nameof(StatusText));
    }
}
