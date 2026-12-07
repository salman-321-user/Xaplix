using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using Xaplix.Core;
using Xaplix.Helpers;
using Xaplix.Models;
using Xaplix.Services;

namespace Xaplix.ViewModels;

/// <summary>A place to scan: a drive, the user's folders or a folder the user picked.</summary>
public sealed record ScanLocation(string Title, IReadOnlyList<string> Paths);

/// <summary>The Disk Space page: large file finder and duplicate file finder.</summary>
public sealed class DiskSpaceViewModel : ObservableObject
{
    private static readonly long[] MinSizes = { 50L << 20, 100L << 20, 500L << 20, 1L << 30 };

    private bool _showDuplicates;
    private bool _isBusy;
    private CancellationTokenSource? _cts;
    private ScanLocation? _largeLocation;
    private ScanLocation? _dupLocation;
    private int _minSizeIndex = 1;
    private string _largeStatus = "Choose a drive or folder, then press Scan.";
    private string _dupStatus = "Duplicates are looked for in your Desktop, Documents, Downloads, Pictures, Videos and Music folders.";

    public DiskSpaceViewModel()
    {
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            LargeLocations.Add(new ScanLocation(drive.Name.TrimEnd('\\'), new[] { drive.RootDirectory.FullName }));
        }

        LargeLocations.Add(new ScanLocation("My folders", DiskSpaceService.DefaultUserFolders()));
        _largeLocation = LargeLocations.FirstOrDefault();

