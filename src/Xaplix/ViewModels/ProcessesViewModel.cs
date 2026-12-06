using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using Xaplix.Core;
using Xaplix.Helpers;
using Xaplix.Models;
using Xaplix.Services;

namespace Xaplix.ViewModels;

public sealed class ProcessesViewModel : ObservableObject, IActivatable
{
    // Ending any of these can crash or log off Windows, so the app refuses to.
    private static readonly HashSet<string> CriticalProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "smss", "csrss", "wininit", "winlogon", "services", "lsass",
        "svchost", "fontdrvhost", "dwm", "Memory Compression", "LsaIso", "MsMpEng", "Secure System",
    };

    private string _searchText = string.Empty;
    private ProcessItem? _selectedProcess;
    private string _summary = string.Empty;

    public ProcessesViewModel()
    {
        View = CollectionViewSource.GetDefaultView(Processes);
        View.Filter = Matches;
        View.SortDescriptions.Add(new SortDescription(nameof(ProcessItem.MemoryBytes), ListSortDirection.Descending));

        RefreshCommand = new AsyncRelayCommand(RefreshAsync);
        EndProcessCommand = new AsyncRelayCommand(EndProcessAsync, () => SelectedProcess is not null);
    }

    public BulkObservableCollection<ProcessItem> Processes { get; } = new();
    public ICollectionView View { get; }

    public ICommand RefreshCommand { get; }
    public ICommand EndProcessCommand { get; }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                View.Refresh();
            }
        }
    }

    public ProcessItem? SelectedProcess
    {
        get => _selectedProcess;
        set => SetProperty(ref _selectedProcess, value);
    }

    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    public void OnActivated() => RefreshCommand.Execute(null);

    private bool Matches(object obj)
    {
        var search = _searchText.AsSpan().Trim();
        return search.IsEmpty || (obj is ProcessItem p && p.Name.AsSpan().Contains(search, StringComparison.OrdinalIgnoreCase));
    }

    private async Task RefreshAsync()
    {
        var list = await Task.Run(() =>
        {
            var result = new List<ProcessItem>();
            foreach (var process in Process.GetProcesses())
            {
                using (process)
                {
                    try
                    {
                        if (process.Id != 0)
                        {
                            result.Add(new ProcessItem(process.ProcessName, process.Id, process.WorkingSet64));
                        }
                    }
                    catch
                    {
                        // Exited while we were reading it.
                    }
                }
            }

            return result;
        });

        // One notification for the whole list: the sorted, filtered view re-sorts and redraws once.
        Processes.ReplaceAll(list);

        var (total, available, _) = SystemInfoService.GetMemory();
        Summary = $"{list.Count} processes · {ByteFormatter.Format(total - available)} of {ByteFormatter.Format(total)} memory in use";
    }

    private async Task EndProcessAsync()
    {
        if (SelectedProcess is not { } target)
        {
            return;
        }

        if (CriticalProcesses.Contains(target.Name) || target.Id == Environment.ProcessId)
        {
            MessageBox.Show($"\"{target.Name}\" is needed by Windows (or by Xaplix itself), so it can't be ended here.",
                "Xaplix", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var answer = MessageBox.Show(
            $"End \"{target.Name}\" (PID {target.Id})?\n\nAny unsaved work in this app will be lost.",
            "Xaplix · End process", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            using var process = Process.GetProcessById(target.Id);
            process.Kill(entireProcessTree: false);
            await process.WaitForExitAsync(new CancellationTokenSource(TimeSpan.FromSeconds(5)).Token);
        }
        catch (ArgumentException)
        {
            // Already exited.
        }
        catch (OperationCanceledException)
        {
            // Still closing: the refresh below shows the current state.
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Could not end \"{target.Name}\".\n\n{ex.Message}\n\nTry \"Run as administrator\" in the sidebar.",
                "Xaplix", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        await RefreshAsync();
    }
}
