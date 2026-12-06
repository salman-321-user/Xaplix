using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using Xaplix.Core;
using Xaplix.Helpers;
using Xaplix.Models;
using Xaplix.Services;

namespace Xaplix.ViewModels;

public sealed class CleanerViewModel : ObservableObject
{
    private bool _isBusy;
    private double _progress;
    private long _totalFound;
    private string _statusText = "Choose what to clean, then press Scan.";

    public CleanerViewModel(bool isAdmin)
    {
        Categories = new ObservableCollection<JunkCategory>(JunkCleanerService.CreateCategories());
        foreach (var category in Categories)
        {
            category.IsAvailable = !category.RequiresAdmin || isAdmin;
            category.IsSelected = category.IsAvailable && category.DefaultSelected;
            if (!category.IsAvailable)
            {
                category.Status = "Needs administrator";
            }
        }

        ScanCommand = new AsyncRelayCommand(ScanAsync, () => !IsBusy);
        CleanCommand = new AsyncRelayCommand(CleanAsync, () => !IsBusy && Categories.Any(c => c.IsSelected && c.IsScanned && c.FileCount > 0));
        SelectAllCommand = new RelayCommand(() => SetAll(true), () => !IsBusy);
        SelectNoneCommand = new RelayCommand(() => SetAll(false), () => !IsBusy);
    }

    public ObservableCollection<JunkCategory> Categories { get; }

    public AsyncRelayCommand ScanCommand { get; }
    public AsyncRelayCommand CleanCommand { get; }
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

    public double Progress
    {
        get => _progress;
        private set => SetProperty(ref _progress, value);
    }

    public long TotalFound
    {
        get => _totalFound;
        private set => SetProperty(ref _totalFound, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    private void SetAll(bool selected)
    {
        foreach (var category in Categories.Where(c => c.IsAvailable))
        {
            category.IsSelected = selected;
        }
    }

    private async Task ScanAsync()
    {
        var selected = Categories.Where(c => c.IsSelected && c.IsAvailable).ToList();
        if (selected.Count == 0)
        {
            StatusText = "Select at least one item to scan.";
            return;
        }

        IsBusy = true;
        Progress = 0;
        TotalFound = 0;

        try
        {
            // The categories live in different folders, so scan them all at the same time.
            // Each result is applied on the UI thread as soon as it is ready.
            StatusText = "Scanning…";
            int finished = 0;
            long total = 0;

            // Too many scans at once make a slow disk thrash, so the number depends on the PC.
            using var gate = new SemaphoreSlim(Fx.MaxParallelScans);

            async Task ScanOneAsync(JunkCategory category)
            {
                category.Status = "Waiting…";
                await gate.WaitAsync();
                category.Status = "Scanning…";
                try
                {
                    if (category.Kind == JunkKind.RecycleBin)
                    {
                        var (size, count) = await Task.Run(SystemInfoService.GetRecycleBinInfo);
                        category.Files = new List<FileEntry>();
                        category.SizeBytes = size;
                        category.FileCount = (int)Math.Min(count, int.MaxValue);
                    }
                    else
                    {
                        var (files, size) = await Task.Run(() => JunkCleanerService.Scan(category));
                        category.Files = files;
                        category.SizeBytes = size;
                        category.FileCount = files.Count;
                    }

                    category.IsScanned = true;
                    category.Status = category.FileCount == 0
                        ? "Already clean"
                        : $"{category.FileCount:N0} item(s) found";

                    if (category.FileCount > 0 && await Task.Run(() => IsRunning(category.LockingProcess)))
                    {
                        category.Status += " · close the browser first";
                    }

                    total += category.SizeBytes;
                }
                catch (Exception ex)
                {
                    category.Status = "Scan failed: " + ex.Message;
                }
                finally
                {
                    gate.Release();
                }

                // Continuations run on the UI thread, so these updates never race.
                finished++;
                TotalFound = total;
                Progress = finished * 100.0 / selected.Count;
            }

            await Task.WhenAll(selected.Select(ScanOneAsync));

            StatusText = TotalFound > 0
                ? $"Found {ByteFormatter.Format(TotalFound)} of junk. Review the list, then press Clean."
                : "Nothing to clean. Your PC is already tidy!";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task CleanAsync()
    {
        var toClean = Categories.Where(c => c.IsSelected && c.IsAvailable && c.IsScanned && c.FileCount > 0).ToList();
        if (toClean.Count == 0)
        {
            return;
        }

        long size = toClean.Sum(c => c.SizeBytes);
        var answer = MessageBox.Show(
            $"Delete {ByteFormatter.Format(size)} of junk files?\n\nFiles that are in use will be skipped. This cannot be undone.",
            "Xaplix · Clean",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        IsBusy = true;
        Progress = 0;
        long totalFreed = 0;
        int totalSkipped = 0;

        try
        {
            for (int i = 0; i < toClean.Count; i++)
            {
                var category = toClean[i];
                category.Status = "Cleaning…";
                StatusText = $"Cleaning {category.Name}…";

                try
                {
                    var result = await Task.Run(() => JunkCleanerService.Clean(category));
                    totalFreed += result.FreedBytes;
                    totalSkipped += result.FailedFiles;

                    category.Status = result.FailedFiles > 0
                        ? $"Freed {ByteFormatter.Format(result.FreedBytes)} · {result.FailedFiles:N0} in use, skipped"
                        : $"Freed {ByteFormatter.Format(result.FreedBytes)}";
                }
                catch (Exception ex)
                {
                    category.Status = "Clean failed: " + ex.Message;
                }

                category.Files = new List<FileEntry>();
                category.SizeBytes = 0;
                category.FileCount = 0;
                Progress = (i + 1) * 100.0 / toClean.Count;
            }

            TotalFound = 0;
            StatsService.RecordClean(totalFreed);
            StatusText = totalSkipped > 0
                ? $"Done! Freed {ByteFormatter.Format(totalFreed)}. {totalSkipped:N0} file(s) were in use and were skipped."
                : $"Done! Freed {ByteFormatter.Format(totalFreed)}.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static bool IsRunning(string? processName)
    {
        if (string.IsNullOrEmpty(processName))
        {
            return false;
        }

        var processes = Process.GetProcessesByName(processName);
        foreach (var p in processes)
        {
            p.Dispose();
        }

        return processes.Length > 0;
    }
}
