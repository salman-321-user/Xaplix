using System.Windows;
using System.Windows.Input;
using Xaplix.Core;
using Xaplix.Helpers;
using Xaplix.Models;
using Xaplix.Services;

namespace Xaplix.ViewModels;

public sealed class MemoryViewModel : ObservableObject, IActivatable
{
    private bool _isBusy;
    private bool _compactMemory = true;
    private double _ramUsage;
    private string _ramText = string.Empty;
    private string _statusText = "Looking for apps running in the background…";
    private string _summary = string.Empty;

    public MemoryViewModel()
    {
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsBusy);
        FreeUpCommand = new AsyncRelayCommand(FreeUpAsync, () => !IsBusy);
        SelectAllCommand = new RelayCommand(() => SetAll(true), () => !IsBusy);
        SelectNoneCommand = new RelayCommand(() => SetAll(false), () => !IsBusy);
    }

    public BulkObservableCollection<BackgroundApp> Apps { get; } = new();

    public ICommand RefreshCommand { get; }
    public ICommand FreeUpCommand { get; }
    public ICommand SelectAllCommand { get; }
    public ICommand SelectNoneCommand { get; }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    /// <summary>Also ask every running app to give back memory it isn't using.</summary>
    public bool CompactMemory
    {
        get => _compactMemory;
        set => SetProperty(ref _compactMemory, value);
    }

    public double RamUsage
    {
        get => _ramUsage;
        private set => SetProperty(ref _ramUsage, value);
    }

    public string RamText
    {
        get => _ramText;
        private set => SetProperty(ref _ramText, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    public void OnActivated()
    {
        if (!IsBusy)
        {
            RefreshCommand.Execute(null);
        }
    }

    private void SetAll(bool selected)
    {
        foreach (var app in Apps)
        {
            app.IsSelected = selected;
        }
    }

    private void UpdateMemory()
    {
        var (total, available, load) = SystemInfoService.GetMemory();
        RamUsage = load;
        RamText = $"{ByteFormatter.Format(total - available)} of {ByteFormatter.Format(total)} in use";
    }

    private async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            UpdateMemory();
            var apps = await Task.Run(MemoryService.FindBackgroundApps);
            Apps.ReplaceAll(apps);

            long total = apps.Sum(a => a.MemoryBytes);
            Summary = apps.Count == 0
                ? "No background apps found."
                : $"{apps.Count} background app(s) using {ByteFormatter.Format(total)}";
            StatusText = apps.Count == 0
                ? "No extra apps are running in the background. You can still compact memory."
                : "These apps run without a window. The ones you probably don't need are ticked. Untick any you use.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task FreeUpAsync()
    {
        var toClose = Apps.Where(a => a.IsSelected).ToList();
        if (toClose.Count == 0 && !CompactMemory)
        {
            StatusText = "Tick the apps to close, or turn on \"Compact memory\".";
            return;
        }

        if (toClose.Count > 0)
        {
            var names = string.Join("\n", toClose.Take(12).Select(a => "• " + a.Name));
            if (toClose.Count > 12)
            {
                names += $"\n…and {toClose.Count - 12} more";
            }

            var answer = MessageBox.Show(
                $"Close these background apps?\n\n{names}\n\nThey will start again the next time you open them or restart the PC.",
                "Xaplix · Free up RAM", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
            {
                return;
            }
        }

        IsBusy = true;
        try
        {
            var before = SystemInfoService.GetMemory().Available;
            int failedApps = 0;

            foreach (var app in toClose)
            {
                app.Status = "Closing…";
                StatusText = $"Closing {app.Name}…";
                int failed = await Task.Run(() => MemoryService.Close(app));
                app.Status = failed == 0 ? "Closed" : "Could not close";
                if (failed > 0)
                {
                    failedApps++;
                }
            }

            int trimmed = 0;
            if (CompactMemory)
            {
                StatusText = "Compacting memory…";
                trimmed = await Task.Run(MemoryService.TrimWorkingSets);
            }

            // Give Windows a moment to count the memory it got back.
            await Task.Delay(800);
            var after = SystemInfoService.GetMemory().Available;
            long freed = after > before ? (long)(after - before) : 0;

            await RefreshAsync();

            var text = $"Freed {ByteFormatter.Format(freed)} of RAM.";
            if (toClose.Count > 0)
            {
                text += $" Closed {toClose.Count - failedApps} app(s).";
            }

            if (failedApps > 0)
            {
                text += $" {failedApps} could not be closed; try \"Run as administrator\".";
            }

            if (trimmed > 0)
            {
                text += $" Compacted {trimmed} running apps.";
            }

            StatusText = text;
            HistoryService.Add("RAM boost", toClose.Count > 0
                ? $"Closed {toClose.Count - failedApps} background app(s)" + (CompactMemory ? " and compacted memory" : string.Empty)
                : "Compacted memory", freed, isDiskSpace: false);
        }
        finally
        {
            IsBusy = false;
        }
    }
}
