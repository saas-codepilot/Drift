using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MacAerialScreenSaver.Widgets;

namespace MacAerialScreenSaver.MultiMonitor;

/// <summary>
/// The Monitors tab: the connected monitors drawn where Windows has them, how they are used, and what each one plays.
/// It edits the settings object of the settings window; the window saves it.
/// </summary>
internal sealed class MonitorsView : UserControl
{
    private readonly SaverSettings _settings;
    private readonly Func<IReadOnlyList<(string Id, string Title)>> _pool;
    private readonly Canvas _canvas = new() { Height = 220, ClipToBounds = true };
    private readonly StackPanel _details = new() { Margin = new Thickness(0, 12, 0, 0) };
    private readonly StackPanel _panoramaPanel = new() { Margin = new Thickness(0, 12, 0, 0) };
    private readonly StackPanel _disconnected = new() { Margin = new Thickness(0, 12, 0, 0) };
    private readonly ComboBox _mode = new() { Width = 360, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly CheckBox _shared = new() { Content = "Shared shuffle: monitors avoid showing the same video at the same time", Margin = new Thickness(0, 8, 0, 0) };
    private IReadOnlyList<MonitorInfo> _monitors = Array.Empty<MonitorInfo>();
    private string? _selected;
    private bool _loading;

    public MonitorsView(SaverSettings settings, Func<IReadOnlyList<(string Id, string Title)>> pool)
    {
        _settings = settings;
        _pool = pool;

        foreach (string m in new[] { MonitorModes.Main, MonitorModes.Independent, MonitorModes.Panorama })
            _mode.Items.Add(new ComboBoxItem { Content = MonitorModes.Label(m), Tag = m });
        _mode.SelectionChanged += (_, _) =>
        {
            if (_loading || _mode.SelectedItem is not ComboBoxItem item) return;
            _settings.MonitorMode = (string)item.Tag;
            _settings.AllMonitors = _settings.MonitorMode != MonitorModes.Main;
            Redraw();
        };
        _shared.Checked += (_, _) => { if (!_loading) _settings.SharedShuffle = true; };
        _shared.Unchecked += (_, _) => { if (!_loading) _settings.SharedShuffle = false; };

        var title = new TextBlock { Text = "Monitors", FontSize = 16, FontWeight = FontWeights.SemiBold };
        var intro = Muted("Choose how the connected monitors are used. The picture below shows them where Windows has them. Click a monitor to give it its own videos.");
        intro.Margin = new Thickness(0, 4, 0, 10);
        var layoutFrame = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Padding = new Thickness(8), Child = _canvas, Margin = new Thickness(0, 12, 0, 0) };
        layoutFrame.SetResourceReference(Border.BackgroundProperty, "CardGlassFill");
        layoutFrame.SetResourceReference(Border.BorderBrushProperty, "GlassRim");
        _canvas.SizeChanged += (_, _) => DrawLayout();
        var detect = new Button { Content = "Detect monitors again", Padding = new Thickness(14, 6, 14, 6), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
        detect.Click += (_, _) => Reload();

        var panel = new StackPanel { Margin = new Thickness(6, 2, 16, 14), MaxWidth = 820, HorizontalAlignment = HorizontalAlignment.Left };
        panel.Children.Add(title);
        panel.Children.Add(intro);
        panel.Children.Add(_mode);
        panel.Children.Add(_shared);
        panel.Children.Add(layoutFrame);
        panel.Children.Add(detect);
        panel.Children.Add(_details);
        panel.Children.Add(_panoramaPanel);
        panel.Children.Add(_disconnected);
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = panel };
        Loaded += (_, _) => Reload();
    }

