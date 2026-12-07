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

public enum AppSort
{
    Size,
    Name,
    Date,
}

public sealed class AppsViewModel : ObservableObject, IActivatable
{
    private string _searchText = string.Empty;
    private string _summary = "Loading apps…";
    private AppSort _sort = AppSort.Size;
    private bool _loaded;
    private CancellationTokenSource? _measureCts;

    public AppsViewModel()
    {
        View = CollectionViewSource.GetDefaultView(Apps);
        View.Filter = Matches;
        ApplySort();

        RefreshCommand = new AsyncRelayCommand(RefreshAsync);
        UninstallCommand = new AsyncRelayCommand(p => UninstallAsync((InstalledApp)p!), p => p is InstalledApp);
        OpenFolderCommand = new RelayCommand(p =>
        {
            if (p is InstalledApp { HasLocation: true } app)
            {
                ShellHelper.Open(app.InstallLocation);
            }
        });
        CycleSortCommand = new RelayCommand(() =>
        {
            Sort = Sort switch
            {
                AppSort.Size => AppSort.Name,
                AppSort.Name => AppSort.Date,
                _ => AppSort.Size,
            };
        });
        OpenStoreAppsCommand = new RelayCommand(() => ShellHelper.Open("ms-settings:appsfeatures"));
    }

    public BulkObservableCollection<InstalledApp> Apps { get; } = new();
    public ICollectionView View { get; }

    public ICommand RefreshCommand { get; }
    public ICommand UninstallCommand { get; }
    public ICommand OpenFolderCommand { get; }
    public ICommand CycleSortCommand { get; }
    public ICommand OpenStoreAppsCommand { get; }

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

    public AppSort Sort
    {
        get => _sort;
        private set
        {
            if (SetProperty(ref _sort, value))
            {
                ApplySort();
                OnPropertyChanged(nameof(SortText));
            }
        }
    }

    public string SortText => _sort switch
    {
        AppSort.Size => "Sort: biggest first",
        AppSort.Name => "Sort: name",
        _ => "Sort: newest first",
    };

    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    public void OnActivated()
    {
        if (!_loaded)
        {
            RefreshCommand.Execute(null);
        }
    }

    private void ApplySort()
    {
        using (View.DeferRefresh())
        {
            View.SortDescriptions.Clear();
            switch (_sort)
            {
                case AppSort.Size:
                    View.SortDescriptions.Add(new SortDescription(nameof(InstalledApp.SizeBytes), ListSortDirection.Descending));
                    break;
                case AppSort.Date:
                    View.SortDescriptions.Add(new SortDescription(nameof(InstalledApp.InstallDate), ListSortDirection.Descending));
                    break;
            }

            View.SortDescriptions.Add(new SortDescription(nameof(InstalledApp.Name), ListSortDirection.Ascending));
        }
    }

    private bool Matches(object obj)
    {
        var search = _searchText.AsSpan().Trim();
        return search.IsEmpty || (obj is InstalledApp a
            && (a.Name.AsSpan().Contains(search, StringComparison.OrdinalIgnoreCase)
                || a.Publisher.AsSpan().Contains(search, StringComparison.OrdinalIgnoreCase)));
    }

    private async Task RefreshAsync()
    {
        _measureCts?.Cancel();
        _loaded = true;
        Summary = "Loading apps…";

        var apps = await Task.Run(InstalledAppsService.GetApps);
        foreach (var app in apps.Where(a => a.SizeBytes == 0 && a.HasLocation))
        {
            app.SizeIsEstimate = true;
        }

        Apps.ReplaceAll(apps);
        UpdateSummary();

        // Icons and missing sizes are filled in afterwards, so the list shows up straight away.
        var cts = _measureCts = new CancellationTokenSource();
        _ = LoadIconsAsync(apps, cts.Token);
        await MeasureMissingSizesAsync(apps, cts.Token);

        // Microsoft Store apps come from PowerShell, which takes a few seconds: add them when ready.
        Summary += "  ·  adding Store apps…";
        var store = await StoreAppsService.GetAppsAsync();
        if (cts.IsCancellationRequested)
        {
            return;
        }

        foreach (var app in store.Where(a => a.HasLocation))
        {
            app.SizeIsEstimate = true;
        }

        Apps.ReplaceAll(Apps.Concat(store).ToList());
        UpdateSummary();
        _ = LoadIconsAsync(store, cts.Token);
        await MeasureMissingSizesAsync(store, cts.Token);
    }

    private static Task LoadIconsAsync(List<InstalledApp> apps, CancellationToken token) => Task.Run(() =>
    {
        foreach (var app in apps)
        {
            if (token.IsCancellationRequested)
            {
                return;
            }

            if (!string.IsNullOrEmpty(app.IconReference))
            {
                var (path, index) = IconHelper.ParseIconReference(app.IconReference);
                app.Icon = IconHelper.Load(path, index);
            }
            else if (app.IsStoreApp)
            {
                app.Icon = StoreAppsService.LoadLogo(app.LogoPath);
            }
        }
    }, token);

