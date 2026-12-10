using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Drift.Library;
using Drift.Playback;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using static Drift.NativeWindowPos;

namespace Drift;

/// <summary>
/// One borderless, topmost window covering exactly one monitor. A window with a playlist shows the crossfade player
/// (WebView2 + HTML5 video: next video preloaded, dissolve between videos). If WebView2 is missing or fails, it plays the
/// same playlist with MediaElement, one video after another with a plain cut. A window without a playlist stays black
/// and only waits for input, so every monitor ends the saver. Any key press, mouse click, mouse wheel, touch, or
/// meaningful mouse movement ends the saver.
/// </summary>
public partial class ScreenSaverWindow : Window
{
    // Ignore tiny mouse jitter, and ignore everything right after launch
    // (a key or click that started the saver must not immediately close it).
    private static readonly TimeSpan InputGracePeriod = TimeSpan.FromMilliseconds(600);

    // If nothing is playing after this long, tell the user instead of showing a silent black screen.
    private static readonly TimeSpan OpenTimeout = TimeSpan.FromSeconds(20);

    private static bool s_exitRequested;

    private Rect _boundsInPixels;
    private readonly SaverSettings _settings;
    private readonly PlaylistController? _playlist;
    private readonly string? _problem;
    private readonly bool _playAudio;
    private string _label;
    private readonly Stopwatch _sinceCreated = Stopwatch.StartNew();
    private readonly Dictionary<string, string> _hostByFolder = new(StringComparer.OrdinalIgnoreCase);

    private DispatcherTimer? _openTimer;
    private WebView2? _web;
    private bool _usingFallback;
    private bool _firstPlayingLogged;
    private PlaylistController? _fallbackList;
    private PlaylistEntry? _fallbackCurrent;
    private bool _closed;
    private bool _restarting;

