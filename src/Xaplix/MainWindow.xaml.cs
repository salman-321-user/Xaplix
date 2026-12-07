using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Xaplix.Helpers;
using Xaplix.ViewModels;

namespace Xaplix;

public partial class MainWindow : Window
{
    private bool _isFullScreen;
    private WindowState _stateBeforeFullScreen = WindowState.Maximized;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainViewModel();

        // The restored (not maximised) size must fit on small or highly scaled screens.
        var work = SystemParameters.WorkArea;
        MinWidth = Math.Min(MinWidth, work.Width);
        MinHeight = Math.Min(MinHeight, work.Height);
        Width = Math.Max(MinWidth, Math.Min(Width, work.Width * 0.9));
        Height = Math.Max(MinHeight, Math.Min(Height, work.Height * 0.9));

        // Match the eye candy to what this PC can draw smoothly (see Fx).
        if (!Fx.Animations)
        {
            PageHost.Triggers.Clear(); // no page slide-in
        }

        if (Fx.Level == GraphicsLevel.Low)
        {
            AmbientLight.Visibility = Visibility.Collapsed; // big gradients cost a lot without a GPU
        }

        StateChanged += (_, _) =>
        {
            UpdateWindowStateVisuals();
            ((MainViewModel)DataContext).SetWindowVisible(WindowState != WindowState.Minimized);
        };
        Loaded += (_, _) => UpdateWindowStateVisuals();
        PreviewKeyDown += OnPreviewKeyDown;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.UseDarkTitleBar(hwnd);
        NativeMethods.UseRoundedCorners(hwnd);
    }

    /// <summary>Tells the pages whether anyone can see them, so live updates stop while hidden.</summary>
    public void SetPageVisible(bool visible) => ((MainViewModel)DataContext).SetWindowVisible(visible);

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (App.Current.ShouldHideOnClose())
        {
            // Keep running in the notification area.
            e.Cancel = true;
            if (_isFullScreen)
            {
                ExitFullScreen();
            }

            Hide();
            SetPageVisible(false);
            return;
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        App.Current.ExitApp();
    }

    /// <summary>Fades the window in (used after the splash screen).</summary>
    public void ShowWithFade()
    {
        if (!Fx.Animations)
        {
            Show();
            return;
        }

        Opacity = 0;
        Show();
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(380))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    private void MaxRestore_Click(object sender, RoutedEventArgs e)
    {
        if (_isFullScreen)
        {
            ExitFullScreen();
            return;
        }

        if (WindowState == WindowState.Maximized)
        {
            SystemCommands.RestoreWindow(this);
        }
        else
        {
            SystemCommands.MaximizeWindow(this);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);

    private void FullScreen_Click(object sender, RoutedEventArgs e) => ToggleFullScreen();

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F11)
        {
            ToggleFullScreen();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && _isFullScreen)
        {
            ExitFullScreen();
            e.Handled = true;
        }
    }

    private void ToggleFullScreen()
    {
        if (_isFullScreen)
        {
            ExitFullScreen();
        }
        else
        {
            EnterFullScreen();
        }
    }

    /// <summary>Covers the whole screen, taskbar included.</summary>
    private void EnterFullScreen()
    {
        _stateBeforeFullScreen = WindowState == WindowState.Minimized ? WindowState.Normal : WindowState;
        _isFullScreen = true;

        // A borderless window covers the taskbar only if it is maximised after the style changes.
        WindowState = WindowState.Normal;
        WindowStyle = WindowStyle.None;
        WindowState = WindowState.Maximized;
        UpdateWindowStateVisuals();
    }

    private void ExitFullScreen()
    {
        _isFullScreen = false;
        WindowState = WindowState.Normal;
        WindowStyle = WindowStyle.SingleBorderWindow;
        WindowState = _stateBeforeFullScreen;
        UpdateWindowStateVisuals();
    }

    private void UpdateWindowStateVisuals()
    {
        bool maximized = WindowState == WindowState.Maximized;

        // A maximised window reaches past the screen edges by the width of its (hidden) frame.
        // Pad the content by the same amount so nothing is cut off.
        RootGrid.Margin = maximized ? GetMaximizedFrameThickness() : new Thickness(0);

        MaxRestoreButton.Content = maximized ? "" : "";
        MaxRestoreButton.ToolTip = _isFullScreen ? "Exit full screen" : maximized ? "Restore down" : "Maximise";
        FullScreenButton.Content = _isFullScreen ? "" : "";
        FullScreenButton.ToolTip = _isFullScreen ? "Exit full screen (F11)" : "Full screen (F11)";
    }

    private Thickness GetMaximizedFrameThickness()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        uint ppi = (uint)Math.Round(dpi.PixelsPerInchX);
        int frameX = NativeMethods.GetSystemMetricsForDpi(NativeMethods.SM_CXSIZEFRAME, ppi) + NativeMethods.GetSystemMetricsForDpi(NativeMethods.SM_CXPADDEDBORDER, ppi);
        int frameY = NativeMethods.GetSystemMetricsForDpi(NativeMethods.SM_CYSIZEFRAME, ppi) + NativeMethods.GetSystemMetricsForDpi(NativeMethods.SM_CXPADDEDBORDER, ppi);
        double x = frameX / dpi.DpiScaleX;
        double y = frameY / dpi.DpiScaleY;
        return new Thickness(x, y, x, y);
    }
}
