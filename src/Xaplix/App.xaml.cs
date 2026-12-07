using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Xaplix.Helpers;
using Xaplix.Services;

namespace Xaplix;

public partial class App : Application
{
    /// <summary>How long the splash screen stays up.</summary>
    private static readonly TimeSpan SplashTime = TimeSpan.FromSeconds(4);

    private TrayService? _tray;
    private DispatcherTimer? _scheduleTimer;
    private bool _exiting;
    private bool _toldAboutTray;
    private bool _maintenanceRunning;

    public App()
    {
        // Decide the graphics level before any XAML (styles, animations) is loaded.
        Fx.Initialize();
    }

    public static new App Current => (App)Application.Current;

    public bool IsAdmin { get; } = AdminHelper.IsAdministrator();

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        // Started from Windows Settings > Apps > Uninstall.
        if (e.Args.Contains(InstallService.UninstallSwitch, StringComparer.OrdinalIgnoreCase))
        {
            RunUninstall();
            return;
        }

        UpdateService.CleanUpAfterUpdate();
        var settings = SettingsService.Load();
        if (settings.Theme == AppTheme.Light)
        {
            ThemeService.ApplyLight(Resources);
        }

        Fx.ApplyTo(Resources);

        _tray = new TrayService();
        _tray.OpenRequested += ShowMainWindow;
        _tray.ExitRequested += ExitApp;
        _tray.CleanRequested += () => _ = RunTrayActionAsync(clean: true);
        _tray.BoostRequested += () => _ = RunTrayActionAsync(clean: false);

        // Started by Windows at sign-in: stay quietly in the tray.
        bool quiet = e.Args.Contains(InstallService.TraySwitch, StringComparer.OrdinalIgnoreCase);
        if (quiet)
        {
            MainWindow = new MainWindow();
            _ = StartDelayedAppsAsync();
        }
        else
        {
            await ShowWithSplashAsync();
        }

        StartScheduleTimer();
        _ = CheckForUpdatesQuietlyAsync();
    }

    private async Task ShowWithSplashAsync()
    {
        // The splash runs on its own thread, so its spinning logo stays smooth while the main window is built here.
        var timer = Stopwatch.StartNew();
        var splash = SplashHost.Show();
        try
        {
            await splash.WhenShown;
        }
        catch
        {
            // No splash: just open the app.
        }

        splash.SetStatus("Checking your PC…");
        var main = new MainWindow();
        splash.SetStatus("Getting everything ready…");

        var remaining = SplashTime - timer.Elapsed;
        if (remaining > TimeSpan.Zero)
        {
            await Task.Delay(remaining);
        }

        MainWindow = main;
        main.ShowWithFade();
        main.Activate();
        await splash.CloseAsync();
    }

    /// <summary>Brings the window back from the tray (or from being minimised).</summary>
    public void ShowMainWindow()
    {
        if (MainWindow is not MainWindow window)
        {
            return;
        }

        if (!window.IsVisible)
        {
            window.Show();
        }

        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Maximized;
        }

        window.Activate();
        window.Topmost = true;  // make sure it comes to the front
        window.Topmost = false;
        window.SetPageVisible(true);
    }

    /// <summary>The window's close button: hide to the tray, or exit if the user turned that off.</summary>
    public bool ShouldHideOnClose()
    {
        if (_exiting || !SettingsService.Load().KeepInTray)
        {
            return false;
        }

        if (!_toldAboutTray)
        {
            _toldAboutTray = true;
            _tray?.Notify("Xaplix is still running", "It keeps your PC tidy from the notification area. Right-click the icon to exit.");
        }

        return true;
    }

    public void ExitApp()
    {
        _exiting = true;
        _tray?.Dispose();
        _tray = null;
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        base.OnExit(e);
    }

    public void Notify(string title, string text) => _tray?.Notify(title, text);

    // ---------- Background work ----------

    private void StartScheduleTimer()
    {
        _scheduleTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(15) };
        _scheduleTimer.Tick += async (_, _) => await RunScheduleIfDueAsync();
        _scheduleTimer.Start();

        // First check a little after start-up, when the PC has settled.
        _ = Task.Delay(TimeSpan.FromMinutes(2)).ContinueWith(_ => Dispatcher.InvokeAsync(RunScheduleIfDueAsync));
    }

    private async Task RunScheduleIfDueAsync()
    {
        if (_maintenanceRunning)
        {
            return;
        }

        _maintenanceRunning = true;
        try
        {
            if (await MaintenanceService.RunScheduleIfDueAsync(IsAdmin) is { } summary)
            {
                Notify("Scheduled maintenance done", summary);
            }
        }
        catch
        {
            // Try again at the next check.
        }
        finally
        {
            _maintenanceRunning = false;
        }
    }

    private async Task RunTrayActionAsync(bool clean)
    {
        if (_maintenanceRunning)
        {
            return;
        }

        _maintenanceRunning = true;
        try
        {
            if (clean)
            {
                long freed = await MaintenanceService.CleanJunkAsync(IsAdmin, "Junk clean (tray)");
                Notify("Junk cleaned", $"Xaplix freed {ByteFormatter.Format(freed)}.");
            }
            else
            {
                long freed = await MaintenanceService.CompactMemoryAsync("RAM boost (tray)");
                Notify("RAM freed", $"Apps gave back {ByteFormatter.Format(freed)} of memory.");
            }
        }
        finally
        {
            _maintenanceRunning = false;
        }
    }

    /// <summary>Starts the apps the user chose to delay, a minute after sign-in.</summary>
    private static async Task StartDelayedAppsAsync()
    {
        var delayed = SettingsService.Load().DelayedStartups;
        if (delayed.Count == 0)
        {
            return;
        }

        await Task.Delay(TimeSpan.FromSeconds(60));
        foreach (var app in delayed)
        {
            try
            {
                var (file, args) = InstalledAppsService.ParseCommand(app.Command);
                Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true });
                await Task.Delay(TimeSpan.FromSeconds(3)); // one at a time, so they don't all fight for the disk
            }
            catch
            {
                // The app was removed: skip it.
            }
        }
    }

    private async Task CheckForUpdatesQuietlyAsync()
    {
        var settings = SettingsService.Load();
        if (!settings.CheckForUpdates || (settings.LastUpdateCheck is { } last && DateTime.Now - last < TimeSpan.FromDays(1)))
        {
            return;
        }

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(20));
            var update = await UpdateService.CheckAsync();
            SettingsService.Update(s => s.LastUpdateCheck = DateTime.Now);
            if (update is not null && MainWindow?.DataContext is ViewModels.MainViewModel vm)
            {
                vm.Settings.ReportUpdate(update);
                Notify("Xaplix update available", $"Version {update.Version} is ready. Open Settings to install it.");
            }
        }
        catch
        {
            // Offline: try again tomorrow.
        }
    }

    private void RunUninstall()
    {
        var answer = MessageBox.Show(
            "Uninstall Xaplix from this PC?\n\nYour Windows settings are not changed. Files Xaplix cleaned or moved to the Recycle Bin stay as they are.",
            "Uninstall Xaplix", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Yes)
        {
            var keep = MessageBox.Show("Also remove Xaplix's settings and history?", "Uninstall Xaplix",
                MessageBoxButton.YesNo, MessageBoxImage.Question);
            // Exit straight away, so the install folder (with this exe in it) can be removed.
            InstallService.Uninstall(removeSettings: keep == MessageBoxResult.Yes);
        }

        Shutdown();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(
            "Something went wrong:\n\n" + e.Exception.Message,
            "Xaplix",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}