    private async Task MeasureMissingSizesAsync(List<InstalledApp> apps, CancellationToken token)
    {
        var missing = apps.Where(a => a.SizeIsEstimate).ToList();
        if (missing.Count == 0)
        {
            return;
        }

        using var gate = new SemaphoreSlim(Fx.MaxParallelScans);
        try
        {
            await Task.WhenAll(missing.Select(async app =>
            {
                await gate.WaitAsync(token);
                try
                {
                    app.SizeBytes = await Task.Run(() => InstalledAppsService.MeasureFolder(app.InstallLocation, token), token);
                }
                finally
                {
                    gate.Release();
                }

                app.SizeIsEstimate = false;
            }));
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (_sort == AppSort.Size)
        {
            View.Refresh();
        }

        UpdateSummary();
    }

    private void UpdateSummary()
    {
        long total = Apps.Sum(a => a.SizeBytes);
        long biggest = Math.Max(1, Apps.Count == 0 ? 1 : Apps.Max(a => a.SizeBytes));
        foreach (var app in Apps)
        {
            app.SizeShare = (double)app.SizeBytes / biggest;
        }

        Summary = $"{Apps.Count} apps · {ByteFormatter.Format(total)} in total";
    }

    private async Task UninstallAsync(InstalledApp app)
    {
        var answer = MessageBox.Show(
            app.IsStoreApp
                ? $"Uninstall \"{app.Name}\"?\n\nThis Microsoft Store app is removed for your account. You can install it again from the Store."
                : $"Uninstall \"{app.Name}\"?\n\nIts own uninstaller will open. Follow its steps to finish.",
            "Xaplix · Uninstall", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        bool removed = app.IsStoreApp ? await RemoveStoreAppAsync(app) : await RunUninstallerAsync(app);
        if (!removed)
        {
            return;
        }

        Apps.Remove(app);
        UpdateSummary();
        HistoryService.Add("Uninstall", $"Uninstalled {app.Name}", 0);

        if (!app.IsStoreApp)
        {
            await OfferLeftoverCleanupAsync(app);
        }
    }

    private static async Task<bool> RemoveStoreAppAsync(InstalledApp app)
    {
        app.Status = "Uninstalling…";
        var error = await StoreAppsService.RemoveAsync(app.PackageFullName);
        if (error is null)
        {
            return true;
        }

        app.Status = "Not removed";
        MessageBox.Show($"\"{app.Name}\" could not be removed.\n\n{error}", "Xaplix", MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    private static async Task<bool> RunUninstallerAsync(InstalledApp app)
    {
        var (file, args) = InstalledAppsService.ParseCommand(app.UninstallCommand);
        Process? process;
        try
        {
            process = Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true });
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            app.Status = "Cancelled";
            return false; // The user said no to the administrator prompt.
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not start the uninstaller for \"{app.Name}\".\n\n{ex.Message}\n\nYou can also remove it in Windows Settings > Apps.",
                "Xaplix", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        app.Status = "Uninstalling…";
        var started = DateTime.UtcNow;
        using (process)
        {
            if (process is not null)
            {
                await process.WaitForExitAsync();
            }
        }

        if (app.Key is not { } key)
        {
            return true;
        }

        // Many uninstallers copy themselves elsewhere and exit straight away, so keep checking for a while.
        var waitUntil = DateTime.UtcNow - started < TimeSpan.FromSeconds(5)
            ? DateTime.UtcNow.AddMinutes(3)
            : DateTime.UtcNow.AddSeconds(4);
        while (InstalledAppsService.IsStillInstalled(key) && DateTime.UtcNow < waitUntil)
        {
            await Task.Delay(1500);
        }

        if (InstalledAppsService.IsStillInstalled(key))
        {
            app.Status = "Still installed";
            return false;
        }

        return true;
    }

    /// <summary>Uninstallers often leave folders behind; offer to move them to the Recycle Bin.</summary>
    private static async Task OfferLeftoverCleanupAsync(InstalledApp app)
    {
        var leftovers = await Task.Run(() => StoreAppsService.FindLeftovers(app));
        if (leftovers.Count == 0)
        {
            return;
        }

        long total = leftovers.Sum(l => l.Size);
        var list = string.Join("\n", leftovers.Take(8).Select(l => $"• {l.Path}  ({ByteFormatter.Format(l.Size)})"));
        var answer = MessageBox.Show(
            $"\"{app.Name}\" left {leftovers.Count} folder(s) behind ({ByteFormatter.Format(total)}):\n\n{list}\n\nMove them to the Recycle Bin? You can restore them from there.",
            "Xaplix · Leftover files", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        var paths = leftovers.Select(l => l.Path).ToList();
        int moved = await Task.Run(() => RecycleBin.Send(paths));
        long freed = leftovers.Where(l => !System.IO.Directory.Exists(l.Path)).Sum(l => l.Size);
        HistoryService.Add("Leftovers", $"Removed {moved} leftover folder(s) of {app.Name}", freed);
        if (moved < paths.Count)
        {
            MessageBox.Show("Some folders are in use and were kept. Try again after restarting the PC.", "Xaplix",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