    private static TextBlock Muted(string text)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return t;
    }

    /// <summary>Reads the monitors again (also after plugging one in while this window is open).</summary>
    public void Reload()
    {
        _monitors = MonitorHelper.GetMonitors();
        if (_selected is null || _monitors.All(m => !string.Equals(m.Key, _selected, StringComparison.OrdinalIgnoreCase)))
            _selected = (_monitors.FirstOrDefault(m => m.IsPrimary) ?? _monitors[0]).Key;
        Redraw();
    }

    /// <summary>Remembers what each connected monitor looks like, so it can be listed while it is unplugged. Call before saving.</summary>
    public void Commit()
    {
        foreach (MonitorInfo m in _monitors) MonitorProfiles.GetOrAdd(_settings, m.Key).LastSeen = m.DisplayName + ", " + m.Detail();
    }

    private void Redraw()
    {
        _loading = true;
        string mode = MonitorModes.Normalize(_settings.MonitorMode, _settings.AllMonitors);
        _mode.SelectedItem = _mode.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == mode);
        _shared.IsChecked = _settings.SharedShuffle;
        _shared.IsEnabled = mode != MonitorModes.Main;
        _loading = false;
        DrawLayout();
        DrawDetails(mode);
        DrawPanorama(mode);
        DrawDisconnected();
    }

    // ---- the picture of the layout ----

    private void DrawLayout()
    {
        _canvas.Children.Clear();
        if (_monitors.Count == 0 || _canvas.ActualWidth < 20) return;
        string mode = MonitorModes.Normalize(_settings.MonitorMode, _settings.AllMonitors);
        Rect all = PanoramaMath.Union(_monitors.Select(m => m.Bounds));
        double pad = 14, availW = _canvas.ActualWidth - 2 * pad, availH = _canvas.Height - 2 * pad;
        double scale = Math.Min(availW / all.Width, availH / all.Height);
        double offX = pad + (availW - all.Width * scale) / 2, offY = pad + (availH - all.Height * scale) / 2;
        MonitorPlan plan = MonitorPlan.Build(_monitors, _settings);
        HashSet<string> inPanorama = plan.Windows.Where(w => w.Kind == WindowKind.Panorama).SelectMany(w => w.MonitorKeys).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (MonitorInfo m in _monitors)
        {
            PlannedWindow? window = plan.Windows.FirstOrDefault(w => w.MonitorKeys.Contains(m.Key, StringComparer.OrdinalIgnoreCase));
            bool black = window is { Kind: WindowKind.Black };
            bool pano = inPanorama.Contains(m.Key);
            bool selected = string.Equals(m.Key, _selected, StringComparison.OrdinalIgnoreCase);
            var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            var name = new TextBlock { Text = (m.Index + 1) + "  " + m.DisplayName, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, FontSize = 12 };
            name.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            var info = new TextBlock { Text = m.Detail(), TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, FontSize = 10.5 };
            info.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            var state = new TextBlock { Text = pano ? "Panorama" : black ? "Black screen" : "Video", FontSize = 10.5, TextAlignment = TextAlignment.Center };
            state.SetResourceReference(TextBlock.ForegroundProperty, pano || !black ? "Accent" : "Muted");
            label.Children.Add(name);
            label.Children.Add(info);
            label.Children.Add(state);

            var tile = new Border
            {
                Width = Math.Max(30, m.Bounds.Width * scale),
                Height = Math.Max(20, m.Bounds.Height * scale),
                CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(selected ? 2.5 : 1),
                Padding = new Thickness(4),
                Cursor = System.Windows.Input.Cursors.Hand,
                Opacity = black ? 0.6 : 1,
                Child = label,
                ToolTip = m.DisplayName + "\n" + m.Detail() + $"\nPosition {m.Bounds.X:0}, {m.Bounds.Y:0}",
            };
            tile.SetResourceReference(Border.BorderBrushProperty, selected ? "Accent" : "GlassRim");
            tile.SetResourceReference(Border.BackgroundProperty, pano ? "GlassFill" : "CardGlassFill");
            string key = m.Key;
            tile.MouseLeftButtonUp += (_, _) =>
            {
                _selected = key;
                Redraw();
            };
            System.Windows.Automation.AutomationProperties.SetName(tile, m.DisplayName + ", " + m.Detail());
            Canvas.SetLeft(tile, offX + (m.Bounds.X - all.X) * scale);
            Canvas.SetTop(tile, offY + (m.Bounds.Y - all.Y) * scale);
            _canvas.Children.Add(tile);
        }
    }

    // ---- the chosen monitor ----

    private void DrawDetails(string mode)
    {
        _details.Children.Clear();
        MonitorInfo? m = _monitors.FirstOrDefault(x => string.Equals(x.Key, _selected, StringComparison.OrdinalIgnoreCase));
        if (m is null) return;
        MonitorProfile profile = MonitorProfiles.GetOrAdd(_settings, m.Key);

        var head = new TextBlock { Text = m.DisplayName + (m.IsPrimary ? "  (main)" : ""), FontSize = 15, FontWeight = FontWeights.SemiBold };
        _details.Children.Add(head);
        _details.Children.Add(Muted($"{m.Detail()} - {m.DeviceName.TrimStart('\\', '.')} - position {m.Bounds.X:0}, {m.Bounds.Y:0}" + (m.IsPortrait ? " - portrait" : "")));

        string layoutName = "";
        try
        {
            layoutName = WidgetStore.Load().LayoutFor(m.Key).Name;
        }
        catch (Exception ex)
        {
            AppLog.Error("Monitors tab: could not read the widget layouts", ex);
        }

        _details.Children.Add(Muted("Widgets: " + (layoutName.Length > 0 ? $"layout '{layoutName}'. " : "") + "Choose which widget layout this monitor shows on the Widgets tab."));

        if (mode == MonitorModes.Main && !m.IsPrimary)
        {
            var off = Muted("In \"main monitor only\" mode this monitor stays black. Switch to \"Every monitor plays its own videos\" to give it video.");
            off.Margin = new Thickness(0, 8, 0, 0);
            _details.Children.Add(off);
            return;
        }

        var play = new ComboBox { Width = 300, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
        play.Items.Add(new ComboBoxItem { Content = "Play video", Tag = MonitorProfile.Video });
        play.Items.Add(new ComboBoxItem { Content = "Black screen (widgets only)", Tag = MonitorProfile.Off });
        play.SelectedIndex = profile.Mode == MonitorProfile.Off ? 1 : 0;
        play.SelectionChanged += (_, _) =>
        {
            if (play.SelectedItem is ComboBoxItem item)
            {
                profile.Mode = (string)item.Tag;
                DrawLayout();
            }
        };
        _details.Children.Add(play);
        if (mode == MonitorModes.Panorama)
        {
            var include = new CheckBox { Content = "Include in the panorama", Margin = new Thickness(0, 8, 0, 0), IsChecked = _settings.PanoramaMonitors.Contains(m.Key, StringComparer.OrdinalIgnoreCase) };
            include.Click += (_, _) =>
            {
                _settings.PanoramaMonitors.RemoveAll(k => string.Equals(k, m.Key, StringComparison.OrdinalIgnoreCase));
                if (include.IsChecked == true) _settings.PanoramaMonitors.Add(m.Key);
                Redraw();
            };
            _details.Children.Add(include);
        }

        _details.Children.Add(VideoChooser(m.Key, "Videos for this monitor"));
    }

    /// <summary>"All videos" or a ticked subset of the playlist, stored in the profile of <paramref name="profileKey"/>.</summary>
    private UIElement VideoChooser(string profileKey, string heading)
    {
        MonitorProfile profile = MonitorProfiles.GetOrAdd(_settings, profileKey);
        var box = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        box.Children.Add(new TextBlock { Text = heading, FontWeight = FontWeights.SemiBold });
        IReadOnlyList<(string Id, string Title)> pool = _pool();
        var all = new RadioButton { Content = "All videos in the playlist", GroupName = "vids-" + profileKey, IsChecked = profile.VideoIds.Count == 0, Margin = new Thickness(0, 4, 0, 0) };
        var some = new RadioButton { Content = "Only these videos:", GroupName = "vids-" + profileKey, IsChecked = profile.VideoIds.Count > 0, Margin = new Thickness(0, 2, 0, 0) };
        var list = new StackPanel { Margin = new Thickness(22, 2, 0, 0) };
        var scroll = new ScrollViewer { MaxHeight = 150, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list, HorizontalAlignment = HorizontalAlignment.Left };

        void Sync()
        {
            list.Children.Clear();
            scroll.Visibility = some.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            if (some.IsChecked != true) return;
            if (pool.Count == 0) list.Children.Add(Muted("The playlist is empty. Add videos on the Discover or My Library tab first."));
            foreach ((string id, string title) in pool)
            {
                var cb = new CheckBox { Content = title, IsChecked = profile.VideoIds.Contains(id, StringComparer.OrdinalIgnoreCase), Margin = new Thickness(0, 1, 0, 1) };
                string captured = id;
                cb.Click += (_, _) =>
                {
                    profile.VideoIds.RemoveAll(v => string.Equals(v, captured, StringComparison.OrdinalIgnoreCase));
                    if (cb.IsChecked == true) profile.VideoIds.Add(captured);
                };
                list.Children.Add(cb);
            }

            list.Children.Add(Muted("Nothing ticked plays all videos."));
        }

        all.Checked += (_, _) =>
        {
            profile.VideoIds.Clear();
            Sync();
        };
        some.Checked += (_, _) => Sync();
        box.Children.Add(all);
        box.Children.Add(some);
        box.Children.Add(scroll);
        Sync();
        return box;
    }

    // ---- panorama ----

    private void DrawPanorama(string mode)
    {
        _panoramaPanel.Children.Clear();
        if (mode != MonitorModes.Panorama) return;
        var head = new TextBlock { Text = "Panorama", FontSize = 15, FontWeight = FontWeights.SemiBold };
        _panoramaPanel.Children.Add(head);
        List<MonitorInfo> chosen = _monitors.Where(m => _settings.PanoramaMonitors.Contains(m.Key, StringComparer.OrdinalIgnoreCase)).ToList();
        _panoramaPanel.Children.Add(Muted(chosen.Count < 2
            ? "Click a monitor above and tick \"Include in the panorama\" for at least two monitors. Until then each monitor plays on its own."
            : $"{chosen.Count} monitors share one video: " + string.Join(", ", chosen.Select(m => m.DisplayName))));
        foreach (string note in PanoramaMath.Limits(chosen))
        {
            var t = Muted("- " + note);
            t.Margin = new Thickness(0, 3, 0, 0);
            _panoramaPanel.Children.Add(t);
        }

        _panoramaPanel.Children.Add(VideoChooser(MonitorProfiles.PanoramaKey, "Videos for the panorama"));
        var fit = Muted("How the picture fills the span (crop or show everything) follows Playback > Video display.");
        fit.Margin = new Thickness(0, 8, 0, 0);
        _panoramaPanel.Children.Add(fit);
    }

    // ---- monitors that are not connected ----

    private void DrawDisconnected()
    {
        _disconnected.Children.Clear();
        List<KeyValuePair<string, MonitorProfile>> gone = _settings.Monitors
            .Where(kv => kv.Key != MonitorProfiles.PanoramaKey && _monitors.All(m => !string.Equals(m.Key, kv.Key, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        if (gone.Count == 0) return;
        _disconnected.Children.Add(new TextBlock { Text = "Not connected right now", FontSize = 15, FontWeight = FontWeights.SemiBold });
        _disconnected.Children.Add(Muted("Their settings are kept and come back when the monitor is connected again."));
        foreach (KeyValuePair<string, MonitorProfile> kv in gone)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            row.Children.Add(new TextBlock { Text = kv.Key + (kv.Value.LastSeen.Length > 0 ? " (" + kv.Value.LastSeen + ")" : ""), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
            var forget = new Button { Content = "Forget", Padding = new Thickness(10, 2, 10, 2), ToolTip = "Delete this monitor's saved settings" };
            string key = kv.Key;
            forget.Click += (_, _) =>
            {
                _settings.Monitors.Remove(key);
                _settings.PanoramaMonitors.RemoveAll(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
                DrawDisconnected();
            };
            row.Children.Add(forget);
            _disconnected.Children.Add(row);
        }
    }
}