    /// <param name="boundsInPixels">The monitor area this window covers, in physical pixels.</param>
    /// <param name="settings">User settings (mute, volume, fade and fit are used here).</param>
    /// <param name="playlist">What to play, or null for a black window that only watches for input.</param>
    /// <param name="problem">Shown on screen when there is nothing to play.</param>
    /// <param name="playAudio">Only one window should play sound; several would play overlapping copies.</param>
    internal ScreenSaverWindow(Rect boundsInPixels, SaverSettings settings, PlaylistController? playlist, string? problem, bool playAudio)
    {
        InitializeComponent();

        _boundsInPixels = boundsInPixels;
        _settings = settings;
        _playlist = playlist;
        _problem = problem;
        _playAudio = playAudio;
        _label = $"monitor {boundsInPixels.X:0},{boundsInPixels.Y:0} ({boundsInPixels.Width:0}x{boundsInPixels.Height:0})";

        Player.IsMuted = settings.Muted || !playAudio;
        Player.Volume = settings.Volume;
        // The basic player supports the picture size and the speed; colour changes and transitions need the web player.
        Player.Stretch = DisplayModes.Normalize(settings.FitMode, settings.FillScreen) switch
        {
            DisplayModes.Fit => System.Windows.Media.Stretch.Uniform,
            DisplayModes.Original => System.Windows.Media.Stretch.None,
            _ => System.Windows.Media.Stretch.UniformToFill,
        };
        Player.SpeedRatio = Math.Clamp(settings.PlaybackSpeed, 0.5, 1.5);

        // Media keys (play/pause, next, previous, volume) go to the app that is playing music and must not end the saver.
        PreviewKeyDown += (_, e) =>
        {
            if (InputRules.KeyEndsSaver(e.Key == Key.System ? e.SystemKey : e.Key)) ExitIfArmed();
        };
        // Moving the mouse ends the saver only when the user chose so (EndOnMouseMove, off by default so the Island can be used; see PollPointer).
        // Clicks, the wheel and touch do, unless they land on an interactive control (see InputRules.KeepAlive).
        _cursorTimer.Tick += (_, _) =>
        {
            _cursorTimer.Stop();
            Cursor = Cursors.None;
        };
        AddHandler(UIElement.PreviewMouseMoveEvent, new MouseEventHandler(OnCursorActivity), true);
        _cursorPoll.Tick += (_, _) => PollPointer();
        _cursorPoll.Start();
        Closed += (_, _) =>
        {
            _cursorPoll.Stop();
            _cursorTimer.Stop();
        };
        PreviewMouseDown += (_, e) => { if (!InputRules.IsOverKeepAlive(e.OriginalSource as DependencyObject)) ExitIfArmed(); };
        PreviewMouseWheel += (_, e) => { if (!InputRules.IsOverKeepAlive(e.OriginalSource as DependencyObject)) ExitIfArmed(); };
        PreviewTouchDown += (_, e) => { if (!InputRules.IsOverKeepAlive(e.OriginalSource as DependencyObject)) ExitIfArmed(); };

        Player.MediaOpened += OnMediaOpened;
        Player.MediaEnded += OnMediaEnded;
        Player.MediaFailed += OnMediaFailed;

        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    /// <summary>Where the history of played videos is kept (also tells which videos have really played on this PC).</summary>
    internal PlayHistory? History { get; set; }

    /// <summary>Start in the basic player (set after several runs in a row ended abnormally).</summary>
    internal bool ForceFallback { get; set; }

    /// <summary>Receives (kind, text) for every player event. Only the "/selftest" mode sets this.</summary>
    internal Action<string, string>? SelfTestSink { get; set; }

    /// <summary>Set before closing a window on purpose (its monitor was unplugged or the layout changed): closing it must not end the whole saver.</summary>
    internal bool Retiring { get; set; }

    /// <summary>Puts the window on new bounds after a display change (physical pixels).</summary>
    internal void MoveTo(Rect boundsInPixels)
    {
        _boundsInPixels = boundsInPixels;
        _placementRetries = 0;
        _label = $"monitor {boundsInPixels.X:0},{boundsInPixels.Y:0} ({boundsInPixels.Width:0}x{boundsInPixels.Height:0})";
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        if (!SetWindowPos(hwnd, HwndTopmost, (int)boundsInPixels.X, (int)boundsInPixels.Y, (int)boundsInPixels.Width, (int)boundsInPixels.Height, SwpShowWindow))
        {
            AppLog.Error($"[{_label}] SetWindowPos failed after a display change (Win32 error {Marshal.GetLastWin32Error()}).");
        }
    }

    /// <summary>True when this window shows videos (as opposed to a black input-catching window).</summary>
    internal bool PlaysVideo => _playlist is not null;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        // Position in physical pixels so the window covers the monitor exactly,
        // regardless of DPI scaling or monitor arrangement.
        IntPtr hwnd = new WindowInteropHelper(this).Handle;

        // Moving onto a monitor with another scaling (or a Panorama window that spans several) makes Windows and WPF rescale the window, which
        // leaves it too big or too small. The hook answers Windows' size question with the pixels asked for; anything that still moves or
        // resizes the window afterwards is put back (see Reassert).
        HwndSource.FromHwnd(hwnd)?.AddHook(PlacementHook);
        DpiChanged += (_, _) => QueueReassert();
        SizeChanged += (_, _) => QueueReassert();
        LocationChanged += (_, _) => QueueReassert();

        bool ok = SetWindowPos(
            hwnd,
            HwndTopmost,
            (int)_boundsInPixels.X,
            (int)_boundsInPixels.Y,
            (int)_boundsInPixels.Width,
            (int)_boundsInPixels.Height,
            SwpShowWindow);

        if (!ok)
        {
            AppLog.Error($"SetWindowPos failed (Win32 error {Marshal.GetLastWin32Error()}); falling back to maximized.");
            _placementFailed = true;
            WindowState = WindowState.Maximized;
            return;
        }

        Reassert();
    }

    // ---- exact placement on monitors with different scaling ----

    private bool _placementFailed, _reassertQueued;
    private int _placementRetries;

    /// <summary>The monitor area (physical pixels) this window must cover.</summary>
    internal Rect WantedBoundsInPixels => _boundsInPixels;

