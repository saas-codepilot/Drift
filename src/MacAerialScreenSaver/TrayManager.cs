using System.IO;
using System.Windows;

namespace MacAerialScreenSaver;

/// <summary>The notification-area icon and its menu: Open Gallery, Start Screensaver, Pause/Resume, Exit.</summary>
internal sealed class TrayManager : IDisposable
{
    private readonly System.Windows.Forms.NotifyIcon _icon;
    private readonly System.Windows.Forms.ToolStripMenuItem _pause;
    private readonly System.Windows.Forms.ToolStripMenuItem _island;

    public event Action? OpenRequested;

    public event Action? StartRequested;

    public event Action? PauseToggled;

    /// <summary>The user chose "Dynamic Island on desktop" in the menu.</summary>
    public event Action? DesktopIslandToggled;

    public event Action? ExitRequested;

    public TrayManager(bool paused)
    {
        var menu = new System.Windows.Forms.ContextMenuStrip();
        var open = new System.Windows.Forms.ToolStripMenuItem("Open Gallery") { Font = new System.Drawing.Font(menu.Font, System.Drawing.FontStyle.Bold) };
        var start = new System.Windows.Forms.ToolStripMenuItem("Start Screensaver");
        _pause = new System.Windows.Forms.ToolStripMenuItem(PauseText(paused));
        _island = new System.Windows.Forms.ToolStripMenuItem("Dynamic Island on desktop");
        var exit = new System.Windows.Forms.ToolStripMenuItem("Exit");
        open.Click += (_, _) => OpenRequested?.Invoke();
        start.Click += (_, _) => StartRequested?.Invoke();
        _pause.Click += (_, _) => PauseToggled?.Invoke();
        _island.Click += (_, _) => DesktopIslandToggled?.Invoke();
        exit.Click += (_, _) => ExitRequested?.Invoke();
        menu.Items.AddRange(new System.Windows.Forms.ToolStripItem[] { open, start, _pause, _island, new System.Windows.Forms.ToolStripSeparator(), exit });

        _icon = new System.Windows.Forms.NotifyIcon
        {
            Icon = LoadIcon(),
            Text = Truncate("AeroScape" + (paused ? " (screensaver paused)" : "")),
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => OpenRequested?.Invoke();
    }

    /// <summary>Shows a tick next to "Dynamic Island on desktop" while it is on.</summary>
    public void SetDesktopIsland(bool on) => _island.Checked = on;

    private static string PauseText(bool paused) => paused ? "Resume Screensaver" : "Pause Screensaver";

    private static string Truncate(string s) => s.Length > 63 ? s[..63] : s; // NotifyIcon.Text limit

    public void SetPaused(bool paused)
    {
        _pause.Text = PauseText(paused);
        _icon.Text = Truncate("AeroScape" + (paused ? " (screensaver paused)" : ""));
    }

    public void ShowBalloon(string title, string text)
    {
        _icon.ShowBalloonTip(4000, title, text, System.Windows.Forms.ToolTipIcon.Info);
    }

    private static System.Drawing.Icon LoadIcon()
    {
        try
        {
            var info = Application.GetResourceStream(new Uri("pack://application:,,,/AeroScape;component/Assets/AeroScape.ico"));
            if (info is not null)
            {
                return new System.Drawing.Icon(info.Stream, System.Windows.Forms.SystemInformation.SmallIconSize);
            }
        }
        catch (Exception ex) when (ex is IOException or ArgumentException)
        {
            AppLog.Error("Could not load the tray icon", ex);
        }

        return System.Drawing.SystemIcons.Application;
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
