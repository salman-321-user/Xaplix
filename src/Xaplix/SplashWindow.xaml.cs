using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Xaplix;

/// <summary>The logo window shown while Xaplix starts.</summary>
public partial class SplashWindow : Window
{
    public SplashWindow()
    {
        InitializeComponent();

        var version = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = version is null ? string.Empty : $"Version {version.Major}.{version.Minor}.{version.Build}";
    }

    public string Status
    {
        set => StatusText.Text = value;
    }

    /// <summary>Fades and shrinks the splash away, then closes it.</summary>
    public Task FadeOutAndCloseAsync()
    {
        var done = new TaskCompletionSource();
        var duration = TimeSpan.FromMilliseconds(300);
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };

        var fade = new DoubleAnimation(0, duration) { EasingFunction = ease };
        fade.Completed += (_, _) =>
        {
            Close();
            done.TrySetResult();
        };

        RootScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.96, duration) { EasingFunction = ease });
        RootScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.96, duration) { EasingFunction = ease });
        Root.BeginAnimation(OpacityProperty, fade);
        return done.Task;
    }
}

/// <summary>
/// Runs the splash on its own UI thread. Building the main window keeps the app's UI thread busy,
/// and on its own thread the spinning logo keeps turning smoothly the whole time.
/// </summary>
public sealed class SplashHost
{
    private readonly TaskCompletionSource<SplashWindow> _ready = new();
    private SplashWindow? _window;

    private SplashHost()
    {
    }

    public static SplashHost Show()
    {
        var host = new SplashHost();
        var thread = new Thread(() =>
        {
            try
            {
                host._window = new SplashWindow();
                host._window.Closed += (_, _) => Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                host._window.Show();
                host._ready.TrySetResult(host._window);
                Dispatcher.Run();
            }
            catch (Exception ex)
            {
                host._ready.TrySetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "Splash",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return host;
    }

    /// <summary>Waits until the splash is on screen.</summary>
    public Task WhenShown => _ready.Task;

    public void SetStatus(string text) =>
        _window?.Dispatcher.BeginInvoke(() => _window.Status = text);

    public async Task CloseAsync()
    {
        if (_window is not { } window)
        {
            return;
        }

        var closing = await window.Dispatcher.InvokeAsync(window.FadeOutAndCloseAsync);
        await closing;
    }
}