    private IntPtr PlacementHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == SaverPlacement.WmGetDpiScaledSize && !_placementFailed && SaverPlacement.AnswerScaledSize(lParam, _boundsInPixels))
        {
            handled = true;
            return new IntPtr(1);
        }

        return IntPtr.Zero;
    }

    private void QueueReassert()
    {
        if (_reassertQueued || _closed || _placementFailed) return;
        _reassertQueued = true;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _reassertQueued = false;
            Reassert();
        }), DispatcherPriority.Send);
    }

    /// <summary>Puts the window back on its monitor area when its real rectangle is anywhere else (after a DPI change, for example).</summary>
    private void Reassert()
    {
        if (_placementFailed || _closed) return;
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out NativeRect r)) return;
        var now = new Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        if (!SaverPlacement.NeedsReplace(now, _boundsInPixels))
        {
            _placementRetries = 0;
            return;
        }

        if (++_placementRetries > SaverPlacement.MaxRetries)
        {
            if (_placementRetries == SaverPlacement.MaxRetries + 1)
                AppLog.Error($"[{_label}] Windows keeps the window at {now} instead of {_boundsInPixels}; leaving it there.");
            return;
        }

        AppLog.Info($"[{_label}] The window was moved or resized to {now} (a display scaling change); putting it back on {_boundsInPixels}.");
        SetWindowPos(hwnd, HwndTopmost, (int)_boundsInPixels.X, (int)_boundsInPixels.Y, (int)_boundsInPixels.Width, (int)_boundsInPixels.Height,
            SwpShowWindow | SwpNoActivate);
    }

    // ---- start ----

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_playlist is null)
        {
            if (_problem is not null)
            {
                AppLog.Info($"[{_label}] Nothing to play: {_problem}");
                ShowStatus($"{_problem}\n\nOpen the settings (run this program without arguments) to choose videos.");
            }

            return; // Otherwise: a plain black window that only waits for input.
        }

        try
        {
            StartOpenTimer();
            if (ForceFallback)
            {
                if (SafeModePolicy.StartWithBasicPlayer(_playlist.Entries))
                {
                    StartFallback("the previous runs ended unexpectedly, so the basic player is used this time");
                    return;
                }

                // The basic player cannot open WebM (the built-in catalogue): starting it would leave nothing to play.
                AppLog.Info($"[{_label}] The previous runs ended unexpectedly, but the basic player cannot play these videos (WebM), so the web player is used; it still falls back by itself if it fails.");
            }

            await StartWebPlayerAsync();
        }
        catch (Exception ex)
        {
            // A screen saver must never crash while starting.
            AppLog.Error($"[{_label}] The crossfade player could not start", ex);
            StartFallback("the crossfade player failed to start: " + ex.Message);
        }
    }

    // ---- WebView2 crossfade player ----

    private async Task StartWebPlayerAsync()
    {
        string dataFolder = Path.Combine(SettingsStore.FolderPath, "webview2");
        var options = new CoreWebView2EnvironmentOptions
        {
            AdditionalBrowserArguments = "--autoplay-policy=no-user-gesture-required",
        };

        var view = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.Black };
        Root.Children.Insert(0, view);
        _web = view;

        try
        {
            CoreWebView2Environment environment = await CoreWebView2Environment.CreateAsync(null, dataFolder, options);
            await view.EnsureCoreWebView2Async(environment);
        }
        catch (Exception ex)
        {
            AppLog.Error($"[{_label}] WebView2 could not start", ex);
            StartFallback("WebView2 could not start (" + ex.Message + "). The WebView2 Runtime is free from Microsoft");
            return;
        }

        CoreWebView2 core = view.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.WebMessageReceived += OnWebMessage;
        core.ProcessFailed += (_, args) =>
        {
            AppLog.Error($"[{_label}] WebView2 process failed: {args.ProcessFailedKind}");
            if (_usingFallback || _closed)
            {
                return;
            }

            // First try to start the web player again (a few times, with growing pauses); only then fall back to the basic player.
            if (_settings.AutoRecover && _playlist is not null && _playlist.Health.TryRestart(out TimeSpan delay))
            {
                AppLog.Info($"[{_label}] Restarting the web player in {delay.TotalSeconds:0.#} s (restart {_playlist.Health.RestartsInWindow} of 3).");
                _ = RestartWebPlayerAsync(delay);
            }
            else
            {
                StartFallback($"the web player stopped working ({args.ProcessFailedKind})");
            }
        };

        // Lets the page load local files as https://aerialN.example/<file name>.
        foreach (string folder in FoldersOf(_playlist!))
        {
            core.SetVirtualHostNameToFolderMapping(HostFor(folder), folder, CoreWebView2HostResourceAccessKind.Allow);
        }

        string config = JsonSerializer.Serialize(PlaybackConfig.ForPage(_settings, _playAudio, 0));

        AppLog.Info($"[{_label}] Starting the cinematic player (WebView2 {SafeVersion()}), {_playlist!.Count} video(s), " +
                    $"transition {TransitionStyles.NameOf(_settings.TransitionStyle)} {_settings.FadeSeconds:0.0}s, order {_settings.PlayOrder}, " +
                    $"picture {_settings.FitMode}, speed {_settings.PlaybackSpeed:0.0#}x.");
        core.NavigateToString(PlayerHtml.Page.Replace(PlayerHtml.ConfigToken, config));
        view.Focus();
    }

    /// <summary>Throws the stopped web view away and starts a new one. The playlist carries on with the next video.</summary>
    private async Task RestartWebPlayerAsync(TimeSpan delay)
    {
        if (_restarting)
        {
            return;
        }

        _restarting = true;
        try
        {
            WebView2? old = _web;
            _web = null;
            await Dispatcher.BeginInvoke(new Action(() =>
            {
                if (old is not null)
                {
                    Root.Children.Remove(old);
                    old.Dispose();
                }
            }));
            await Task.Delay(delay);
            if (_closed || _usingFallback)
            {
                return;
            }

            await StartWebPlayerAsync();
        }
        catch (Exception ex)
        {
            AppLog.Error($"[{_label}] The web player could not be restarted", ex);
            StartFallback("the web player could not be restarted: " + ex.Message);
        }
        finally
        {
            _restarting = false;
        }
    }

    private static IEnumerable<string> FoldersOf(PlaylistController playlist) =>
        playlist.Entries.Select(e => Path.GetDirectoryName(e.FilePath) ?? "").Where(f => f.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase);

    private string HostFor(string folder)
    {
        if (!_hostByFolder.TryGetValue(folder, out string? host))
        {
            host = $"aerial{_hostByFolder.Count + 1}.example";
            _hostByFolder[folder] = host;
        }

        return host;
    }

    private static string SafeVersion()
    {
        try
        {
            return CoreWebView2Environment.GetAvailableBrowserVersionString();
        }
        catch (Exception)
        {
            return "version unknown";
        }
    }

    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string? json;
        try
        {
            json = e.TryGetWebMessageAsString();
        }
        catch (ArgumentException)
        {
            return;
        }

        PlayerMessage? message = PlayerMessageParser.Parse(json);
        if (message is null || _usingFallback || _playlist is null)
        {
            return;
        }

        switch (message)
        {
            case NeedMessage need:
                SendNextItem(need.Purpose);
                break;

            case PlayingMessage playing:
                StopOpenTimer();
                _playlist.ReportPlaying(playing.Id);
                _sizes[playing.Id] = (playing.Width, playing.Height);
                History?.RecordVerified(playing.Id, playing.Width, playing.Height, 0);
                AppLog.Info($"[{_label}] Now playing '{_playlist.Find(playing.Id)?.Title}': the player decodes it at {playing.Width}x{playing.Height}.");
                SelfTestSink?.Invoke("playing", $"{playing.Id}|{playing.Width}|{playing.Height}");
                if (!_firstPlayingLogged)
                {
                    _firstPlayingLogged = true;
                    AppLog.Info($"[{_label}] First video is playing: {_playlist.Find(playing.Id)?.Title}");
                }

                break;

            case ItemErrorMessage error:
                AppLog.Error($"[{_label}] Video error in the web player (code {error.Code}): {error.Text} - {_playlist.Find(error.Id)?.FilePath}");
                SelfTestSink?.Invoke("error", $"code {error.Code}: {error.Text}");
                if (_playlist.ReportError(error.Id, error.Text))
                {
                    StartFallback("none of the videos could be played by the web player");
                }

                break;

            case StatsMessage stats:
            {
                (int width, int height) = LastSize(stats.Id);
                History?.RecordVerified(stats.Id, width, height, stats.Fps);
                string drops = stats.Total > 0 ? $", {stats.Dropped} of {stats.Total} frames dropped ({100.0 * stats.Dropped / stats.Total:0.#}%)" : "";
                string rate = stats.Fps > 0 ? stats.Fps.ToString("0.#") + " fps" : "frame rate not measured yet";
                AppLog.Info($"[{_label}] Playback of '{_playlist.Find(stats.Id)?.Title}': {rate}{drops}.");
                break;
            }

            case InputMessage input:
                if (InputRules.PageInputEndsSaver(input.Kind)) ExitIfArmed();
                break;

            case LogMessage log:
                AppLog.Info($"[{_label}] player: {log.Text}");
                SelfTestSink?.Invoke("log", log.Text);
                break;

            case FatalMessage fatal:
                AppLog.Error($"[{_label}] The player page crashed: {fatal.Text}");
                SelfTestSink?.Invoke("fatal", fatal.Text);
                StartFallback("the web player page failed: " + fatal.Text);
                break;
        }
    }

    private readonly Dictionary<string, (int Width, int Height)> _sizes = new(StringComparer.OrdinalIgnoreCase);

    private (int Width, int Height) LastSize(string id) => _sizes.TryGetValue(id, out var size) ? size : (0, 0);

    private void SendNextItem(string purpose)
    {
        PlaylistEntry? entry = _playlist!.NextEntry();
        if (entry is null)
        {
            // Nothing playable is left (every file is missing or failed). Say so instead of leaving a black screen.
            string detail = _playlist.Skipped.Count > 0 ? "\n\n" + string.Join("\n", _playlist.Skipped.Take(3)) : "";
            ShowStatus("None of the selected videos can be played right now." + detail);
            return;
        }

        if (_web?.CoreWebView2 is null)
        {
            return;
        }

        string folder = Path.GetDirectoryName(entry.FilePath) ?? "";
        string src = $"https://{HostFor(folder)}/{Uri.EscapeDataString(Path.GetFileName(entry.FilePath))}";
        string json = JsonSerializer.Serialize(new
        {
            cmd = "item",
            purpose,
            id = entry.Id,
            src,
            trimStart = entry.TrimStart,
            trimEnd = entry.TrimEnd,
            silent = AudioPlan.IsSilent(_settings, entry.Id, _playAudio),
        });
        _web.CoreWebView2.PostWebMessageAsJson(json);
    }

    // ---- MediaElement fallback (no crossfade) ----

    private void StartFallback(string reason)
    {
        if (_usingFallback)
        {
            return;
        }

        _usingFallback = true;
        AppLog.Info($"[{_label}] Switching to the basic MediaElement player: {reason}");
        SelfTestSink?.Invoke("fallback", reason);

        if (_web is not null)
        {
            // Removed after the current event returns: the web view must not be disposed from inside its own event.
            WebView2 old = _web;
            _web = null;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                Root.Children.Remove(old);
                old.Dispose();
            }));
        }

        var usable = _playlist!.Entries.Where(e => MediaFormats.CanPlayWithMediaElement(e.FilePath) && File.Exists(e.FilePath)).ToList();
        if (usable.Count == 0)
        {
            StopOpenTimer();
            string detail = _playlist.RecentFailures.Count > 0 ? "\n\n" + string.Join("\n", _playlist.RecentFailures.Take(3)) : "";
            ShowStatus("The videos could not be played: " + reason + ".\nWebM videos need the Microsoft WebView2 Runtime (free, already part of Windows 11)." + detail);
            return;
        }

        _fallbackList = new PlaylistController(usable, _settings.PlayOrder, null, History, null, _playlist!.Health);
        Player.Visibility = Visibility.Visible;
        StartOpenTimer();
        PlayNextFallback();
    }

    private void PlayNextFallback()
    {
        _fallbackCurrent = _fallbackList!.NextEntry();
        if (_fallbackCurrent is null)
        {
            return;
        }

        try
        {
            AppLog.Info($"[{_label}] Loading video: {_fallbackCurrent.FilePath}");
            Player.IsMuted = AudioPlan.IsSilent(_settings, _fallbackCurrent.Id, _playAudio);
            Player.Source = new Uri(_fallbackCurrent.FilePath, UriKind.Absolute);
            Player.Play();
        }
        catch (Exception ex)
        {
            AppLog.Error($"[{_label}] Could not start playback", ex);
            ShowStatus(MediaErrorText.Describe(ex));
        }
    }

    private void OnMediaOpened(object sender, RoutedEventArgs e)
    {
        StopOpenTimer();
        StatusText.Visibility = Visibility.Collapsed;
        _fallbackList?.ReportPlaying(_fallbackCurrent?.Id ?? "");

        AppLog.Info(
            $"[{_label}] Video opened: {Player.NaturalVideoWidth}x{Player.NaturalVideoHeight}, " +
            $"has video: {Player.HasVideo}, has audio: {Player.HasAudio}, muted: {Player.IsMuted}");

        if (!Player.HasVideo)
        {
            AppLog.Error($"[{_label}] The file opened but contains no video track.");
            ShowStatus("This file does not contain a video track.");
        }
    }

    /// <summary>Plays the next video (a plain cut; the crossfade needs the web player). With one video, restarts it.</summary>
    private void OnMediaEnded(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_fallbackList is { Count: > 1 })
            {
                PlayNextFallback();
            }
            else
            {
                Player.Position = TimeSpan.Zero;
                Player.Play();
            }
        }
        catch (Exception ex)
        {
            AppLog.Error($"[{_label}] Could not continue to the next video", ex);
            ShowStatus(MediaErrorText.Describe(ex));
        }
    }

    private void OnMediaFailed(object? sender, ExceptionRoutedEventArgs e)
    {
        StopOpenTimer();

        AppLog.Error(
            $"[{_label}] Video failed to play (HRESULT {MediaErrorText.FormatHResult(e.ErrorException)}) for {_fallbackCurrent?.FilePath}",
            e.ErrorException);

        string text = MediaErrorText.Describe(e.ErrorException);
        if (_fallbackList is not null && _fallbackCurrent is not null && _fallbackList.Count > 1
            && !_fallbackList.ReportError(_fallbackCurrent.Id, text))
        {
            PlayNextFallback();
            return;
        }

        ShowStatus(text);
    }

    // ---- timers and status ----

    private void StartOpenTimer()
    {
        StopOpenTimer();
        _openTimer = new DispatcherTimer { Interval = OpenTimeout };
        _openTimer.Tick += OnOpenTimeout;
        _openTimer.Start();
    }

    private void OnOpenTimeout(object? sender, EventArgs e)
    {
        StopOpenTimer();
        AppLog.Error($"[{_label}] Nothing was playing after {OpenTimeout.TotalSeconds:0} seconds.");
        if (!_usingFallback && _playlist is not null)
        {
            StartFallback("the web player did not start playing in time");
            return;
        }

        ShowStatus("The video is taking too long to load. It may be very large, on a slow drive, or in a format Windows cannot open.");
    }

    private void StopOpenTimer()
    {
        if (_openTimer is not null)
        {
            _openTimer.Stop();
            _openTimer.Tick -= OnOpenTimeout;
            _openTimer = null;
        }
    }

    private void ShowStatus(string text)
    {
        StatusText.Text = text;
        StatusText.Visibility = Visibility.Visible;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _closed = true;
        StopOpenTimer();

        try
        {
            Player.Close();
            _web?.Dispose();
        }
        catch (Exception ex)
        {
            AppLog.Error($"[{_label}] Error while releasing the video player", ex);
        }

        if (!Retiring) RequestExit(endedByUser: false); // closed some other way, not by a key or a click
    }

    // ---- exit on input ----

    private readonly DispatcherTimer _cursorTimer = new() { Interval = CursorPolicy.HideAfter };
    private readonly DispatcherTimer _cursorPoll = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private (int X, int Y) _lastPointer = (int.MinValue, int.MinValue);

    private void OnCursorActivity(object sender, MouseEventArgs e) => WakeCursor();

    /// <summary>Shows the pointer for a moment. The video page may not be handed the mouse events, so the app also watches the pointer itself and tells the page.</summary>
    private void WakeCursor()
    {
        Cursor = Cursors.Arrow;
        _cursorTimer.Stop();
        _cursorTimer.Start();
        if (_web?.CoreWebView2 is { } core) _ = core.ExecuteScriptAsync("window.aeroCursor && window.aeroCursor()");
    }

    private readonly MouseEndRule _mouseEnd = new();

    private void PollPointer()
    {
        if (!GetCursorPos(out PointNative p)) return;
        bool moved = CursorPolicy.Moved(_lastPointer, (p.X, p.Y));
        _lastPointer = (p.X, p.Y);
        if (moved) WakeCursor();
        if (_settings.EndOnMouseMove && _mouseEnd.Observe((p.X, p.Y), IsArmed)) RequestExit();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PointNative { public int X, Y; }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out PointNative p);

    private bool IsArmed => _sinceCreated.Elapsed >= InputGracePeriod;

    private void ExitIfArmed()
    {
        if (IsArmed)
        {
            RequestExit();
        }
    }

    /// <summary>What to do first when a person ends the screen saver (the app sets it to "lock the PC" when that option is on).</summary>
    internal static Action? UserEndedSaver { get; set; }

    /// <summary>Ends the whole application (all monitors). Safe to call repeatedly. A key, click, wheel, touch or mouse movement is "ended by the user".</summary>
    internal static void RequestExit(bool endedByUser = true) =>
        TryRequestExit(ref s_exitRequested, endedByUser, UserEndedSaver, () => Application.Current?.Shutdown());

    /// <summary>
    /// The decision behind RequestExit, with everything it touches passed in so the tests can run it. Only the first request counts. When a person ended
    /// the saver, the hook runs first (while the saver still covers the screen); whatever it does, the saver always ends.
    /// </summary>
    internal static void TryRequestExit(ref bool requested, bool endedByUser, Action? onUserEnded, Action shutdown)
    {
        if (requested)
        {
            return;
        }

        requested = true;
        if (endedByUser && onUserEnded is not null)
        {
            try
            {
                onUserEnded();
            }
            catch (Exception ex)
            {
                AppLog.Error("Something that should run when the screen saver is ended failed; ending it anyway", ex);
            }
        }

        shutdown();
    }


    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

}

