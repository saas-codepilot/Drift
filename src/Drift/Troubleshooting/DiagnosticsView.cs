using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Drift.Audio;

namespace Drift.Troubleshooting;

/// <summary>
/// Settings > Diagnostics: live status of the audio, visualizer and display parts of Drift, individual checks with Pass / Warning / Failed results that say
/// what to do, a Refresh button and a report export. It reads state only (see <see cref="DiagnosticsCollector"/>), never changes a setting and never
/// restarts audio. The cheap live part refreshes every couple of seconds while the page is visible; everything else runs on Refresh.
/// </summary>
internal sealed class DiagnosticsView : UserControl
{
    private static readonly Brush PassBrush = Frozen(0x2E, 0x9E, 0x5B), WarnBrush = Frozen(0xD9, 0x8E, 0x04), FailBrush = Frozen(0xD6, 0x45, 0x45);

    private readonly AudioStudio _studio;
    private readonly VisualizerModes _modes;
    private readonly Func<DiagnosticsSnapshot> _collect;
    private readonly Func<IEnumerable<string>> _logLines;
    private readonly Func<DiagResult> _deepCheck;
    private readonly DispatcherTimer _live = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 8) };
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
    private readonly StackPanel _lines = new();
    private readonly StackPanel _checks = new();
    private readonly Button _refresh = new(), _deep = new(), _export = new(), _copy = new();
    private DiagnosticsSnapshot _snapshot = new();
    private List<DiagResult> _results = new();
    private DiagResult? _deepResult;
    private string _signature = "";
    private bool _firstShown, _busy;

    public DiagnosticsView(AudioStudio? studio = null, VisualizerModes? modes = null, Func<DiagnosticsSnapshot>? collect = null, Func<IEnumerable<string>>? logLines = null, Func<DiagResult>? deepCheck = null)
    {
        _studio = studio ?? AudioStudio.Shared;
        _modes = modes ?? VisualizerModes.Shared;
        _collect = collect ?? (() => DiagnosticsCollector.Collect(_studio, _modes));
        _logLines = logLines ?? (() => { try { return DiagnosticsCollector.ReadLogLines(AppLog.LogFilePath, DiagnosticsReport.MaxLogLines); } catch (Exception ex) { AppLog.Info("Could not read the log for the report: " + ex.Message); return Array.Empty<string>(); } });
        _deepCheck = deepCheck ?? (() => DeepChecks.ProcessLoopbackActivation());
        Content = Build();
        IsVisibleChanged += (_, _) => OnVisibility();
        Unloaded += (_, _) => _live.Stop();
        _live.Tick += (_, _) => LiveTick();
    }

    // ---- test hooks ----
    internal IReadOnlyList<DiagResult> Results => _results;
    internal IReadOnlyList<DiagLine> Lines => DiagnosticsEvaluator.LiveStatus(_snapshot);
    internal string SummaryText => _summary.Text;
    internal string MessageText => _message.Text;
    internal int CheckRows => _checks.Children.Count;
    internal int LineRows => _lines.Children.Count;
    internal Button RefreshButton => _refresh;
    internal Button DeepButton => _deep;
    internal Button ExportButton => _export;
    internal Button CopyButton => _copy;
    internal DispatcherTimer LiveTimer => _live;
    internal DiagnosticsSnapshot Snapshot => _snapshot;

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private UIElement Build()
    {
        var root = new StackPanel { Margin = new Thickness(0, 0, 14, 16) };
        var title = new TextBlock { Text = "Diagnostics & troubleshooting", Margin = new Thickness(0, 4, 0, 4) };
        title.SetResourceReference(StyleProperty, "SectionTitle");
        root.Children.Add(title);
        root.Children.Add(Muted("Shows what Drift's audio, visualizers and displays are doing right now and tests each part. Looking is free: nothing here changes your settings or restarts your audio."));
        root.Children.Add(_summary);

        var buttons = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        Setup(_refresh, "Refresh diagnostics", "Read everything again and re-run all checks", () => _ = RefreshAsync());
        Setup(_deep, "Test per-app capture", "Asks Windows to start and stop a per-application capture of Drift itself (nothing is recorded; your running capture is not touched)", RunDeep);
        Setup(_export, "Export report...", "Save a text report (no personal files, recordings or settings) to send when asking for help", () => Export());
        Setup(_copy, "Copy report", "Copy the same report to the clipboard", CopyReport);
        foreach (Button b in new[] { _refresh, _deep, _export, _copy }) buttons.Children.Add(b);
        root.Children.Add(buttons);
        _message.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        root.Children.Add(_message);

        root.Children.Add(Heading("Live status"));
        root.Children.Add(_lines);
        root.Children.Add(Heading("Checks"));
        root.Children.Add(_checks);
        root.Children.Add(Muted("The report contains versions, device names, these results and Drift's own recent log, with user and computer names, file paths and e-mail addresses removed. It never contains your files, videos, audio or settings."));
        return new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
    }

    private static void Setup(Button b, string text, string tip, Action click)
    {
        b.Content = text;
        b.ToolTip = tip;
        b.Padding = new Thickness(14, 4, 14, 4);
        b.Margin = new Thickness(0, 0, 8, 6);
        b.Click += (_, _) => click();
    }

    private TextBlock Heading(string text)
    {
        var t = new TextBlock { Text = text, Margin = new Thickness(0, 16, 0, 6) };
        t.SetResourceReference(StyleProperty, "SectionTitle");
        return t;
    }

    private TextBlock Muted(string text)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 4) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return t;
    }

    private static Brush BrushFor(DiagStatus s) => s switch { DiagStatus.Pass => PassBrush, DiagStatus.Warning => WarnBrush, DiagStatus.Failed => FailBrush, _ => Brushes.Gray };

    // ---- running ----

    private void OnVisibility()
    {
        if (IsVisible)
        {
            if (!_firstShown)
            {
                _firstShown = true;
                _ = RefreshAsync();
            }

            _live.Start();
        }
        else
        {
            _live.Stop();
        }
    }

    /// <summary>Reads everything again (off the UI thread) and re-runs all the checks. All the UI work goes through the dispatcher.</summary>
    internal async Task RefreshAsync()
    {
        if (_busy) return;
        _busy = true;
        _refresh.IsEnabled = false;
        DiagnosticsSnapshot snap = await Task.Run(() =>
        {
            try { return _collect(); }
            catch (Exception ex)
            {
                AppLog.Error("Diagnostics could not be collected", ex);
                return new DiagnosticsSnapshot { CollectionNotes = { "Diagnostics could not be collected: " + ex.GetType().Name + ": " + ex.Message } };
            }
        }).ConfigureAwait(false);
        await Dispatcher.InvokeAsync(() =>
        {
            try
            {
                Render(snap);
                _message.Text = $"Refreshed at {snap.Taken:HH:mm:ss}.";
            }
            finally
            {
                _busy = false;
                _refresh.IsEnabled = true;
            }
        });
    }

    private void LiveTick()
    {
        if (_busy || !IsVisible || !_firstShown) return;
        try
        {
            DiagnosticsCollector.UpdateLive(_snapshot, _studio, _modes);
            Render(_snapshot, onlyIfChanged: true);
        }
        catch (Exception ex)
        {
            AppLog.Error("The live diagnostics update failed", ex);
        }
    }

    private void RunDeep()
    {
        _deep.IsEnabled = false;
        _message.Text = "Testing per-app capture...";
        Task.Run(() => { try { return _deepCheck(); } catch (Exception ex) { return new DiagResult(DeepChecks.ProcessLoopbackId, "Per-app capture activation test", DiagStatus.Failed, "The test could not run: " + ex.Message, "Press Refresh and try again."); } })
            .ContinueWith(t => Dispatcher.BeginInvoke(new Action(() =>
            {
                _deepResult = t.Result;
                _deep.IsEnabled = true;
                _message.Text = "Per-app capture test finished.";
                Render(_snapshot);
            })), TaskScheduler.Default);
    }

    /// <summary>Shows a snapshot: the live lines, the checks (plus the deep test once it has run) and the summary.</summary>
    internal void Render(DiagnosticsSnapshot snap, bool onlyIfChanged = false)
    {
        _snapshot = snap;
        List<DiagLine> lines = DiagnosticsEvaluator.LiveStatus(snap);
        var results = DiagnosticsEvaluator.Tests(snap);
        if (_deepResult is not null) results.Add(_deepResult);
        string signature = string.Join("|", lines.Select(l => l.Label + l.Value + l.Status)) + "#" + string.Join("|", results.Select(r => r.Id + r.Status + r.Detail));
        if (onlyIfChanged && signature == _signature) return;
        _signature = signature;
        _results = results;

        _lines.Children.Clear();
        foreach (DiagLine l in lines) _lines.Children.Add(LineRow(l));
        _checks.Children.Clear();
        foreach (DiagResult r in results) _checks.Children.Add(CheckRow(r));

        DiagStatus worst = DiagnosticsEvaluator.Worst(results);
        _summary.Text = DiagnosticsEvaluator.Summary(results);
        _summary.Foreground = worst == DiagStatus.Pass ? PassBrush : BrushFor(worst);
    }

    private UIElement LineRow(DiagLine l)
    {
        var grid = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var label = new TextBlock { Text = l.Label };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var value = new TextBlock { Text = (l.Status == DiagStatus.Info ? "" : "● ") + l.Value, TextWrapping = TextWrapping.Wrap };
        if (l.Status != DiagStatus.Info) value.Foreground = BrushFor(l.Status);
        Grid.SetColumn(value, 1);
        grid.Children.Add(label);
        grid.Children.Add(value);
        return grid;
    }

    private UIElement CheckRow(DiagResult r)
    {
        var border = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 6) };
        border.SetResourceReference(Border.BorderBrushProperty, "Line");
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var badge = new TextBlock { Text = DiagnosticsEvaluator.Word(r.Status).ToUpperInvariant(), FontWeight = FontWeights.Bold, Foreground = BrushFor(r.Status), VerticalAlignment = VerticalAlignment.Top };
        System.Windows.Automation.AutomationProperties.SetName(badge, $"{r.Title}: {DiagnosticsEvaluator.Word(r.Status)}");
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = r.Title, FontWeight = FontWeights.SemiBold });
        text.Children.Add(new TextBlock { Text = r.Detail, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        if (r.Fix.Length > 0 && r.Status is DiagStatus.Warning or DiagStatus.Failed)
        {
            var fix = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
            fix.Inlines.Add(new System.Windows.Documents.Run("What to do: ") { FontWeight = FontWeights.SemiBold });
            fix.Inlines.Add(new System.Windows.Documents.Run(r.Fix));
            text.Children.Add(fix);
        }

        Grid.SetColumn(text, 1);
        grid.Children.Add(badge);
        grid.Children.Add(text);
        border.Child = grid;
        return border;
    }

    // ---- report ----

    /// <summary>The plain-text report for what is on screen (the same facts, cleaned of personal data).</summary>
    internal string BuildReport() => DiagnosticsReport.Build(_snapshot, _results.Count > 0 ? _results : DiagnosticsEvaluator.Tests(_snapshot), _logLines(), SettingsStore.FolderPath);

    /// <summary>Writes the report to a file and returns the path. Only the report text is written; nothing else is read or copied.</summary>
    internal string ExportTo(string path)
    {
        string full = Path.GetFullPath(path);
        string? dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(full, BuildReport(), new System.Text.UTF8Encoding(false));
        return full;
    }

    private void Export()
    {
        try
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Save the Drift diagnostic report",
                Filter = "Text file (*.txt)|*.txt",
                FileName = $"Drift-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.txt",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
            string saved = ExportTo(dialog.FileName);
            _message.Text = "Report saved to " + saved + ". You can open it in Notepad and read it before sharing.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException)
        {
            AppLog.Error("Saving the diagnostic report failed", ex);
            _message.Text = "The report could not be saved there (" + ex.Message + "). Choose another folder, such as the Desktop, or use \"Copy report\".";
        }
    }

    private void CopyReport()
    {
        try
        {
            Clipboard.SetText(BuildReport());
            _message.Text = "Report copied. Paste it into a message or a text file.";
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or InvalidOperationException)
        {
            AppLog.Error("Copying the diagnostic report failed", ex);
            _message.Text = "Windows would not let Drift use the clipboard right now. Try again, or use \"Export report...\".";
        }
    }
}
