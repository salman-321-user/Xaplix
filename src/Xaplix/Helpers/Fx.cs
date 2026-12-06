using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using Xaplix.Services;

namespace Xaplix.Helpers;

/// <summary>What the user picked in the sidebar.</summary>
public enum GraphicsMode
{
    Auto,
    High,
    Balanced,
    Low,
}

/// <summary>The visual quality actually used.</summary>
public enum GraphicsLevel
{
    High,
    Balanced,
    Low,
}

/// <summary>
/// Picks how much eye candy this PC can draw smoothly, and switches effects and animations to match.
/// <list type="bullet">
/// <item>High: all shadows and glows, animations at full frame rate.</item>
/// <item>Balanced: card shadows only, animations at 30 frames a second.</item>
/// <item>Low: no shadows or glows, no entrance or page animations, slower live updates.</item>
/// </list>
/// The level is chosen once at startup, before any window is built.
/// </summary>
public static class Fx
{
    // ---------- Attached properties used by the card template ----------

    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.RegisterAttached(
        "CornerRadius", typeof(CornerRadius), typeof(Fx), new FrameworkPropertyMetadata(new CornerRadius(16)));

    public static CornerRadius GetCornerRadius(DependencyObject d) => (CornerRadius)d.GetValue(CornerRadiusProperty);

    public static void SetCornerRadius(DependencyObject d, CornerRadius value) => d.SetValue(CornerRadiusProperty, value);

    /// <summary>The shadow drawn on a card's separate, cached shadow layer (null for none).</summary>
    public static readonly DependencyProperty ShadowProperty = DependencyProperty.RegisterAttached(
        "Shadow", typeof(Effect), typeof(Fx), new FrameworkPropertyMetadata(null));

    public static Effect? GetShadow(DependencyObject d) => (Effect?)d.GetValue(ShadowProperty);

    public static void SetShadow(DependencyObject d, Effect? value) => d.SetValue(ShadowProperty, value);

    // ---------- Quality level ----------

    public static GraphicsMode Mode { get; private set; } = GraphicsMode.Auto;

    public static GraphicsLevel Level { get; private set; } = GraphicsLevel.High;

    /// <summary>The level Auto picks for this PC.</summary>
    public static GraphicsLevel DetectedLevel { get; private set; } = GraphicsLevel.High;

    /// <summary>Why Auto picked <see cref="DetectedLevel"/>, in plain words.</summary>
    public static string DetectedReason { get; private set; } = string.Empty;

    /// <summary>Whether entrance and page animations run. Read from XAML with x:Static.</summary>
    public static bool Animations { get; private set; } = true;

    /// <summary>How often the dashboard refreshes CPU and memory.</summary>
    public static TimeSpan LiveUpdateInterval => Level switch
    {
        GraphicsLevel.High => TimeSpan.FromSeconds(1.5),
        GraphicsLevel.Balanced => TimeSpan.FromSeconds(2),
        _ => TimeSpan.FromSeconds(3),
    };

    /// <summary>How many junk categories are scanned at the same time.</summary>
    public static int MaxParallelScans => Level == GraphicsLevel.Low
        ? 2
        : Math.Clamp(Environment.ProcessorCount / 2, 2, 6);

    /// <summary>Reads the saved choice, measures the PC and sets the level. Call before any XAML loads.</summary>
    public static void Initialize()
    {
        Mode = SettingsService.Load().GraphicsMode;
        (DetectedLevel, DetectedReason) = Detect();
        Level = Mode switch
        {
            GraphicsMode.High => GraphicsLevel.High,
            GraphicsMode.Balanced => GraphicsLevel.Balanced,
            GraphicsMode.Low => GraphicsLevel.Low,
            _ => DetectedLevel,
        };
        Animations = Level != GraphicsLevel.Low;
        LimitFrameRate();
    }

    /// <summary>Turns off the effects this level does not use. Call before the first window is created.</summary>
    public static void ApplyTo(ResourceDictionary resources)
    {
        if (Level != GraphicsLevel.High)
        {
            resources["ControlShadow"] = null;
            resources["AccentGlow"] = null;
        }

        if (Level == GraphicsLevel.Low)
        {
            resources["CardShadow"] = null;
            resources["SoftShadow"] = null;
            resources["LogoGlow"] = null;
        }
    }

    public static string Describe(GraphicsLevel level) => level switch
    {
        GraphicsLevel.High => "High",
        GraphicsLevel.Balanced => "Balanced",
        _ => "Low",
    };

    private static (GraphicsLevel Level, string Reason) Detect()
    {
        try
        {
            int tier = RenderCapability.Tier >> 16; // 0 = no GPU help, 1 = some, 2 = full
            int cores = Environment.ProcessorCount;
            var (totalRam, _, _) = SystemInfoService.GetMemory();
            double ramGb = totalRam / (1024.0 * 1024 * 1024);

            if (SystemParameters.IsRemoteSession)
            {
                return (GraphicsLevel.Low, "Remote desktop session");
            }

            if (tier == 0)
            {
                return (GraphicsLevel.Low, "No graphics acceleration");
            }

            if (!SystemParameters.ClientAreaAnimation)
            {
                return (GraphicsLevel.Low, "Windows animations are turned off");
            }

            if (IsBatterySaverOn())
            {
                return (GraphicsLevel.Balanced, "Battery saver is on");
            }

            if (tier == 1)
            {
                return (GraphicsLevel.Balanced, "Basic graphics hardware");
            }

            if (cores <= 4 || ramGb < 6)
            {
                return (GraphicsLevel.Balanced, $"{cores} CPU threads, {ramGb:0} GB memory");
            }

            return (GraphicsLevel.High, "Fast graphics and CPU");
        }
        catch
        {
            return (GraphicsLevel.Balanced, "Could not check this PC");
        }
    }

    /// <summary>On Balanced and Low, animations ask for 30 frames a second instead of 60: half the drawing work.</summary>
    private static void LimitFrameRate()
    {
        if (Level == GraphicsLevel.High)
        {
            return;
        }

        foreach (var type in new[] { typeof(Storyboard), typeof(DoubleAnimation), typeof(ColorAnimation) })
        {
            try
            {
                Timeline.DesiredFrameRateProperty.OverrideMetadata(type, new PropertyMetadata((int?)30));
            }
            catch (ArgumentException)
            {
                // Metadata already in use for this type: keep the default frame rate.
            }
            catch (InvalidOperationException)
            {
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag; // 1 = battery saver on
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);

    private static bool IsBatterySaverOn() => GetSystemPowerStatus(out var status) && status.SystemStatusFlag == 1;
}
