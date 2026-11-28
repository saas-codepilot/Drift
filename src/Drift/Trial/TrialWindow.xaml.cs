using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;

namespace Drift.Trial;

/// <summary>
/// A small side-by-side trial: the same video file, shown with the current WPF MediaElement or with
/// WebView2 HTML5 video, in the same area. It reports only what it can really measure, and says "not measured"
/// for everything else. It does not change the screen saver or the saved settings.
/// </summary>
public partial class TrialWindow : Window
{
    private const string HostName = "trial.local";

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Stopwatch _mediaStartup = new();
    private readonly FrameTimingAnalyzer _frames = new();
    private readonly RestartGapEstimator _restart = new();
    private readonly DispatcherTimer _fastTimer = new() { Interval = TimeSpan.FromMilliseconds(20) };
    private readonly DispatcherTimer _reportTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Dictionary<TrialEngine, TrialSnapshot> _results = new();

    private bool _ready;
    private bool _runActive;
    private int _runId;
    private TrialEngine _runEngine;
    private bool _runNative;

    private string? _videoPath;
    private string? _codecGuess;
    private long _fileBytes;

    private WebView2? _web;
    private string? _webViewVersion;

    private bool _fullscreen;
    private bool _hudOn = true;
    private WindowState _savedState;
    private WindowStyle _savedStyle;
    private ResizeMode _savedResize;
    private bool _savedTopmost;

    // MediaElement measurements
    private double? _meStartupMs;
    private int _meWidth;
    private int _meHeight;
    private double? _meDuration;
    private int _meLoops;
    private double? _meLastGap;
    private double? _meWorstGap;
    private string? _meError;

    // WebView2 measurements
    private double? _wvStartupMs;
    private int _wvWidth;
    private int _wvHeight;
    private double? _wvDuration;
    private long? _wvTotal;
    private long? _wvDropped;
    private IReadOnlyList<CodecCapability> _wvCaps = Array.Empty<CodecCapability>();
    private string? _wvError;

    public TrialWindow()
    {
        AccessibleNames.Watch(this); // names for screen readers, also for controls added later
        InitializeComponent();

        SetVideo(SettingsStore.Load().VideoPaths.FirstOrDefault());

        Player.MediaOpened += OnMediaOpened;
        Player.MediaEnded += OnMediaEnded;
        Player.MediaFailed += OnMediaFailed;

        _fastTimer.Tick += OnFastTick;
        _reportTimer.Tick += (_, _) => RefreshReport();

        HintText.Text = "F11 = fullscreen   |   Esc = leave fullscreen   |   H = show or hide the numbers in fullscreen. " +
                        "Judge sharpness and smoothness by eye in fullscreen; the numbers cover the rest.";

        // Radio buttons raise Checked while the window is still being built; ignore that until it has loaded.
        Loaded += (_, _) =>
        {
            _ready = true;
            _fastTimer.Start();
            _reportTimer.Start();
            StartRun();
        };

        Closed += OnClosed;
    }

    private TrialEngine SelectedEngine => EngineWeb.IsChecked == true ? TrialEngine.WebView2 : TrialEngine.MediaElement;

    private bool SelectedNative => ScaleNative.IsChecked == true;

    // ---------------------------------------------------------------- choosing and starting

    private void SetVideo(string? path)
    {
        _videoPath = path;
        VideoNameText.Text = string.IsNullOrWhiteSpace(path) ? "(no video chosen)" : Path.GetFileName(path);

        _codecGuess = null;
        _fileBytes = 0;

        if (VideoSupport.Check(path) == VideoCheckResult.Ok)
        {
            try
            {
                _fileBytes = new FileInfo(path!).Length;
            }
            catch (IOException)
            {
                // Size is only extra information.
            }

            _codecGuess = VideoCodecGuess.GuessFromFile(path!);
        }

        // A different file starts a fresh comparison.
        _results.Clear();
    }

    private void OnChooseVideo(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose the video to test",
            Filter = VideoSupport.OpenFileDialogFilter,
            CheckFileExists = true,
        };

