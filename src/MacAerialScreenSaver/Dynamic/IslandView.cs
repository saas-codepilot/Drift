using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using MacAerialScreenSaver.Widgets;

namespace MacAerialScreenSaver.Dynamic;

/// <summary>Placeholder content for previews when no media source is running. It is always labelled as a sample; it is never shown in the screen saver.</summary>
internal static class IslandSample
{
    public static MediaSessionInfo Create(DateTime utcNow) => new("sample", "Sample", "Midnight Drive", "Sample Artist", "Sample Album", MediaStatus.Playing,
        TimeSpan.FromSeconds(72), TimeSpan.FromSeconds(225), utcNow, new SessionCaps(true, true, true, true, true), null, true);
}

/// <summary>
/// The Dynamic Island itself: a compact pill and an expanded player drawn from a session. It is used both in the screen saver window
/// and in the Dynamic Studio preview. Buttons the session does not support are disabled with a tooltip that says why.
/// The whole thing is marked KeepAlive, so clicking it never ends the screen saver.
/// </summary>
internal sealed class IslandView : Border
{
    private const string ButtonTemplate = """
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Button">
          <Border x:Name="b" Background="{TemplateBinding Background}" CornerRadius="16" Padding="{TemplateBinding Padding}">
            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="b" Property="Background" Value="#33808080"/></Trigger>
            <Trigger Property="IsEnabled" Value="False"><Setter TargetName="b" Property="Opacity" Value="0.3"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """;

    private static ControlTemplate? s_template;

    private readonly IslandSettings _settings;
    private readonly Func<MediaCommand, TimeSpan, Task> _send;
    private readonly Action<string> _choose;
    private bool _expanded;
    private bool _sample;
    private MediaSessionInfo? _session;
    private IReadOnlyList<MediaSessionInfo> _sessions = Array.Empty<MediaSessionInfo>();
    private Brush _fg = Brushes.White, _fgDim = Brushes.Gray;
    private TextBlock _title = new(), _artist = new(), _source = new(), _elapsed = new(), _remaining = new();
    private Image _art = new();
    private Border _artHolder = new();
    private Grid _bar = new();
    private Border _fill = new();
    private StackPanel _chips = new();
    private double? _dragFraction;
    private string _artKey = "";
    private Border _scrim = new();
    private TextBlock _artGlyph = new();

    public IslandView(IslandSettings settings, Func<MediaCommand, TimeSpan, Task> send, Action<string> choose)
    {
        _settings = settings;
        _send = send;
        _choose = choose;
        InputRules.SetKeepAlive(this, true);
        Rebuild();
    }

    /// <summary>Raised for any click on the Island, so the host can restart the auto-hide timer.</summary>
    public event Action? Interacted;

    public event Action? HideRequested;

    public event Action<bool>? ExpandedChanged;

    public Button PlayPauseButton { get; private set; } = new();
    public Button PreviousButton { get; private set; } = new();
    public Button NextButton { get; private set; } = new();
    public Grid SeekBar => _bar;
    public IReadOnlyList<Button> SourceChips => _chips.Children.OfType<Button>().ToList();

    public bool Expanded
    {
        get => _expanded;
        set
        {
            if (_expanded == value) return;
            _expanded = value;
            Rebuild();
            ExpandedChanged?.Invoke(value);
        }
    }

    public string TitleText => _title.Text;

    /// <summary>The artwork picture shown, or null when the source gave none (then a plain placeholder is drawn).</summary>
    internal ImageSource? ArtSource => _art.Source;

    internal bool PlaceholderShown => _artGlyph.Visibility == Visibility.Visible;
    public bool SeekEnabled => IslandControls.For(_session).Seek;

    /// <summary>Re-applies the settings (look, scale, shown parts) after they changed.</summary>
    public void Restyle() => Rebuild();

    private static ControlTemplate Template() => s_template ??= (ControlTemplate)XamlReader.Parse(ButtonTemplate);

