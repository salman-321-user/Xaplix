using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Xaplix.Helpers;

namespace Xaplix;

public partial class App : Application
{
    /// <summary>How long the splash screen stays up at least, so its animation can play.</summary>
    private static TimeSpan MinimumSplashTime => Fx.Animations ? TimeSpan.FromMilliseconds(1700) : TimeSpan.FromMilliseconds(700);

    public App()
    {
        // Decide the graphics level before any XAML (styles, animations) is loaded.
        Fx.Initialize();
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        Fx.ApplyTo(Resources);

        // Keep running while the splash closes and the main window opens.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        var splash = new SplashWindow();
        splash.Show();
        var timer = Stopwatch.StartNew();

        // Let the splash draw before the main window is built.
        await Dispatcher.Yield(DispatcherPriority.Background);
        splash.Status = "Checking your PC…";
        var main = new MainWindow();

        var remaining = MinimumSplashTime - timer.Elapsed;
        if (remaining > TimeSpan.Zero)
        {
            await Task.Delay(remaining);
        }

        MainWindow = main;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        main.ShowWithFade();
        main.Activate();
        await splash.FadeOutAndCloseAsync();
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