/// <summary>
/// How a screen saver window keeps covering exactly its monitor area in physical pixels when monitors use different scaling. Windows asks a
/// per-monitor-aware window what size it wants at a new DPI (WM_GETDPISCALEDSIZE) and then resizes it (WM_DPICHANGED); the answer here is
/// always the same pixels, and a window that still ends up elsewhere is put back.
/// </summary>
internal static class SaverPlacement
{
    public const int WmDpiChanged = 0x02E0;
    public const int WmGetDpiScaledSize = 0x02E4;

    /// <summary>How many times in a row the window is put back before Drift accepts where Windows keeps it (no endless tug of war).</summary>
    public const int MaxRetries = 3;

    /// <summary>True when the window is more than half a pixel away from the area it must cover.</summary>
    public static bool NeedsReplace(Rect actual, Rect wanted) =>
        Math.Abs(actual.X - wanted.X) > 0.5 || Math.Abs(actual.Y - wanted.Y) > 0.5
        || Math.Abs(actual.Width - wanted.Width) > 0.5 || Math.Abs(actual.Height - wanted.Height) > 0.5;

    /// <summary>
    /// Answers WM_GETDPISCALEDSIZE: writes the wanted size in pixels into the SIZE that <paramref name="sizePointer"/> points to, so the DPI
    /// change keeps the window's pixel size. Returns false (Windows then scales as usual) when there is no usable size.
    /// </summary>
    public static bool AnswerScaledSize(IntPtr sizePointer, Rect wanted)
    {
        if (sizePointer == IntPtr.Zero || wanted.IsEmpty || wanted.Width < 1 || wanted.Height < 1) return false;
        Marshal.WriteInt32(sizePointer, 0, (int)wanted.Width);
        Marshal.WriteInt32(sizePointer, 4, (int)wanted.Height);
        return true;
    }
}