    private Button Glyph(string glyph, double size, string tip, Action onClick)
    {
        var b = new Button
        {
            Content = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = size, Foreground = _fg },
            Template = Template(),
            Background = Brushes.Transparent,
            Padding = new Thickness(9),
            Cursor = Cursors.Hand,
            Focusable = false,
            ToolTip = tip,
            Tag = tip,
        };
        b.Click += (_, _) =>
        {
            Interacted?.Invoke();
            onClick();
        };
        return b;
    }

    private void Rebuild()
    {
        IslandPreset preset = IslandPresets.Find(_settings.Preset);
        ResolvedIslandStyle style = IslandStyleResolver.Resolve(_settings);
        bool light = style.Fg == Color.FromRgb(0x10, 0x12, 0x16);
        _fg = new SolidColorBrush(style.Fg);
        _fgDim = new SolidColorBrush(style.FgDim);

        (Point p0, Point p1) = IslandStyleResolver.Points(style.Angle);
        Background = new LinearGradientBrush(Color.FromArgb(style.Alpha, style.Start.R, style.Start.G, style.Start.B), Color.FromArgb(style.Alpha, style.End.R, style.End.G, style.End.B), 0) { StartPoint = p0, EndPoint = p1 };
        BorderBrush = new SolidColorBrush(style.BorderColor);
        BorderThickness = style.Border ? new Thickness(1) : new Thickness(0);
        CornerRadius = new CornerRadius(_expanded && preset.Layout != IslandPreset.Bar ? Math.Min(_settings.CornerRadius, 30) : _settings.CornerRadius);
        Effect = style.Shadow ? new DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.45, Color = Colors.Black } : null;
        LayoutTransform = new ScaleTransform(_settings.Scale, _settings.Scale);
        _scrim = new Border { CornerRadius = CornerRadius, Background = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * style.ScrimAlpha), style.Scrim.R, style.Scrim.G, style.Scrim.B)), IsHitTestVisible = false };

        _title = new TextBlock { Foreground = _fg, FontWeight = FontWeights.SemiBold, FontSize = _expanded ? 16 : 13, TextTrimming = TextTrimming.CharacterEllipsis };
        _artist = new TextBlock { Foreground = _fgDim, FontSize = _expanded ? 13 : 11, TextTrimming = TextTrimming.CharacterEllipsis };
        _source = new TextBlock { Foreground = _fgDim, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
        _elapsed = new TextBlock { Foreground = _fgDim, FontSize = 11 };
        _remaining = new TextBlock { Foreground = _fgDim, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Right };
        _art = new Image { Stretch = Stretch.UniformToFill };
        _artKey = "";

        PreviousButton = Glyph("", 15, "Previous", () => _ = _send(MediaCommand.Previous, TimeSpan.Zero));
        PlayPauseButton = Glyph("", 18, "Play / Pause", () => _ = _send(MediaCommand.PlayPause, TimeSpan.Zero));
        NextButton = Glyph("", 15, "Next", () => _ = _send(MediaCommand.Next, TimeSpan.Zero));

        double artSize = !_expanded ? (preset.Layout == IslandPreset.Card ? 44 : 34) : preset.Layout == IslandPreset.Card ? 104 : preset.Layout == IslandPreset.Bar ? 60 : 76;
        _artGlyph = new TextBlock { Text = "\uE8D6", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = artSize / 2.5, Foreground = _fgDim, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _artHolder = new Border
        {
            Width = artSize, Height = artSize, CornerRadius = new CornerRadius(Math.Max(6, artSize / 5)), ClipToBounds = true,
            Background = new SolidColorBrush(light ? Color.FromRgb(0xDD, 0xE0, 0xE8) : Color.FromRgb(0x2A, 0x2D, 0x38)),
            Child = new Grid { Children = { new TextBlock { Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = artSize / 2.5, Foreground = _fgDim, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, _art } },
            Visibility = _settings.ShowArtwork ? Visibility.Visible : Visibility.Collapsed,
        };

        UIElement content = _expanded ? BuildExpanded(preset) : BuildCompact(preset);
        Child = new Grid { Children = { _scrim, content } };
        if (_sessions.Count > 0 || _sample) Update(_sessions, _session, DateTime.UtcNow, _sample);
    }

    private UIElement BuildCompact(IslandPreset preset)
    {
        double width = preset.Layout == IslandPreset.Bar ? 380 : preset.Layout == IslandPreset.Card ? 300 : 270;
        var grid = new Grid { Width = width, Margin = new Thickness(10, 8, 8, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _artHolder.Margin = new Thickness(0, 0, 10, 0);
        Grid.SetColumn(_artHolder, 0);
        grid.Children.Add(_artHolder);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _title } };
        if (_settings.ShowSource || preset.Layout != IslandPreset.Pill) text.Children.Add(_artist);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        Grid.SetColumn(PlayPauseButton, 2);
        grid.Children.Add(PlayPauseButton);
        Grid.SetColumn(NextButton, 3);
        grid.Children.Add(NextButton);

        if (_settings.ShowProgress && preset.Layout == IslandPreset.Bar)
        {
            var outer = new StackPanel();
            outer.Children.Add(grid);
            _bar = MakeBar();
            _bar.Margin = new Thickness(14, 0, 14, 8);
            outer.Children.Add(_bar);
            return outer;
        }

        _bar = MakeBar();
        return grid;
    }

    private UIElement BuildExpanded(IslandPreset preset)
    {
        var root = new StackPanel { Width = preset.Layout == IslandPreset.Card ? 340 : 360, Margin = new Thickness(14) };

        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _artHolder.Margin = new Thickness(0, 0, 14, 0);
        Grid.SetColumn(_artHolder, 0);
        top.Children.Add(_artHolder);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(_title);
        text.Children.Add(_artist);
        if (_settings.ShowSource) text.Children.Add(_source);
        Grid.SetColumn(text, 1);
        top.Children.Add(text);

        var corner = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        corner.Children.Add(Glyph("", 11, "Collapse", () => Expanded = false));
        corner.Children.Add(Glyph("", 11, "Hide the Island", () => HideRequested?.Invoke()));
        Grid.SetColumn(corner, 2);
        top.Children.Add(corner);
        root.Children.Add(top);

        _chips = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        root.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _chips, Focusable = false });

        if (_settings.ShowProgress)
        {
            _bar = MakeBar();
            _bar.Margin = new Thickness(0, 12, 0, 2);
            root.Children.Add(_bar);
            var times = new Grid();
            times.Children.Add(_elapsed);
            times.Children.Add(_remaining);
            root.Children.Add(times);
        }
        else
        {
            _bar = MakeBar();
        }

        var transport = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
        transport.Children.Add(PreviousButton);
        transport.Children.Add(PlayPauseButton);
        transport.Children.Add(NextButton);
        root.Children.Add(transport);
        return root;
    }

    private Grid MakeBar()
    {
        var bar = new Grid { Height = 18, Background = Brushes.Transparent, Cursor = Cursors.Hand };
        var track = new Border { Height = 4, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center, Background = new SolidColorBrush(Color.FromArgb(0x44, 0x80, 0x80, 0x80)) };
        _fill = new Border { Height = 4, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Width = 0, Background = _fg };
        bar.Children.Add(track);
        bar.Children.Add(_fill);

        bar.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (!SeekEnabled) return;
            bar.CaptureMouse();
            _dragFraction = FractionAt(bar, e);
            ShowFraction(_dragFraction.Value);
        };
        bar.MouseMove += (_, e) =>
        {
            if (_dragFraction is null) return;
            _dragFraction = FractionAt(bar, e);
            ShowFraction(_dragFraction.Value);
        };
        bar.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (_dragFraction is null) return;
            double f = FractionAt(bar, e);
            _dragFraction = null;
            bar.ReleaseMouseCapture();
            Interacted?.Invoke();
            if (_session is { } s) _ = _send(MediaCommand.Seek, SeekMath.Target(f, s.Duration));
        };
        return bar;
    }

    private static double FractionAt(FrameworkElement bar, MouseEventArgs e) => bar.ActualWidth <= 0 ? 0 : Math.Clamp(e.GetPosition(bar).X / bar.ActualWidth, 0, 1);

    private void ShowFraction(double f) => _fill.Width = Math.Max(0, _bar.ActualWidth * f);

    /// <summary>Shows a session (null = nothing playing). Called about four times a second; progress moves between Windows' updates.</summary>
    public void Update(IReadOnlyList<MediaSessionInfo> sessions, MediaSessionInfo? selected, DateTime utcNow, bool sample, string? note = null)
    {
        bool idsChanged = !_sessions.Select(s => s.Id).SequenceEqual(sessions.Select(s => s.Id));
        _sessions = sessions;
        _session = selected;
        _sample = sample;
        MediaSessionInfo? s = selected;

        _title.Text = s is null ? "Nothing playing" : s.Display;
        _artist.Text = s is null ? "Start music or a video in an app that supports media controls" : s.Artist.Length > 0 ? s.Artist : s.Album;
        _source.Text = s is null ? "" : note is not null ? note : (sample ? "SAMPLE - not a real source" : s.Source) + (s.Status == MediaStatus.Playing ? " · Playing" : s.Status == MediaStatus.Paused ? " · Paused" : " · Stopped");
        if (s is not null && note is not null && !_expanded) _artist.Text = note; // the compact pill has no source line

        IslandControls c = IslandControls.For(s);
        Apply(PlayPauseButton, c.PlayPause, IslandControls.WhyOff(s, "Play / Pause"));
        Apply(PreviousButton, c.Previous, IslandControls.WhyOff(s, "Previous"));
        Apply(NextButton, c.Next, IslandControls.WhyOff(s, "Next"));
        ((TextBlock)PlayPauseButton.Content).Text = s?.Status == MediaStatus.Playing ? "" : "";
        _bar.IsEnabled = true;
        _bar.Opacity = c.Seek ? 1 : 0.45;
        _bar.ToolTip = c.Seek ? "Click or drag to seek" : s is null ? null : $"{s.Source} does not support seeking here";

        if (_dragFraction is null)
        {
            ShowFraction(s?.FractionNow(utcNow) ?? 0);
            _elapsed.Text = s is null ? "" : MediaProgress.Format(s.PositionNow(utcNow));
            _remaining.Text = s is null ? "" : s.HasDuration ? MediaProgress.Format(s.Duration) : "live";
        }

        // Artwork is decoded once per picture (the service hands out the same array while the track stays), and cached by that array.
        string key = s is null ? "" : s.Id + "\u001f" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(s.Art ?? Array.Empty<byte>());
        if (key != _artKey)
        {
            _artKey = key;
            _art.Source = Decode(s?.Art);
            _artGlyph.Visibility = _art.Source is null ? Visibility.Visible : Visibility.Collapsed; // the placeholder shows only when there is no artwork
        }

        if (idsChanged || _chips.Children.Count != (_sessions.Count > 1 ? _sessions.Count : 0)) RebuildChips();
        else MarkChips();
    }

    private static void Apply(Button b, bool enabled, string whyOff)
    {
        b.IsEnabled = enabled;
        if (!enabled) b.ToolTip = whyOff;
        else b.ToolTip = b.Tag as string;
    }

    private void RebuildChips()
    {
        _chips.Children.Clear();
        if (_sessions.Count < 2 || !_settings.ShowSource) return;
        foreach (MediaSessionInfo s in _sessions)
        {
            string id = s.Id;
            var chip = new Button
            {
                Content = new TextBlock { Text = s.Source, FontSize = 11, Foreground = _fg },
                Template = Template(),
                Background = Brushes.Transparent,
                Padding = new Thickness(10, 3, 10, 3),
                Margin = new Thickness(0, 0, 6, 0),
                Tag = id,
                Cursor = Cursors.Hand,
                Focusable = false,
                ToolTip = (s.Title.Length > 0 ? s.Title : "No title") + " · " + MediaProgress.StatusText(s.Status),
            };
            chip.Click += (_, _) =>
            {
                Interacted?.Invoke();
                _choose(id);
            };
            _chips.Children.Add(chip);
        }

        MarkChips();
    }

    private void MarkChips()
    {
        foreach (Button chip in _chips.Children.OfType<Button>())
        {
            bool on = _session is not null && string.Equals(chip.Tag as string, _session.Id, StringComparison.OrdinalIgnoreCase);
            chip.Background = on ? new SolidColorBrush(Color.FromArgb(0x55, 0x80, 0x80, 0x80)) : Brushes.Transparent;
            ((TextBlock)chip.Content).FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<byte[], BitmapSource?> DecodeCache = new();

    private static BitmapSource? Decode(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0) return null;
        if (DecodeCache.TryGetValue(bytes, out BitmapSource? cached)) return cached;
        BitmapSource? made = DecodeNow(bytes);
        DecodeCache.AddOrUpdate(bytes, made);
        return made;
    }

    private static BitmapSource? DecodeNow(byte[] bytes)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 220;
            image.StreamSource = new System.IO.MemoryStream(bytes);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or System.IO.IOException or System.IO.FileFormatException)
        {
            return null; // unreadable artwork: the plain tile stays
        }
    }
}
