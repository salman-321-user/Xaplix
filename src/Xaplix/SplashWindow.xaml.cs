using System.Windows;
using System.Windows.Media.Animation;

namespace Xaplix;

/// <summary>The small logo window shown while Xaplix starts.</summary>
public partial class SplashWindow : Window
{
    public SplashWindow()
    {
        InitializeComponent();
    }

    public string Status
    {
        set => StatusText.Text = value;
    }

    /// <summary>Fades and shrinks the splash away, then closes it.</summary>
    public Task FadeOutAndCloseAsync()
    {
        var done = new TaskCompletionSource();
        var duration = TimeSpan.FromMilliseconds(280);
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };

        var fade = new DoubleAnimation(0, duration) { EasingFunction = ease };
        fade.Completed += (_, _) =>
        {
            Close();
            done.TrySetResult();
        };

        RootScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, new DoubleAnimation(0.94, duration) { EasingFunction = ease });
        RootScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, new DoubleAnimation(0.94, duration) { EasingFunction = ease });
        Root.BeginAnimation(OpacityProperty, fade);
        return done.Task;
    }
}