/// <summary>Which keys do not count as "the user came back" for the screen saver.</summary>
internal static class InputRules
{
    /// <summary>Set to true on any element (for example a player-control button) that must stay usable without ending the saver.</summary>
    public static readonly DependencyProperty KeepAliveProperty =
        DependencyProperty.RegisterAttached("KeepAlive", typeof(bool), typeof(InputRules), new PropertyMetadata(false));

    public static void SetKeepAlive(DependencyObject o, bool value) => o.SetValue(KeepAliveProperty, value);
    public static bool GetKeepAlive(DependencyObject o) => (bool)o.GetValue(KeepAliveProperty);

    /// <summary>True when the element, or any parent of it, is marked KeepAlive.</summary>
    public static bool IsOverKeepAlive(DependencyObject? source)
    {
        for (DependencyObject? o = source; o is not null; o = o is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D ? System.Windows.Media.VisualTreeHelper.GetParent(o) : LogicalTreeHelper.GetParent(o))
        {
            if (GetKeepAlive(o)) return true;
        }

        return false;
    }

    public static bool IsMediaKey(Key key) => key is Key.MediaPlayPause or Key.MediaNextTrack or Key.MediaPreviousTrack or Key.MediaStop
        or Key.VolumeUp or Key.VolumeDown or Key.VolumeMute;

