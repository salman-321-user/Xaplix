using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Threading;
using Xaplix.Core;
using Xaplix.Helpers;
using Xaplix.Models;
using Xaplix.Services;

namespace Xaplix.ViewModels;

public sealed class DashboardViewModel : ObservableObject, IActivatable
{
    private readonly MainViewModel _main;
    private readonly CpuUsageSampler _cpuSampler = new();
    private readonly DispatcherTimer _timer;

    private double _cpuUsage;
    private double _ramUsage;
    private string _ramText = string.Empty;
    private string _uptime = string.Empty;
    private string _totalCleanedText = "0 B";
    private string _lastCleanedText = "Never";

    public DashboardViewModel(MainViewModel main)
    {
        _main = main;

        OsName = SystemInfoService.GetOsName();
        CpuName = SystemInfoService.GetCpuName();
        MachineName = Environment.MachineName;
        UserName = Environment.UserName;
        LogicalProcessors = $"{Environment.ProcessorCount} logical processors";
        var (totalRam, _, _) = SystemInfoService.GetMemory();
        TotalRamText = ByteFormatter.Format(totalRam);

        Tools = new ObservableCollection<ToolItem>
        {
            new("Disk Cleanup", "", "cleanmgr.exe"),
            new("Optimize Drives", "", "dfrgui.exe"),
            new("Storage Sense", "", "ms-settings:storagesense"),
            new("Windows Update", "", "ms-settings:windowsupdate"),
            new("Windows Security", "", "windowsdefender:"),
            new("Task Manager", "", "taskmgr.exe"),
        };

        SmartScanCommand = new RelayCommand(() =>
        {
            _main.NavigateTo(_main.Cleaner);
            _main.Cleaner.ScanCommand.Execute(null);
        });
        SecurityCheckCommand = new RelayCommand(() => _main.NavigateTo(_main.Security));
        OpenToolCommand = new RelayCommand(p =>
        {
            if (p is string target)
            {
                ShellHelper.Open(target);
            }
        });

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _timer.Tick += (_, _) => UpdateLiveStats();
        // The timer is started by OnActivated, and only runs while the dashboard is on screen.
    }

    public string Greeting => $"Welcome back, {UserName}. Here's how your PC is doing.";
    public string OsName { get; }
    public string CpuName { get; }
    public string MachineName { get; }
    public string UserName { get; }
    public string LogicalProcessors { get; }
    public string TotalRamText { get; }

    public ObservableCollection<DriveItem> Drives { get; } = new();
    public ObservableCollection<ToolItem> Tools { get; }

    public ICommand SmartScanCommand { get; }
    public ICommand SecurityCheckCommand { get; }
    public ICommand OpenToolCommand { get; }

    public double CpuUsage
    {
        get => _cpuUsage;
        private set => SetProperty(ref _cpuUsage, value);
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

    public string Uptime
    {
        get => _uptime;
        private set => SetProperty(ref _uptime, value);
    }

    public string TotalCleanedText
    {
        get => _totalCleanedText;
        private set => SetProperty(ref _totalCleanedText, value);
    }

    public string LastCleanedText
    {
        get => _lastCleanedText;
        private set => SetProperty(ref _lastCleanedText, value);
    }

    public void OnActivated()
    {
        _ = LoadDrivesAsync();
        LoadStats();
        SetLiveUpdates(_main.IsWindowVisible);
    }

    public void OnDeactivated() => SetLiveUpdates(false);

    /// <summary>Starts or stops the CPU and memory updates. No point measuring what nobody can see.</summary>
    public void SetLiveUpdates(bool enabled)
    {
        if (enabled == _timer.IsEnabled)
        {
            return;
        }

        if (enabled)
        {
            UpdateLiveStats();
            _timer.Start();
        }
        else
        {
            _timer.Stop();
        }
    }

    private void UpdateLiveStats()
    {
        CpuUsage = _cpuSampler.Sample();

        var (total, available, load) = SystemInfoService.GetMemory();
        RamUsage = load;
        RamText = $"{ByteFormatter.Format(total - available)} of {ByteFormatter.Format(total)} in use";

        var up = SystemInfoService.GetUptime();
        Uptime = $"{(int)up.TotalDays}d {up.Hours}h {up.Minutes}m";
    }

    private async Task LoadDrivesAsync()
    {
        // Asking a drive whether it is ready can take a while (sleeping disks), so do it off the UI thread.
        var drives = await Task.Run(SystemInfoService.GetDrives);

        // Only rebuild the cards when something changed, so they don't flicker on every visit.
        if (drives.SequenceEqual(Drives))
        {
            return;
        }

        Drives.Clear();
        foreach (var drive in drives)
        {
            Drives.Add(drive);
        }
    }

    private void LoadStats()
    {
        var stats = StatsService.Load();
        TotalCleanedText = ByteFormatter.Format(stats.TotalBytesCleaned);
        LastCleanedText = stats.LastCleaned is { } last ? last.ToString("d MMM yyyy, HH:mm") : "Never";
    }
}
