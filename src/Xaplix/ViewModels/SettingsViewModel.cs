using System.Diagnostics;
using System.Net.Http;
using System.Windows;
using System.Windows.Input;
using Xaplix.Core;
using Xaplix.Helpers;
using Xaplix.Services;

namespace Xaplix.ViewModels;

public sealed class SettingsViewModel : ObservableObject, IActivatable
{
    public static readonly int[] ScheduleChoices = { 1, 3, 7, 14, 30 };

    private readonly AppTheme _startupTheme;
    private AppTheme _theme;
    private GraphicsMode _graphicsMode = Fx.Mode;
    private bool _startWithWindows;
    private bool _keepInTray;
    private bool _scheduleEnabled;
    private int _scheduleEveryDays;
    private bool _scheduleCleanJunk;
    private bool _scheduleCompactMemory;
    private bool _cleanToRecycleBin;
    private bool _checkForUpdates;
    private string _scheduleStatus = string.Empty;
    private string _updateStatus = string.Empty;
    private UpdateInfo? _update;
    private double _updateProgress;
    private bool _isUpdating;

    public SettingsViewModel()
    {
        var s = SettingsService.Load();
        _theme = _startupTheme = s.Theme;
        _keepInTray = s.KeepInTray;
        _scheduleEnabled = s.ScheduleEnabled;
        _scheduleEveryDays = ScheduleChoices.Contains(s.ScheduleEveryDays) ? s.ScheduleEveryDays : 7;
        _scheduleCleanJunk = s.ScheduleCleanJunk;
        _scheduleCompactMemory = s.ScheduleCompactMemory;
        _cleanToRecycleBin = s.CleanToRecycleBin;
        _checkForUpdates = s.CheckForUpdates;
        _startWithWindows = InstallService.StartsWithWindows;
        UpdateScheduleStatus(s);
        _updateStatus = s.LastUpdateCheck is { } last ? $"Last checked {last:d MMM yyyy, HH:mm}." : "Not checked yet.";

        CycleGraphicsCommand = new RelayCommand(() =>
        {
            _graphicsMode = _graphicsMode switch
            {
                GraphicsMode.Auto => GraphicsMode.High,
                GraphicsMode.High => GraphicsMode.Balanced,
                GraphicsMode.Balanced => GraphicsMode.Low,
                _ => GraphicsMode.Auto,
            };
            SettingsService.Update(x => x.GraphicsMode = _graphicsMode);
            OnPropertyChanged(nameof(GraphicsModeText));
            OnPropertyChanged(nameof(GraphicsHint));
            OnPropertyChanged(nameof(RestartNeeded));
        });
        RestartAppCommand = new RelayCommand(() =>
        {
            Process.Start(new ProcessStartInfo(InstallService.CurrentExe) { UseShellExecute = true });
            App.Current.ExitApp();
        });
        PickScheduleCommand = new RelayCommand(p =>
        {
            if (p is int days || (p is string text && int.TryParse(text, out days)))
            {
                ScheduleEveryDays = days;
            }
        });
        RunScheduleNowCommand = new AsyncRelayCommand(async () =>
        {
            ScheduleStatus = "Running…";
            var summary = await MaintenanceService.RunScheduledNowAsync(App.Current.IsAdmin);
            UpdateScheduleStatus(SettingsService.Load());
            ScheduleStatus = summary + " " + ScheduleStatus;
        });
        CheckUpdatesCommand = new AsyncRelayCommand(CheckUpdatesAsync, () => !_isUpdating);
        InstallUpdateCommand = new AsyncRelayCommand(InstallUpdateAsync, () => _update is not null && !_isUpdating);
        InstallAppCommand = new RelayCommand(InstallApp, () => !InstallService.IsRunningInstalledCopy);
        UninstallAppCommand = new RelayCommand(UninstallApp, () => InstallService.IsInstalled);
        OpenProjectPageCommand = new RelayCommand(() => ShellHelper.Open(UpdateService.ProjectPage));
        OpenDataFolderCommand = new RelayCommand(() => ShellHelper.Open(SettingsService.Folder));
    }

    public void OnActivated()
    {
        StartWithWindows = InstallService.StartsWithWindows;
        OnPropertyChanged(nameof(InstallStatus));
        OnPropertyChanged(nameof(IsInstalled));
    }

    // ---------- Appearance ----------

    public bool IsDarkTheme
    {
        get => _theme == AppTheme.Dark;
        set => SetTheme(value ? AppTheme.Dark : AppTheme.Light);
    }