    private static Dynamic.ShortcutMods s_shortcutMods;

    /// <summary>
    /// The Island's global shortcut (Ctrl+Alt+Space by default) is made of keys that normally end the saver. While the shortcut is on, its modifier keys
    /// alone do not; the main key is taken by Windows itself when the whole combination is pressed, and pressed alone it still ends the saver.
    /// Pass <see cref="Dynamic.ShortcutMods.None"/> to switch this off.
    /// </summary>
    public static void ExemptShortcutModifiers(Dynamic.ShortcutMods mods) => s_shortcutMods = mods;

    private static bool IsExemptModifier(Key key) => key switch
    {
        Key.LeftCtrl or Key.RightCtrl => (s_shortcutMods & Dynamic.ShortcutMods.Ctrl) != 0,
        Key.LeftAlt or Key.RightAlt => (s_shortcutMods & Dynamic.ShortcutMods.Alt) != 0,
        Key.LeftShift or Key.RightShift => (s_shortcutMods & Dynamic.ShortcutMods.Shift) != 0,
        Key.LWin or Key.RWin => (s_shortcutMods & Dynamic.ShortcutMods.Win) != 0,
        _ => false,
    };

    private static bool IsExemptModifierName(string name) => name switch
    {
        "Control" => (s_shortcutMods & Dynamic.ShortcutMods.Ctrl) != 0,
        "Alt" => (s_shortcutMods & Dynamic.ShortcutMods.Alt) != 0,
        "Shift" => (s_shortcutMods & Dynamic.ShortcutMods.Shift) != 0,
        "Meta" or "OS" => (s_shortcutMods & Dynamic.ShortcutMods.Win) != 0,
        _ => false,
    };

