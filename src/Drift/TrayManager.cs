using System.IO;
using System.Windows;

namespace Drift;

/// <summary>The notification-area icon and its menu: Open Gallery, Start Screensaver, Pause/Resume, Exit.</summary>
internal sealed class TrayManager : IDisposable
{
    private readonly System.Windows.Forms.NotifyIcon _icon;
    private readonly System.Windows.Forms.ToolStripMenuItem _pause;
    private readonly System.Windows.Forms.ToolStripMenuItem _island;
    private readonly System.Windows.Forms.ToolStripMenuItem _focus;

    public event Action? OpenRequested;

    public event Action? StartRequested;

    public event Action? PauseToggled;

    /// <summary>The user chose "Dynamic Island on desktop" in the menu.</summary>
    public event Action? DesktopIslandToggled;

    /// <summary>The user chose "Focus Mode" in the menu.</summary>
    public event Action? FocusToggled;

    public event Action? ExitRequested;

    public TrayManager(bool paused)
    {
        var menu = new System.Windows.Forms.ContextMenuStrip();
        var open = new System.Windows.Forms.ToolStripMenuItem("Open Gallery") { Font = new System.Drawing.Font(menu.Font, System.Drawing.FontStyle.Bold) };
        var start = new System.Windows.Forms.ToolStripMenuItem("Start Screensaver");
        _pause = new System.Windows.Forms.ToolStripMenuItem(PauseText(paused));
        _island = new System.Windows.Forms.ToolStripMenuItem("Dynamic Island on desktop");
        _focus = new System.Windows.Forms.ToolStripMenuItem("Focus Mode");
        var exit = new System.Windows.Forms.ToolStripMenuItem("Exit");
        open.Click += (_, _) => OpenRequested?.Invoke();
        start.Click += (_, _) => StartRequested?.Invoke();
        _pause.Click += (_, _) => PauseToggled?.Invoke();
        _island.Click += (_, _) => DesktopIslandToggled?.Invoke();
        _focus.Click += (_, _) => FocusToggled?.Invoke();
        exit.Click += (_, _) => ExitRequested?.Invoke();
        menu.Items.AddRange(new System.Windows.Forms.ToolStripItem[] { open, start, _pause, _island, _focus, new System.Windows.Forms.ToolStripSeparator(), exit });

        _icon = new System.Windows.Forms.NotifyIcon
        {
            Icon = LoadIcon(),
            Text = Truncate("Drift" + (paused ? " (screensaver paused)" : "")),
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => OpenRequested?.Invoke();
    }

    /// <summary>Shows a tick next to "Dynamic Island on desktop" while it is on.</summary>
    public void SetDesktopIsland(bool on) => _island.Checked = on;

    /// <summary>Shows a tick next to "Focus Mode" while it is on.</summary>
    public void SetFocus(bool on) => _focus.Checked = on;

    private static string PauseText(bool paused) => paused ? "Resume Screensaver" : "Pause Screensaver";

    private static string Truncate(string s) => s.Length > 63 ? s[..63] : s; // NotifyIcon.Text limit

    public void SetPaused(bool paused)
    {
        _pause.Text = PauseText(paused);
        _icon.Text = Truncate("Drift" + (paused ? " (screensaver paused)" : ""));
    }

    public void ShowBalloon(string title, string text)
    {
        _icon.ShowBalloonTip(4000, title, text, System.Windows.Forms.ToolTipIcon.Info);
    }

    private static System.Drawing.Icon LoadIcon()
    {
        try
        {
            var info = Application.GetResourceStream(new Uri("pack://application:,,,/Drift;component/Assets/Drift.ico"));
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