        DupLocations.Add(new ScanLocation("My folders", DiskSpaceService.DefaultUserFolders()));
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            DupLocations.Add(new ScanLocation(drive.Name.TrimEnd('\\'), new[] { drive.RootDirectory.FullName }));
        }

        _dupLocation = DupLocations[0];

        ShowLargeCommand = new RelayCommand(() => ShowDuplicates = false);
        ShowDuplicatesCommand = new RelayCommand(() => ShowDuplicates = true);
        PickLargeLocationCommand = new RelayCommand(p => { if (p is ScanLocation l) { LargeLocation = l; } }, _ => !IsBusy);
        PickDupLocationCommand = new RelayCommand(p => { if (p is ScanLocation l) { DupLocation = l; } }, _ => !IsBusy);
        BrowseLargeCommand = new RelayCommand(() => Browse(LargeLocations, l => LargeLocation = l), () => !IsBusy);
        BrowseDupCommand = new RelayCommand(() => Browse(DupLocations, l => DupLocation = l), () => !IsBusy);
        CycleMinSizeCommand = new RelayCommand(() =>
        {
            _minSizeIndex = (_minSizeIndex + 1) % MinSizes.Length;
            OnPropertyChanged(nameof(MinSizeText));
        }, () => !IsBusy);

        ScanLargeCommand = new AsyncRelayCommand(ScanLargeAsync, () => !IsBusy && LargeLocation is not null);
        ScanDuplicatesCommand = new AsyncRelayCommand(ScanDuplicatesAsync, () => !IsBusy && DupLocation is not null);
        CancelCommand = new RelayCommand(() => _cts?.Cancel(), () => IsBusy);

        OpenLocationCommand = new RelayCommand(p =>
        {
            var path = p switch { LargeFile f => f.Path, DuplicateFile d => d.Path, FolderSize s => s.Path, _ => null };
            if (path is not null)
            {
                if (Directory.Exists(path))
                {
                    ShellHelper.Open(path);
                }
                else
                {
                    ShellHelper.ShowInExplorer(path);
                }
            }
        });
        DeleteLargeCommand = new AsyncRelayCommand(p => DeleteLargeAsync((LargeFile)p!), p => p is LargeFile { CanDelete: true });
        DeleteDuplicatesCommand = new AsyncRelayCommand(DeleteDuplicatesAsync, () => !IsBusy && Duplicates.Any(g => g.Files.Any(f => f.IsSelected)));
    }

    public ObservableCollection<ScanLocation> LargeLocations { get; } = new();
    public ObservableCollection<ScanLocation> DupLocations { get; } = new();
    public BulkObservableCollection<LargeFile> LargeFiles { get; } = new();
    public BulkObservableCollection<FolderSize> Folders { get; } = new();
    public BulkObservableCollection<DuplicateGroup> Duplicates { get; } = new();

    public ICommand ShowLargeCommand { get; }
    public ICommand ShowDuplicatesCommand { get; }
    public ICommand PickLargeLocationCommand { get; }
    public ICommand PickDupLocationCommand { get; }
    public ICommand BrowseLargeCommand { get; }
    public ICommand BrowseDupCommand { get; }
    public ICommand CycleMinSizeCommand { get; }
    public ICommand ScanLargeCommand { get; }
    public ICommand ScanDuplicatesCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand OpenLocationCommand { get; }
    public ICommand DeleteLargeCommand { get; }
    public ICommand DeleteDuplicatesCommand { get; }

    public bool ShowDuplicates
    {
        get => _showDuplicates;
        set => SetProperty(ref _showDuplicates, value);
    }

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

    public ScanLocation? LargeLocation
    {
        get => _largeLocation;
        set => SetProperty(ref _largeLocation, value);
    }

    public ScanLocation? DupLocation
    {
        get => _dupLocation;
        set => SetProperty(ref _dupLocation, value);
    }

    public string MinSizeText => "Bigger than " + MinSizeValue;

    private string MinSizeValue => ByteFormatter.Format(MinSizes[_minSizeIndex]);

    public string LargeStatus
    {
        get => _largeStatus;
        private set => SetProperty(ref _largeStatus, value);
    }

    public string DupStatus
    {
        get => _dupStatus;
        private set => SetProperty(ref _dupStatus, value);
    }

    private static void Browse(ObservableCollection<ScanLocation> list, Action<ScanLocation> select)
    {
        var dialog = new OpenFolderDialog { Title = "Choose a folder to scan" };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var location = new ScanLocation(Path.GetFileName(dialog.FolderName.TrimEnd('\\')) is { Length: > 0 } n ? n : dialog.FolderName,
            new[] { dialog.FolderName });
        list.Add(location);
        select(location);
    }

    private async Task ScanLargeAsync()
    {
        var location = LargeLocation!;
        long minSize = MinSizes[_minSizeIndex];
        IsBusy = true;
        _cts = new CancellationTokenSource();
        var progress = new Progress<int>(n => LargeStatus = $"Looking through {location.Title}… {n:N0} files so far");
        try
        {
            var files = new List<LargeFile>();
            var folders = new List<FolderSize>();
            foreach (var root in location.Paths)
            {
                var token = _cts.Token;
                var (f, d) = await Task.Run(() => DiskSpaceService.FindLargeFiles(root, minSize, 300, progress, token), token);
                files.AddRange(f);
                folders.AddRange(d);
            }

            files = files.OrderByDescending(f => f.Size).Take(300).ToList();
            long biggest = Math.Max(1, files.Count > 0 ? files[0].Size : 1);
            files.ForEach(f => f.SizeShare = (double)f.Size / biggest);

            LargeFiles.ReplaceAll(files);
            Folders.ReplaceAll(folders.OrderByDescending(f => f.Size).Take(12));
            LargeStatus = files.Count == 0
                ? $"No files bigger than {MinSizeValue} in {location.Title}."
                : $"{files.Count} files bigger than {MinSizeValue}, {ByteFormatter.Format(files.Sum(f => f.Size))} in total. Files of installed programs can't be deleted here.";
        }
        catch (OperationCanceledException)
        {
            LargeStatus = "Scan stopped.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task DeleteLargeAsync(LargeFile file)
    {
        var answer = MessageBox.Show(
            $"Move \"{file.Name}\" ({file.SizeText}) to the Recycle Bin?\n\nYou can restore it from there until you empty the bin.",
            "Xaplix · Delete file", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        file.Status = "Deleting…";
        bool ok = await Task.Run(() => RecycleBin.Send(file.Path));
        if (ok)
        {
            LargeFiles.Remove(file);
            HistoryService.Add("Large file", $"Moved {file.Name} to the Recycle Bin", file.Size);
        }
        else
        {
            file.Status = "In use, not deleted";
        }
    }

    private async Task ScanDuplicatesAsync()
    {
        var location = DupLocation!;
        IsBusy = true;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        var progress = new Progress<string>(s => DupStatus = s);
        try
        {
            var groups = await Task.Run(() => DiskSpaceService.FindDuplicates(location.Paths, 1L << 20, progress, token), token);
            Duplicates.ReplaceAll(groups);
            long wasted = groups.Sum(g => g.WastedBytes);
            DupStatus = groups.Count == 0
                ? $"No duplicate files (1 MB or bigger) in {location.Title}."
                : $"{groups.Count} sets of identical files, wasting {ByteFormatter.Format(wasted)}. The oldest copy of each is kept; the ticked copies go to the Recycle Bin.";
        }
        catch (OperationCanceledException)
        {
            DupStatus = "Scan stopped.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task DeleteDuplicatesAsync()
    {
        var selected = Duplicates.SelectMany(g => g.Files.Where(f => f.IsSelected).Select(f => (Group: g, File: f))).ToList();
        long size = selected.Sum(s => s.Group.Size);

        // Never remove every copy of a file.
        if (Duplicates.Any(g => g.Files.All(f => f.IsSelected)))
        {
            MessageBox.Show("In at least one set, every copy is ticked. Untick one copy in each set so it is kept.",
                "Xaplix", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var answer = MessageBox.Show(
            $"Move {selected.Count} duplicate file(s) ({ByteFormatter.Format(size)}) to the Recycle Bin?\n\nOne copy of each file is kept, and you can restore these from the Recycle Bin.",
            "Xaplix · Remove duplicates", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        IsBusy = true;
        try
        {
            DupStatus = "Moving duplicates to the Recycle Bin…";
            var paths = selected.Select(s => s.File.Path).ToList();
            await Task.Run(() => RecycleBin.Send(paths));

            long freed = selected.Where(s => !File.Exists(s.File.Path)).Sum(s => s.Group.Size);
            int failed = selected.Count(s => File.Exists(s.File.Path));

            var remaining = Duplicates
                .Select(g => new DuplicateGroup(g.Size, g.Files.Where(f => File.Exists(f.Path)).ToList()))
                .Where(g => g.Files.Count > 1)
                .ToList();
            Duplicates.ReplaceAll(remaining);

            HistoryService.Add("Duplicates", $"Moved {selected.Count - failed} duplicate file(s) to the Recycle Bin", freed);
            DupStatus = failed == 0
                ? $"Done! {ByteFormatter.Format(freed)} moved to the Recycle Bin."
                : $"Moved {ByteFormatter.Format(freed)} to the Recycle Bin. {failed} file(s) were in use and were kept.";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
