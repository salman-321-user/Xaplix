using System.Collections.ObjectModel;
using System.Windows;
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
    private readonly ActivityMonitor _activity = new();
    private const int HistoryLength = 60;
    private readonly Queue<double> _cpuHistory = new(), _ramHistory = new(), _diskHistory = new(), _netHistory = new();
    private double[] _cpuPoints = Array.Empty<double>(), _ramPoints = Array.Empty<double>(), _diskPoints = Array.Empty<double>(), _netPoints = Array.Empty<double>();
    private string _diskText = "–", _netText = "–";
    private HealthReport? _health;
    private bool _healthBusy;
    private DateTime _healthTime;
    private string _healthStatus = "Checking your PC…";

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
        FixIssueCommand = new AsyncRelayCommand(p => FixIssueAsync(p as string), _ => !_healthBusy);
        FixAllCommand = new AsyncRelayCommand(FixAllAsync, () => !_healthBusy && _health is { Issues.Count: > 0 });
        RefreshHealthCommand = new AsyncRelayCommand(() => RefreshHealthAsync(force: true), () => !_healthBusy);
        OpenToolCommand = new RelayCommand(p =>
        {
            if (p is string target)
            {
                ShellHelper.Open(target);
            }
        });

        _timer = new DispatcherTimer { Interval = Fx.LiveUpdateInterval };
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
    public ICommand FixIssueCommand { get; }
    public ICommand FixAllCommand { get; }
    public ICommand RefreshHealthCommand { get; }

    // ---------- Graphs (last 60 seconds) ----------

    public double[] CpuPoints { get => _cpuPoints; private set => SetProperty(ref _cpuPoints, value); }
    public double[] RamPoints { get => _ramPoints; private set => SetProperty(ref _ramPoints, value); }
    public double[] DiskPoints { get => _diskPoints; private set => SetProperty(ref _diskPoints, value); }
    public double[] NetPoints { get => _netPoints; private set => SetProperty(ref _netPoints, value); }
    public string DiskText { get => _diskText; private set => SetProperty(ref _diskText, value); }
    public string NetText { get => _netText; private set => SetProperty(ref _netText, value); }

    // ---------- Health score ----------

    public int HealthScore => _health?.Score ?? 0;
    public string HealthGrade => _health?.Grade ?? "Checking…";
    public IReadOnlyList<HealthIssue> HealthIssues => _health?.Issues ?? (IReadOnlyList<HealthIssue>)Array.Empty<HealthIssue>();
    public bool HasHealthIssues => HealthIssues.Count > 0;

    public string HealthStatus
    {
        get => _healthStatus;
        private set => SetProperty(ref _healthStatus, value);
    }

    public bool HealthBusy
    {
        get => _healthBusy;
        private set
        {
            if (SetProperty(ref _healthBusy, value))
            {
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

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
        _ = RefreshHealthAsync(force: false);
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

            // CPU use is measured between two readings, so take a second one quickly
            // instead of showing 0% until the first tick.
            _ = QuickSecondReadingAsync();
        }
        else
        {
            _timer.Stop();
        }
    }

    private async Task QuickSecondReadingAsync()
    {
        await Task.Delay(250);
        if (_timer.IsEnabled)
        {
            UpdateLiveStats();
        }
    }

    private void UpdateLiveStats()
    {
        CpuUsage = _cpuSampler.Sample();

        var (total, available, load) = SystemInfoService.GetMemory();
        RamUsage = load;

        CpuPoints = Push(_cpuHistory, CpuUsage);
        RamPoints = Push(_ramHistory, RamUsage);
        var (read, write, down, upload) = _activity.Sample();
        DiskPoints = Push(_diskHistory, read + write);
        NetPoints = Push(_netHistory, down + upload);
        DiskText = $"Read {Speed(read)}  ·  Write {Speed(write)}";
        NetText = $"Down {Speed(down)}  ·  Up {Speed(upload)}";
        RamText = $"{ByteFormatter.Format(total - available)} of {ByteFormatter.Format(total)} in use";

        var up = SystemInfoService.GetUptime();
        Uptime = $"{(int)up.TotalDays}d {up.Hours}h {up.Minutes}m";
    }

    private static double[] Push(Queue<double> history, double value)
    {
        // Start full of zeros so the graph is drawn across the whole width from the first second.
        while (history.Count < HistoryLength - 1)
        {
            history.Enqueue(0);
        }

        history.Enqueue(value);
        while (history.Count > HistoryLength)
        {
            history.Dequeue();
        }

        return history.ToArray();
    }

    private static string Speed(double bytesPerSecond) => ByteFormatter.Format((long)bytesPerSecond) + "/s";

    private async Task RefreshHealthAsync(bool force)
    {
        if (HealthBusy || (!force && _health is not null && DateTime.Now - _healthTime < TimeSpan.FromMinutes(10)))
        {
            return;
        }

        HealthBusy = true;
        HealthStatus = "Checking your PC…";
        try
        {
            _health = await HealthService.ComputeAsync();
            _healthTime = DateTime.Now;
            HealthStatus = _health.Summary;
            OnPropertyChanged(nameof(HealthScore));
            OnPropertyChanged(nameof(HealthGrade));
            OnPropertyChanged(nameof(HealthIssues));
            OnPropertyChanged(nameof(HasHealthIssues));
        }
        catch (Exception ex)
        {
            HealthStatus = "Could not check: " + ex.Message;
        }
        finally
        {
            HealthBusy = false;
        }
    }

    /// <summary>Fixes what can be fixed safely in one go (junk and memory), then re-checks.</summary>
    private async Task FixAllAsync()
    {
        if (_health is null)
        {
            return;
        }

        var actions = _health.Issues.Select(i => i.Action).ToList();
        if (!actions.Contains("junk") && !actions.Contains("ram"))
        {
            // Nothing automatic: show the first thing to review.
            await FixIssueAsync(actions.FirstOrDefault());
            return;
        }

        var confirm = MessageBox.Show(
            "Clean junk files and free up memory now?\n\nOnly the junk normally ticked on the Junk Cleaner page is cleaned. No apps are closed.",
            "Xaplix · Fix issues", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        HealthBusy = true;
        try
        {
            long freed = 0, ram = 0;
            if (actions.Contains("junk"))
            {
                HealthStatus = "Cleaning junk…";
                freed = await MaintenanceService.CleanJunkAsync(_main.IsAdmin, "Health fix", new Progress<string>(s => HealthStatus = s));
            }

            if (actions.Contains("ram"))
            {
                HealthStatus = "Freeing up memory…";
                ram = await MaintenanceService.CompactMemoryAsync("Health fix");
            }

            LoadStats();
            HealthBusy = false;
            await RefreshHealthAsync(force: true);
            HealthStatus = $"Freed {ByteFormatter.Format(freed)} of disk space and {ByteFormatter.Format(ram)} of RAM. " + HealthStatus;
        }
        finally
        {
            HealthBusy = false;
        }
    }

    private async Task FixIssueAsync(string? action)
    {
        switch (action)
        {
            case "junk":
                _main.NavigateTo(_main.Cleaner);
                _main.Cleaner.ScanCommand.Execute(null);
                break;
            case "ram":
                _main.NavigateTo(_main.Memory);
                break;
            case "startup":
                _main.NavigateTo(_main.Startup);
                break;
            case "security":
                _main.NavigateTo(_main.Security);
                break;
            case "disk":
                _main.NavigateTo(_main.DiskSpace);
                break;
        }

        await Task.CompletedTask;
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