    public bool IsLightTheme
    {
        get => _theme == AppTheme.Light;
        set => SetTheme(value ? AppTheme.Light : AppTheme.Dark);
    }

    private void SetTheme(AppTheme theme)
    {
        if (_theme == theme)
        {
            return;
        }

        _theme = theme;
        SettingsService.Update(s => s.Theme = theme);
        OnPropertyChanged(nameof(IsDarkTheme));
        OnPropertyChanged(nameof(IsLightTheme));
        OnPropertyChanged(nameof(RestartNeeded));
    }

    public string GraphicsModeText => _graphicsMode == GraphicsMode.Auto
        ? $"Auto · {Fx.Describe(Fx.DetectedLevel)}"
        : _graphicsMode.ToString();

    public string GraphicsHint => _graphicsMode switch
    {
        GraphicsMode.Auto => "Picked for this PC: " + Fx.DetectedReason,
        GraphicsMode.High => "All shadows and animations",
        GraphicsMode.Balanced => "Fewer effects, smoother on most PCs",
        _ => "Fastest: no effects or animations",
    };

    /// <summary>Theme and graphics changes apply when Xaplix restarts.</summary>
    public bool RestartNeeded => _graphicsMode != Fx.Mode || _theme != _startupTheme;

    public ICommand CycleGraphicsCommand { get; }
    public ICommand RestartAppCommand { get; }

    // ---------- Background ----------

    public bool StartWithWindows
    {
        get => _startWithWindows;
        set
        {
            if (SetProperty(ref _startWithWindows, value))
            {
                InstallService.SetStartWithWindows(value);
            }
        }
    }

    public bool KeepInTray
    {
        get => _keepInTray;
        set
        {
            if (SetProperty(ref _keepInTray, value))
            {
                SettingsService.Update(s => s.KeepInTray = value);
            }
        }
    }

    // ---------- Schedule ----------

    public bool ScheduleEnabled
    {
        get => _scheduleEnabled;
        set
        {
            if (SetProperty(ref _scheduleEnabled, value))
            {
                UpdateScheduleStatus(SettingsService.Update(s => s.ScheduleEnabled = value));

                // The schedule runs while Xaplix runs, so it should start with Windows.
                if (value && !StartWithWindows)
                {
                    StartWithWindows = true;
                }
            }
        }
    }

    public int ScheduleEveryDays
    {
        get => _scheduleEveryDays;
        set
        {
            if (SetProperty(ref _scheduleEveryDays, value))
            {
                UpdateScheduleStatus(SettingsService.Update(s => s.ScheduleEveryDays = value));
                OnPropertyChanged(nameof(ScheduleOptions));
            }
        }
    }

    /// <summary>The "every N days" choices, with the current one marked.</summary>
    public IEnumerable<ScheduleOption> ScheduleOptions =>
        ScheduleChoices.Select(d => new ScheduleOption(d, d == 1 ? "Every day" : $"Every {d} days", d == _scheduleEveryDays));

    public bool ScheduleCleanJunk
    {
        get => _scheduleCleanJunk;
        set
        {
            if (SetProperty(ref _scheduleCleanJunk, value))
            {
                SettingsService.Update(s => s.ScheduleCleanJunk = value);
            }
        }
    }

    public bool ScheduleCompactMemory
    {
        get => _scheduleCompactMemory;
        set
        {
            if (SetProperty(ref _scheduleCompactMemory, value))
            {
                SettingsService.Update(s => s.ScheduleCompactMemory = value);
            }
        }
    }

    public string ScheduleStatus
    {
        get => _scheduleStatus;
        private set => SetProperty(ref _scheduleStatus, value);
    }

    private void UpdateScheduleStatus(AppSettings s)
    {
        var last = s.LastScheduledRun is { } l ? $"Last run {l:d MMM yyyy, HH:mm}." : "Not run yet.";
        if (!s.ScheduleEnabled)
        {
            ScheduleStatus = last;
            return;
        }

        var next = (s.LastScheduledRun ?? DateTime.Now).AddDays(s.ScheduleEveryDays);
        ScheduleStatus = next <= DateTime.Now
            ? $"{last} Runs within the next few minutes while Xaplix is open or in the tray."
            : $"{last} Next run around {next:d MMM yyyy, HH:mm}.";
    }

    public ICommand PickScheduleCommand { get; }
    public ICommand RunScheduleNowCommand { get; }

    // ---------- Cleaning ----------