        if (dialog.ShowDialog(this) == true)
        {
            SetVideo(dialog.FileName);
            StartRun();
        }
    }

    private void OnOptionChanged(object sender, RoutedEventArgs e)
    {
        if (_ready)
        {
            StartRun();
        }
    }

    private void OnRestart(object sender, RoutedEventArgs e) => StartRun();

    private async void StartRun()
    {
        if (!_ready)
        {
            return;
        }

        int id = ++_runId;

        try
        {
            StopRun();

            VideoCheckResult check = VideoSupport.Check(_videoPath);
            if (check != VideoCheckResult.Ok)
            {
                ShowMessage(VideoSupport.Describe(check) + "\n\nUse \"Choose video...\" above.");
                RefreshReport();
                return;
            }

            ShowMessage(null);
            ResetCounters();

            _runEngine = SelectedEngine;
            _runNative = SelectedNative;
            _runActive = true;

            AppLog.Info($"Trial: starting {_runEngine}, {(_runNative ? "1:1" : "fit")}, file {_videoPath}");

            if (_runEngine == TrialEngine.MediaElement)
            {
                StartMediaElement();
            }
            else
            {
                await StartWebViewAsync(id);
            }
        }
        catch (Exception ex)
        {
            // This is a test tool: show what went wrong instead of closing.
            AppLog.Error("Trial: could not start playback", ex);
            ShowMessage($"Could not start: {ex.Message}");
        }

        RefreshReport();
    }

    private void StopRun()
    {
        if (_runActive)
        {
            _results[_runEngine] = BuildSnapshot(_runEngine);
        }

        _runActive = false;
        _restart.Cancel();

        try
        {
            Player.Stop();
            Player.Close();
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            AppLog.Error("Trial: error while stopping MediaElement", ex);
        }

        try
        {
            _web?.CoreWebView2?.Navigate("about:blank");
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or ArgumentException)
        {
            AppLog.Error("Trial: error while stopping WebView2", ex);
        }

        Hud.Visibility = Visibility.Collapsed;
    }

    private void ResetCounters()
    {
        _frames.Reset();

        _meStartupMs = null;
        _meWidth = 0;
        _meHeight = 0;
        _meDuration = null;
        _meLoops = 0;
        _meLastGap = null;
        _meWorstGap = null;
        _meError = null;

        _wvStartupMs = null;
        _wvWidth = 0;
        _wvHeight = 0;
        _wvDuration = null;
        _wvTotal = null;
        _wvDropped = null;
        _wvCaps = Array.Empty<CodecCapability>();
        _wvError = null;
    }

    // ---------------------------------------------------------------- MediaElement

    private void StartMediaElement()
    {
        if (_web is not null)
        {
            _web.Visibility = Visibility.Collapsed;
        }

        Player.Visibility = Visibility.Visible;
        ApplyMediaElementScale();

        _mediaStartup.Restart();
        Player.Source = new Uri(_videoPath!, UriKind.Absolute);
        Player.Play();
    }

    private void ApplyMediaElementScale()
    {
        if (_runNative && _meWidth > 0 && _meHeight > 0)
        {
            // One video pixel per physical screen pixel.
            DpiScale dpi = VisualTreeHelper.GetDpi(this);
            Player.Stretch = Stretch.Fill;
            Player.Width = _meWidth / dpi.DpiScaleX;
            Player.Height = _meHeight / dpi.DpiScaleY;
        }
        else
        {
            Player.Stretch = Stretch.Uniform;
            Player.Width = double.NaN;
            Player.Height = double.NaN;
        }
    }

    private void OnMediaOpened(object sender, RoutedEventArgs e)
    {
        if (!_runActive || _runEngine != TrialEngine.MediaElement)
        {
            return;
        }

        _meStartupMs = _mediaStartup.Elapsed.TotalMilliseconds;
        _meWidth = Player.NaturalVideoWidth;
        _meHeight = Player.NaturalVideoHeight;
        _meDuration = Player.NaturalDuration.HasTimeSpan ? Player.NaturalDuration.TimeSpan.TotalSeconds : null;

        ApplyMediaElementScale();

        if (!Player.HasVideo)
        {
            _meError = "This file has no video track.";
        }

        AppLog.Info($"Trial: MediaElement opened {_meWidth}x{_meHeight} after {_meStartupMs:0} ms");
    }

    private void OnMediaEnded(object sender, RoutedEventArgs e)
    {
        if (!_runActive || _runEngine != TrialEngine.MediaElement)
        {
            return;
        }

        double endMs = Player.NaturalDuration.HasTimeSpan
            ? Player.NaturalDuration.TimeSpan.TotalMilliseconds
            : Player.Position.TotalMilliseconds;

        // Exactly what the screen saver does today.
        Player.Position = TimeSpan.Zero;
        Player.Play();

        _restart.Begin(_clock.Elapsed.TotalMilliseconds, endMs);
        _meLoops++;
    }

    private void OnMediaFailed(object? sender, ExceptionRoutedEventArgs e)
    {
        if (!_runActive || _runEngine != TrialEngine.MediaElement)
        {
            return;
        }

        _meError = MediaErrorText.Describe(e.ErrorException);
        AppLog.Error($"Trial: MediaElement failed (HRESULT {MediaErrorText.FormatHResult(e.ErrorException)})", e.ErrorException);
        RefreshReport();
    }

    private void OnFastTick(object? sender, EventArgs e)
    {
        if (!_runActive || _runEngine != TrialEngine.MediaElement || !_restart.IsWaiting)
        {
            return;
        }

        if (_restart.TryComplete(_clock.Elapsed.TotalMilliseconds, Player.Position.TotalMilliseconds, out double gap))
        {
            _meLastGap = gap;
            _meWorstGap = Math.Max(_meWorstGap ?? 0, gap);
        }
    }

    // ---------------------------------------------------------------- WebView2

    private async Task StartWebViewAsync(int id)
    {
        Player.Visibility = Visibility.Collapsed;

        if (_web is null)
        {
            ShowMessage("Starting WebView2...");

            _webViewVersion ??= ReadWebViewVersion();

            var view = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.Black };
            VideoHost.Children.Insert(0, view);

            try
            {
                string dataFolder = Path.Combine(SettingsStore.FolderPath, "webview2");
                var options = new CoreWebView2EnvironmentOptions
                {
                    AdditionalBrowserArguments = "--autoplay-policy=no-user-gesture-required",
                };

                CoreWebView2Environment environment = await CoreWebView2Environment.CreateAsync(null, dataFolder, options);
                await view.EnsureCoreWebView2Async(environment);
            }
            catch (Exception ex)
            {
                VideoHost.Children.Remove(view);
                view.Dispose();

                AppLog.Error("Trial: WebView2 could not start", ex);
                _wvError = $"WebView2 could not start: {ex.Message}";
                ShowMessage(_wvError + "\n\nThe WebView2 Runtime may be missing. It is free from Microsoft and is already part of Windows 11.");
                return;
            }

            view.CoreWebView2.WebMessageReceived += OnWebMessage;
            view.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            view.CoreWebView2.Settings.IsStatusBarEnabled = false;
            view.CoreWebView2.Settings.AreBrowserAcceleratorKeysEnabled = false;
            view.CoreWebView2.ProcessFailed += (_, args) =>
            {
                AppLog.Error($"Trial: WebView2 process failed: {args.ProcessFailedKind}");
                _wvError = $"A WebView2 process failed ({args.ProcessFailedKind}).";
            };

            _web = view;
        }

        if (id != _runId)
        {
            // The user changed something while WebView2 was starting; a newer run is in charge now.
            return;
        }

        CoreWebView2 core = _web.CoreWebView2;
        string folder = Path.GetDirectoryName(_videoPath!)!;
        string fileName = Path.GetFileName(_videoPath!);

        // Lets the page load the local file as https://trial.local/<file name>.
        core.SetVirtualHostNameToFolderMapping(HostName, folder, CoreWebView2HostResourceAccessKind.Allow);

        string config = JsonSerializer.Serialize(new
        {
            src = $"https://{HostName}/{Uri.EscapeDataString(fileName)}",
            scale = _runNative ? "native" : "fit",
            loop = true,
            bytes = _fileBytes,
            hud = _fullscreen && _hudOn,
        });

        ShowMessage(null);
        _web.Visibility = Visibility.Visible;
        core.NavigateToString(TrialHtml.Page.Replace("__CONFIG__", config));
        _web.Focus();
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

        TrialMessage? message = TrialMessageParser.Parse(json);

        if (message is KeyMessage key)
        {
            HandleKey(key.Key);
            return;
        }

        if (!_runActive || _runEngine != TrialEngine.WebView2)
        {
            return;
        }

        switch (message)
        {
            case FramesMessage frames:
                foreach (FrameSample sample in frames.Samples)
                {
                    _frames.Add(sample);
                }

                _wvWidth = frames.Width;
                _wvHeight = frames.Height;
                _wvDuration = frames.DurationSeconds;
                _wvTotal = frames.TotalFrames;
                _wvDropped = frames.DroppedFrames;
                break;

            case FirstFrameMessage first:
                _wvStartupMs = first.Ms;
                break;

            case CapsMessage caps:
                _wvCaps = caps.Items;
                if (caps.Items.Count == 0 && !string.IsNullOrWhiteSpace(caps.Note))
                {
                    _wvError = caps.Note;
                }

                break;

            case VideoErrorMessage error:
                _wvError = error.Text;
                AppLog.Error($"Trial: WebView2 video error {error.Code}: {error.Text}");
                break;
        }
    }

    private static string? ReadWebViewVersion()
    {
        try
        {
            return CoreWebView2Environment.GetAvailableBrowserVersionString();
        }
        catch (Exception ex)
        {
            AppLog.Error("Trial: could not read the WebView2 runtime version", ex);
            return null;
        }
    }

    private void PostToPage(object message)
    {
        try
        {
            if (_web?.CoreWebView2 is { } core)
            {
                core.PostWebMessageAsJson(JsonSerializer.Serialize(message));
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or ArgumentException)
        {
            AppLog.Error("Trial: could not send a message to the page", ex);
        }
    }

    // ---------------------------------------------------------------- report

    private TrialSnapshot BuildSnapshot(TrialEngine engine)
    {
        string videoName = string.IsNullOrWhiteSpace(_videoPath) ? "(none)" : Path.GetFileName(_videoPath);
        string scaleMode = _runNative ? "1:1 pixels (one video pixel per screen pixel)" : "Fit screen (keeps the shape)";

        if (engine == TrialEngine.MediaElement)
        {
            return new TrialSnapshot
            {
                Engine = engine,
                VideoName = videoName,
                VideoWidth = _meWidth,
                VideoHeight = _meHeight,
                DurationSeconds = _meDuration,
                CodecGuess = _codecGuess,
                FileBytes = _fileBytes,
                ScaleMode = scaleMode,
                Scale = ComputeScale(_meWidth, _meHeight),
                StartupMs = _meStartupMs,
                LoopMode = "restart when MediaEnded fires (what the screen saver does today)",
                Loops = _meLoops,
                LastLoopGapMs = _meLastGap,
                WorstLoopGapMs = _meWorstGap,
                Error = _meError,
            };
        }

        return new TrialSnapshot
        {
            Engine = engine,
            EngineDetail = _webViewVersion is null ? "" : $"runtime {_webViewVersion}",
            VideoName = videoName,
            VideoWidth = _wvWidth,
            VideoHeight = _wvHeight,
            DurationSeconds = _wvDuration,
            Fps = _frames.EstimatedFps,
            CodecGuess = _codecGuess,
            FileBytes = _fileBytes,
            ScaleMode = scaleMode,
            Scale = ComputeScale(_wvWidth, _wvHeight),
            StartupMs = _wvStartupMs,
            LoopMode = "plain HTML5 loop attribute",
            Loops = _frames.LoopCount,
            LastLoopGapMs = _frames.LastLoopGapMs,
            WorstLoopGapMs = _frames.WorstLoopGapMs,
            Frames = _frames.FrameCount > 0 ? _frames.FrameCount : null,
            SkippedFrames = _frames.FrameCount > 0 ? _frames.SkippedFrames : null,
            LateFrames = _frames.FrameCount > 0 ? _frames.LateFrames : null,
            WorstLateMs = _frames.WorstLateMs,
            BrowserTotalFrames = _wvTotal,
            BrowserDroppedFrames = _wvDropped,
            Error = _wvError,
            Capabilities = _wvCaps,
        };
    }

    private ScaleInfo ComputeScale(int videoWidth, int videoHeight)
    {
        if (_runNative)
        {
            return ScaleInfo.OneToOne(videoWidth, videoHeight);
        }

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        return ScaleInfo.Fit(
            videoWidth,
            videoHeight,
            VideoHost.ActualWidth * dpi.DpiScaleX,
            VideoHost.ActualHeight * dpi.DpiScaleY);
    }

    private string BuildEnvironmentText()
    {
        var monitors = MonitorHelper.GetMonitorBoundsInPixels()
            .Select(r => ((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height))
            .ToList();

        return TrialEnvironment.Describe(
            RuntimeInformation.OSDescription,
            typeof(TrialWindow).Assembly.GetName().Version?.ToString(3) ?? "?",
            RuntimeInformation.FrameworkDescription,
            monitors,
            VisualTreeHelper.GetDpi(this).DpiScaleX,
            _webViewVersion,
            DateTime.Now);
    }

    private void RefreshReport()
    {
        if (_runActive)
        {
            _results[_runEngine] = BuildSnapshot(_runEngine);
        }

        _results.TryGetValue(TrialEngine.MediaElement, out TrialSnapshot? media);
        _results.TryGetValue(TrialEngine.WebView2, out TrialSnapshot? web);

        string full = TrialReport.BuildFull(BuildEnvironmentText(), media, web);
        if (ReportBox.Text != full)
        {
            ReportBox.Text = full;
        }

        UpdateHud();
    }

    private void UpdateHud()
    {
        bool show = _fullscreen && _hudOn && _runActive;
        string text = _runActive && _results.TryGetValue(_runEngine, out TrialSnapshot? current)
            ? TrialReport.Build(current)
            : string.Empty;

        if (_runEngine == TrialEngine.MediaElement)
        {
            Hud.Text = text;
            Hud.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            Hud.Visibility = Visibility.Collapsed;
            if (_runActive)
            {
                PostToPage(new { cmd = "hud", text, show });
            }
        }
    }

    private void ShowMessage(string? text)
    {
        MessageText.Text = text ?? string.Empty;
        MessageText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnCopyReport(object sender, RoutedEventArgs e)
    {
        RefreshReport();

        try
        {
            Clipboard.SetText(ReportBox.Text);
            HintText.Text = "Report copied. Paste it into your reply.";
        }
        catch (COMException ex)
        {
            // Another program can hold the clipboard for a moment.
            AppLog.Error("Trial: clipboard was busy", ex);
            HintText.Text = "The clipboard was busy. Click the report text, press Ctrl+A then Ctrl+C instead.";
        }
    }

    // ---------------------------------------------------------------- jump, fullscreen, keys

    private void OnJumpNearEnd(object sender, RoutedEventArgs e)
    {
        if (!_runActive)
        {
            return;
        }

        if (_runEngine == TrialEngine.MediaElement)
        {
            if (Player.NaturalDuration.HasTimeSpan)
            {
                _restart.Cancel();
                TimeSpan target = Player.NaturalDuration.TimeSpan - TimeSpan.FromSeconds(3);
                Player.Position = target > TimeSpan.Zero ? target : TimeSpan.Zero;
            }
        }
        else
        {
            PostToPage(new { cmd = "seekEnd" });
        }
    }

    private void OnFullscreen(object sender, RoutedEventArgs e) => SetFullscreen(!_fullscreen);

    private void SetFullscreen(bool on)
    {
        if (on == _fullscreen)
        {
            return;
        }

        _fullscreen = on;

        if (on)
        {
            _savedState = WindowState;
            _savedStyle = WindowStyle;
            _savedResize = ResizeMode;
            _savedTopmost = Topmost;

            TopBar.Visibility = Visibility.Collapsed;
            BottomBar.Visibility = Visibility.Collapsed;
            ReportPanel.Visibility = Visibility.Collapsed;

            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
            Topmost = true;
        }
        else
        {
            Topmost = _savedTopmost;
            WindowState = WindowState.Normal;
            WindowStyle = _savedStyle;
            ResizeMode = _savedResize;
            WindowState = _savedState;

            TopBar.Visibility = Visibility.Visible;
            BottomBar.Visibility = Visibility.Visible;
            ReportPanel.Visibility = Visibility.Visible;
        }

        if (_runEngine == TrialEngine.WebView2 && _web is not null)
        {
            _web.Focus();
        }

        RefreshReport();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);

        string? key = e.Key switch
        {
            Key.F11 => "F11",
            Key.Escape => "Escape",
            Key.H when !ReportBox.IsKeyboardFocused => "h",
            _ => null,
        };

        if (key is not null)
        {
            HandleKey(key);
            e.Handled = true;
        }
    }

    /// <summary>Handles keys from WPF and, when WebView2 has the keyboard focus, keys relayed by the page.</summary>
    private void HandleKey(string key)
    {
        switch (key)
        {
            case "F11":
                SetFullscreen(!_fullscreen);
                break;

            case "Escape":
                SetFullscreen(false);
                break;

            case "h":
            case "H":
                _hudOn = !_hudOn;
                RefreshReport();
                break;
        }
    }

    // ---------------------------------------------------------------- shutdown

    private void OnClosed(object? sender, EventArgs e)
    {
        _fastTimer.Stop();
        _reportTimer.Stop();

        try
        {
            Player.Close();
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            AppLog.Error("Trial: error while releasing MediaElement", ex);
        }

        _web?.Dispose();
        _web = null;
    }
}