    /// <summary>Every key ends the saver (Escape included) except the media and volume keys, and the modifier keys of the Island's shortcut.</summary>
    public static bool KeyEndsSaver(Key key) => !IsMediaKey(key) && !IsExemptModifier(key);

    /// <summary>Input relayed from the video page: "kind" or "keydown:KeyName". Mouse movement never ends the saver; media keys do not either.</summary>
    public static bool PageInputEndsSaver(string kind)
    {
        if (string.Equals(kind, "mouse-move", StringComparison.OrdinalIgnoreCase) || string.Equals(kind, "mousemove", StringComparison.OrdinalIgnoreCase)) return false;
        const string prefix = "keydown:";
        if (kind.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            string name = kind[prefix.Length..];
            if (name.StartsWith("Media", StringComparison.OrdinalIgnoreCase) || name.StartsWith("AudioVolume", StringComparison.OrdinalIgnoreCase)) return false;
            if (IsExemptModifierName(name)) return false;
        }

        return true;
    }
}

/// <summary>
/// The "End the screen saver when the mouse moves" option. The pointer's position when the start-up grace period ends is the starting point; only a
/// move of more than <see cref="Threshold"/> pixels from there ends the saver, so a desk that is nudged or an optical mouse that jitters does not.
/// </summary>
internal sealed class MouseEndRule
{
    public const int Threshold = 12;

    private (int X, int Y)? _start;

    /// <summary>Takes a pointer reading; true when the user moved the mouse on purpose. Readings before <paramref name="armed"/> are ignored.</summary>
    public bool Observe((int X, int Y) now, bool armed)
    {
        if (!armed) return false;
        if (_start is not { } start)
        {
            _start = now;
            return false;
        }

        long dx = now.X - start.X, dy = now.Y - start.Y;
        return dx * dx + dy * dy > (long)Threshold * Threshold;
    }
}

/// <summary>When the pointer shows and hides in the saver. Moving it ends the saver only when the user chose that (<see cref="MouseEndRule"/>).</summary>
internal static class CursorPolicy
{
    public static readonly TimeSpan HideAfter = TimeSpan.FromSeconds(2.5);

    /// <summary>True when the pointer is somewhere new. The very first reading only records a position (the saver starting is not the user moving the mouse).</summary>
    public static bool Moved((int X, int Y) last, (int X, int Y) now) =>
        last.X != int.MinValue && (last.X != now.X || last.Y != now.Y);
}