    public bool CleanToRecycleBin
    {
        get => _cleanToRecycleBin;
        set
        {
            if (SetProperty(ref _cleanToRecycleBin, value))
            {
                SettingsService.Update(s => s.CleanToRecycleBin = value);
            }
        }
    }

    // ---------- Updates ----------

    public bool CheckForUpdates
    {
        get => _checkForUpdates;
        set
        {
            if (SetProperty(ref _checkForUpdates, value))
            {
                SettingsService.Update(s => s.CheckForUpdates = value);
            }
        }
    }

    public string UpdateStatus
    {
        get => _updateStatus;
        private set => SetProperty(ref _updateStatus, value);
    }

    public bool UpdateAvailable => _update is not null;
    public string UpdateTitle => _update is null ? string.Empty : $"Version {_update.Version} is available";

    public double UpdateProgress
    {
        get => _updateProgress;
        private set => SetProperty(ref _updateProgress, value);
    }

    public bool IsUpdating
    {
        get => _isUpdating;
        private set
        {
            if (SetProperty(ref _isUpdating, value))
            {
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public ICommand CheckUpdatesCommand { get; }
    public ICommand InstallUpdateCommand { get; }

    /// <summary>Called by the quiet background check when it finds a new version.</summary>
    public void ReportUpdate(UpdateInfo update)
    {
        _update = update;
        UpdateStatus = $"Xaplix {update.Version} is ready to install. You have {InstallService.Version}.";
        OnPropertyChanged(nameof(UpdateAvailable));
        OnPropertyChanged(nameof(UpdateTitle));
    }

    private async Task CheckUpdatesAsync()
    {
        UpdateStatus = "Checking GitHub for a new version…";
        try
        {
            var update = await UpdateService.CheckAsync();
            SettingsService.Update(s => s.LastUpdateCheck = DateTime.Now);
            if (update is null)
            {
                UpdateStatus = $"You have the latest version ({InstallService.Version}).";
            }
            else
            {
                ReportUpdate(update);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            UpdateStatus = "Could not reach GitHub. Check your internet connection and try again later.";
        }
    }

    private async Task InstallUpdateAsync()
    {
        if (_update is null)
        {
            return;
        }

        IsUpdating = true;
        UpdateStatus = "Downloading the update…";
        try
        {
            await UpdateService.DownloadAndInstallAsync(_update, new Progress<double>(p =>
            {
                UpdateProgress = p * 100;
                UpdateStatus = $"Downloading the update… {p:P0}";
            }));
        }
        catch (Exception ex)
        {
            UpdateStatus = "The update could not be installed: " + ex.Message;
            IsUpdating = false;
        }
    }

    // ---------- Install ----------

    public bool IsInstalled => InstallService.IsInstalled;

    public string InstallStatus => InstallService.IsRunningInstalledCopy
        ? $"Installed in {InstallService.InstallFolder}. You can uninstall it here or in Windows Settings > Apps."
        : InstallService.IsInstalled
            ? $"Installed in {InstallService.InstallFolder}, but you are running another copy. Install again to update the installed copy."
            : "Xaplix is running from where you downloaded it. Install it to get a Start Menu shortcut and an uninstaller in Windows Settings.";

    public ICommand InstallAppCommand { get; }
    public ICommand UninstallAppCommand { get; }

    private void InstallApp()
    {
        var desktop = MessageBox.Show("Install Xaplix for your Windows account?\n\nAlso put a shortcut on the desktop?",
            "Install Xaplix", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (desktop == MessageBoxResult.Cancel)
        {
            return;
        }

        try
        {
            var exe = InstallService.Install(desktop == MessageBoxResult.Yes);
            OnPropertyChanged(nameof(InstallStatus));
            OnPropertyChanged(nameof(IsInstalled));

            var restart = MessageBox.Show("Xaplix is installed. Open the installed copy now?\n\nYou can then delete the file you downloaded.",
                "Install Xaplix", MessageBoxButton.YesNo, MessageBoxImage.Information);
            if (restart == MessageBoxResult.Yes)
            {
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
                App.Current.ExitApp();
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show("Xaplix could not be installed.\n\n" + ex.Message, "Install Xaplix", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void UninstallApp()
    {
        Process.Start(new ProcessStartInfo(InstallService.InstalledExe, InstallService.UninstallSwitch) { UseShellExecute = true });
        App.Current.ExitApp();
    }

    // ---------- About ----------

    public string VersionText => $"Version {InstallService.Version}";
    public ICommand OpenProjectPageCommand { get; }
    public ICommand OpenDataFolderCommand { get; }
}

public sealed record ScheduleOption(int Days, string Title, bool IsSelected);
