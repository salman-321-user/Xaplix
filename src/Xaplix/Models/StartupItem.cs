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

    /// <summary>For a scheduled task: its path in Task Scheduler, such as \Vendor\Updater. Null for registry and Startup folder items.</summary>
    public string? TaskPath { get; init; }
    public bool IsTask => TaskPath is not null;

    private bool _isDelayed;

    /// <summary>Started by Xaplix a minute after sign-in, instead of by Windows straight away.</summary>
    public bool IsDelayed
    {
        get => _isDelayed;
        set
        {
            if (SetProperty(ref _isDelayed, value))
            {
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(DelayText));
                OnPropertyChanged(nameof(CanDelay));
            }
        }
    }

    /// <summary>Only registry and Startup folder items can be delayed.</summary>
    public bool CanDelay => !IsTask && (IsEnabled || IsDelayed);
    public string DelayText => IsDelayed ? "Start right away" : "Delay";

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (SetProperty(ref _isEnabled, value))
            {
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(CanDelay));
            }
        }
    }

    public string StatusText => IsDelayed ? "Delayed" : IsEnabled ? "Enabled" : "Disabled";

    /// <summary>Tells the UI to re-read <see cref="IsEnabled"/>, used to undo a toggle that failed.</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(IsEnabled));
        OnPropertyChanged(nameof(StatusText));
    }
}
