using System.Drawing;
using System.Windows.Forms;

namespace Xaplix.Services;

/// <summary>The Xaplix icon in the notification area (system tray), with a small menu.</summary>
public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _icon;

    public TrayService()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open Xaplix", null, (_, _) => OpenRequested?.Invoke());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Clean junk now", null, (_, _) => CleanRequested?.Invoke());
        menu.Items.Add("Free up RAM now", null, (_, _) => BoostRequested?.Invoke());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitRequested?.Invoke());
        menu.Items[0].Font = new Font(menu.Items[0].Font, System.Drawing.FontStyle.Bold);

        _icon = new NotifyIcon
        {
            Text = "Xaplix",
            Icon = LoadIcon(),
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                OpenRequested?.Invoke();
            }
        };
        _icon.BalloonTipClicked += (_, _) => OpenRequested?.Invoke();
    }

    public event Action? OpenRequested;
    public event Action? CleanRequested;
    public event Action? BoostRequested;
    public event Action? ExitRequested;

    /// <summary>Shows a small Windows notification next to the tray icon.</summary>
    public void Notify(string title, string text) =>
        _icon.ShowBalloonTip(5000, title, text, ToolTipIcon.Info);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }

    private static Icon LoadIcon()
    {
        try
        {
            if (Environment.ProcessPath is { } exe && Icon.ExtractAssociatedIcon(exe) is { } icon)
            {
                return icon;
            }
        }
        catch
        {
            // Fall back to the default application icon.
        }

        return SystemIcons.Application;
    }
}
