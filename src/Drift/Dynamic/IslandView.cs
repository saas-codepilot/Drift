using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Drift.Widgets;

namespace Drift.Dynamic;

/// <summary>Placeholder content for previews when no media source is running. It is always labelled as a sample; it is never shown in the screen saver.</summary>
internal static class IslandSample
{
    public static MediaSessionInfo Create(DateTime utcNow) => new("sample", "Sample", "Midnight Drive", "Sample Artist", "Sample Album", MediaStatus.Playing,
        TimeSpan.FromSeconds(72), TimeSpan.FromSeconds(225), utcNow, new SessionCaps(true, true, true, true, true), null, true, 0.6);
}

/// <summary>
/// The Dynamic Island itself: a compact pill and an expanded player drawn from a session. It is used both in the screen saver window
/// and in the Dynamic Studio preview. Buttons the session does not support are disabled with a tooltip that says why.
/// The whole thing is marked KeepAlive, so clicking it never ends the screen saver.
/// </summary>
internal sealed partial class IslandView : Border
{
    // Round buttons: a hover glow and a small press-in, no square Windows chrome. The same template makes the pill-shaped chips.
    private const string ButtonTemplate = """
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Button">
          <Grid x:Name="root" RenderTransformOrigin="0.5,0.5">
            <Border Background="{TemplateBinding Background}" CornerRadius="100"/>
            <Border x:Name="glow" Background="#808080" CornerRadius="100" Opacity="0" IsHitTestVisible="False"/>
            <ContentPresenter Margin="{TemplateBinding Padding}" HorizontalAlignment="Center" VerticalAlignment="Center"/>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="glow" Property="Opacity" Value="0.3"/></Trigger>
            <Trigger Property="IsPressed" Value="True">
              <Setter TargetName="root" Property="RenderTransform"><Setter.Value><ScaleTransform ScaleX="0.9" ScaleY="0.9"/></Setter.Value></Setter>
            </Trigger>
            <Trigger Property="IsEnabled" Value="False"><Setter TargetName="root" Property="Opacity" Value="0.3"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """;

    private static ControlTemplate? s_template;

    private readonly IslandSettings _settings;

    internal IslandSettings Settings => _settings;
    private readonly Func<MediaCommand, TimeSpan, Task> _send;
    private readonly Action<string> _choose;
    private bool _expanded;
    private bool _sample;
    private bool _animateNext;
    private MediaSessionInfo? _session;
    private IReadOnlyList<MediaSessionInfo> _sessions = Array.Empty<MediaSessionInfo>();
    private Brush _fg = Brushes.White, _fgDim = Brushes.Gray;
    private Color _onFg = Colors.Black;
    private TextBlock _title = new(), _artist = new(), _source = new(), _elapsed = new(), _remaining = new();
    private Image _art = new();
    private Border _artHolder = new();
    private IslandSlider _bar = new(Brushes.White);
    private IslandSlider _volume = new(Brushes.White);
    private StackPanel _chips = new();
    private ScrollViewer _chipScroll = new();
    private string _artKey = "";
    private Border _scrim = new();
    private TextBlock _artGlyph = new();
    private Ellipse _dot = new();
    private Panel _equalizer = new StackPanel();
    private readonly List<(ScaleTransform Scale, double Seconds)> _eqBars = new();
    private bool _eqOn;
    private LyricsPanel? _lyrics;
    private ArtworkTheme? _theme;
    private ResolvedIslandStyle? _style;
    private LinearGradientBrush? _bg;

    public IslandView(IslandSettings settings, Func<MediaCommand, TimeSpan, Task> send, Action<string> choose)
    {
        _settings = settings;
        _send = send;
        _choose = choose;
        InputRules.SetKeepAlive(this, true);
        System.Windows.Documents.TextElement.SetFontFamily(this, new FontFamily("Segoe UI Variable Display, Segoe UI"));
        Rebuild();
        // The Favourites icon follows Theme & Appearance live: it restyles as soon as the settings change, and stops listening when the Island goes away.
        Loaded += (_, _) =>
        {
            Appearance.AppearanceService.Shared.Changed += OnAppearanceChanged;
            FollowStudio();
        };
        Unloaded += (_, _) =>
        {
            Appearance.AppearanceService.Shared.Changed -= OnAppearanceChanged;
            UnfollowStudio();
        };
    }

    /// <summary>The Favourites icon look. Defaults to the shared Theme &amp; Appearance setting; tests give a view its own.</summary>
    internal Appearance.HeartSettings? HeartOverride { get; set; }

    private Appearance.HeartSettings Heart => HeartOverride ?? Appearance.AppearanceService.Shared.Heart;

    private void OnAppearanceChanged() => Dispatcher.BeginInvoke(new Action(() => UpdateFavourite(_session)));

    /// <summary>Raised for any click on the Island, so the host can restart the auto-hide timer.</summary>
    public event Action? Interacted;

    public event Action? HideRequested;

    public event Action<bool>? ExpandedChanged;

    /// <summary>Raised when the user changed a setting from the Island itself (the lyrics switch), so the host can save it.</summary>
    public event Action? SettingsEdited;

    public Button PlayPauseButton { get; private set; } = new();
    public Button PreviousButton { get; private set; } = new();
    public Button NextButton { get; private set; } = new();

    /// <summary>The heart that saves the playing song to Favourites.</summary>
    public Button FavouriteButton { get; private set; } = new();

    /// <summary>Shown only while the browser helper reports a YouTube ad.</summary>
    public Button AdSkipButton { get; private set; } = new();

    /// <summary>Is this song already a favourite?</summary>
    public Func<MediaSessionInfo, bool>? FavouriteState { get; set; }

    /// <summary>Saves the song, or removes it again; returns whether it is now a favourite.</summary>
    public Func<MediaSessionInfo, bool>? FavouriteToggle { get; set; }

    /// <summary>What happened to the saved song (looking for a copy, downloaded, none found...), shown in the heart's tooltip.</summary>
    public Func<MediaSessionInfo, string>? FavouriteNote { get; set; }

    /// <summary>The ad the browser helper reports right now, if any.</summary>
    public Func<DateTime, AdInfo?>? AdSource { get; set; }

    /// <summary>The Skip ad button was pressed.</summary>
    public Action? AdSkip { get; set; }

    private string? _edgeKey;
    private Border _adBanner = new();
    private TextBlock _adText = new();
    private AdInfo? _ad;
    private Audio.VisualizerControl? _miniViz;
    private Brush? _lyricBrush;
    private string _lyricBrushKey = "";
    public IslandSlider SeekBar => _bar;
    public IslandSlider VolumeBar => _volume;
    public Button BackButton { get; private set; } = new();
    public Button ForwardButton { get; private set; } = new();
    public Button CollapseButton { get; private set; } = new();
    public Button HideButton { get; private set; } = new();
    public Button LyricsButton { get; private set; } = new();

    /// <summary>The Edge visualizer ON/OFF switch in the expanded Island.</summary>
    public Button EdgeButton { get; private set; } = new();

    /// <summary>Opens the equalizer inside the expanded Island; its label always shows whether the equalizer is ON or OFF.</summary>
    public Button EqButton { get; private set; } = new();

    /// <summary>Opens the visualizer presets inside the expanded Island.</summary>
    public Button PresetsButton { get; private set; } = new();

    private bool _eqOpen, _presetsOpen;
    private string? _eqKey;
    private IslandEqPanel? _eqPanel;
    private IslandPresetPanel? _presetPanel;
    private Audio.AudioStudio? _studioOverride;

    /// <summary>The Audio Studio whose equalizer and visualizer presets the Island shows (the shared one unless a test supplies its own).</summary>
    internal Audio.AudioStudio Studio
    {
        get => _studioOverride ?? Audio.AudioStudio.Shared;
        set
        {
            bool following = _following;
            UnfollowStudio();
            _studioOverride = value;
            _eqKey = null;
            RefreshEq();
            if (following) FollowStudio();
        }
    }

    private bool _following;

    /// <summary>Keeps the EQ ON/OFF label right when Audio Studio (or anything else) changes the equalizer. Called when the Island is shown.</summary>
    internal void FollowStudio()
    {
        if (_following) return;
        _following = true;
        Studio.EqEdited += OnEqEdited;
        RefreshEq();
    }

    internal void UnfollowStudio()
    {
        if (!_following) return;
        _following = false;
        Studio.EqEdited -= OnEqEdited;
    }

    private void OnEqEdited(object? origin) => Dispatcher.BeginInvoke(new Action(RefreshEq));

    internal IslandEqPanel? EqPanel => _eqPanel;
    internal IslandPresetPanel? PresetPanel => _presetPanel;
    internal bool EqOpen => _eqOpen;
    internal bool PresetsOpen => _presetsOpen;

    /// <summary>Is the edge visualizer on right now? (Read from the one saved setting the mode manager uses.)</summary>
    public Func<bool>? EdgeState { get; set; }

    /// <summary>Switches the edge visualizer on or off. The host points this at the existing mode manager; the Island has no edge code of its own.</summary>
    public Action<bool>? EdgeSet { get; set; }

    /// <summary>The lyrics area (expanded view with lyrics switched on), or null.</summary>
    internal LyricsPanel? Lyrics => _lyrics;

    /// <summary>Asks for the lyrics of a session. Set by the host; null means this Island has no lyrics source.</summary>
    public Func<MediaSessionInfo, LyricsState>? LyricsSource { get; set; }

    /// <summary>Asks every lyrics source again for this track (the header's Retry button).</summary>
    public Action<MediaSessionInfo>? LyricsRetry { get; set; }

    /// <summary>Lets the user pick a local .lrc file for this track (the panel's Import button, shown when no source has the lyrics).</summary>
    public Action<MediaSessionInfo>? LyricsImport { get; set; }

    /// <summary>The user picked one of the possible matches for this track.</summary>
    public Action<MediaSessionInfo, LyricsPossible>? LyricsChoose { get; set; }

    /// <summary>The corner handle that resizes the whole Island (expanded view). Null when the view has none.</summary>
    public Border? ResizeGrip { get; private set; }

    /// <summary>Sends a new volume (0 to 1) to the source. Set by the host; null means the volume bar does nothing.</summary>
    public Func<double, Task>? SendVolume { get; set; }

    /// <summary>The outer shadow needs transparent room around the Island, which would catch clicks meant for the desktop, so the desktop window turns it off.</summary>
    public bool AllowOuterShadow { get; set; } = true;

    /// <summary>Changes only the size (everything inside scales with it), without rebuilding. Used while the user drags the grip or turns the wheel.</summary>
    public void ApplyScale() => LayoutTransform = new ScaleTransform(_settings.Scale, _settings.Scale);

    /// <summary>The named pieces on screen, for layout checks.</summary>
    internal IReadOnlyDictionary<string, FrameworkElement> Parts()
    {
        var d = new Dictionary<string, FrameworkElement>
        {
            ["title"] = _title, ["artist"] = _artist, ["play"] = PlayPauseButton, ["next"] = NextButton,
        };
        if (_settings.ShowArtwork) d["art"] = _artHolder;
        if (_settings.ShowFavouriteButton) d["favourite"] = FavouriteButton;
        if (_expanded)
        {
            d["prev"] = PreviousButton; d["back"] = BackButton; d["fwd"] = ForwardButton; d["collapse"] = CollapseButton; d["hide"] = HideButton;
            d["volume"] = _volume;
            d["lyricsToggle"] = LyricsButton;
            d["edgeToggle"] = EdgeButton;
            d["eqToggle"] = EqButton;
            d["presetsToggle"] = PresetsButton;
            if (_eqPanel is not null) d["eqPanel"] = _eqPanel;
            if (_presetPanel is not null) d["presetPanel"] = _presetPanel;
            if (_lyrics is not null) d["lyrics"] = _lyrics;
            if (_settings.ShowSource) d["source"] = _source;
            if (_settings.ShowProgress) { d["seek"] = _bar; d["elapsed"] = _elapsed; d["remaining"] = _remaining; }
            if (ResizeGrip is not null) d["grip"] = ResizeGrip;
        }

        return d;
    }
    public IReadOnlyList<Button> SourceChips => _chips.Children.OfType<Button>().ToList();

    /// <summary>True during Quiet Hours or Focus Mode: the visualizer strip stays hidden. The window sets it; a view on its own never hides it.</summary>
    internal Func<bool> EffectsOff { get; set; } = () => false;

    public bool Expanded
    {
        get => _expanded;
        set
        {
            if (_expanded == value) return;
            _expanded = value;
            _animateNext = IsLoaded; // a change the user can see eases in; the first build does not
            Rebuild();
            ExpandedChanged?.Invoke(value);
        }
    }

    public string TitleText => _title.Text;

    internal TextBlock CompactTitle => _title;

    /// <summary>The artwork picture shown, or null when the source gave none (then a plain placeholder is drawn).</summary>
    internal ImageSource? ArtSource => _art.Source;

    internal bool PlaceholderShown => _artGlyph.Visibility == Visibility.Visible;
    public bool SeekEnabled => IslandControls.For(_session).Seek;
    public bool VolumeEnabled => IslandControls.For(_session).Volume;

    /// <summary>Re-applies the settings (look, scale, shown parts) after they changed.</summary>
    public void Restyle() => Rebuild();

    private static ControlTemplate Template() => s_template ??= (ControlTemplate)XamlReader.Parse(ButtonTemplate);

    /// <summary>A round glyph button of a fixed size. <paramref name="filled"/> makes the bright primary button (Play / Pause).</summary>
    private Button Glyph(string glyph, double size, string tip, Action onClick, double box = 34, bool filled = false)
    {
        var b = new Button
        {
            Content = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = size, Foreground = filled ? new SolidColorBrush(_onFg) : _fg },
            Template = Template(),
            Background = filled ? _fg : Brushes.Transparent,
            Width = box,
            Height = box,
            Padding = new Thickness(0),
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
        _compactGrid = null;
        _expandedRoot = null;
        SetEqualizer(false); // stop the old bars' animations before they are replaced
        IslandPreset preset = IslandPresets.Find(_settings.Preset);
        ResolvedIslandStyle style = IslandStyleResolver.Resolve(_settings, _theme);
        _style = style;
        bool light = style.Fg == Color.FromRgb(0x10, 0x12, 0x16);
        _fg = new SolidColorBrush(style.Fg);
        _fgDim = new SolidColorBrush(style.FgDim);
        _onFg = light ? Colors.White : Color.FromRgb(0x10, 0x12, 0x16); // the glyph on the bright Play button

        (Point p0, Point p1) = IslandStyleResolver.Points(style.Angle);
        _bg = new LinearGradientBrush(Color.FromArgb(style.Alpha, style.Start.R, style.Start.G, style.Start.B), Color.FromArgb(style.Alpha, style.End.R, style.End.G, style.End.B), 0) { StartPoint = p0, EndPoint = p1 };
        Background = _bg;
        BorderBrush = new SolidColorBrush(style.BorderColor);
        BorderThickness = style.Border ? new Thickness(1) : new Thickness(0);
        bool pill = !_expanded && preset.Layout == IslandPreset.Pill;
        // The compact pill is fully round at the ends; the expanded player and the card have generous but not round corners.
        CornerRadius = new CornerRadius(pill ? Math.Max(_settings.CornerRadius, 23) : _expanded ? Math.Clamp(_settings.CornerRadius, 24, 34) : _settings.CornerRadius);
        Effect = style.Shadow && AllowOuterShadow ? new DropShadowEffect { BlurRadius = 22, ShadowDepth = 4, Opacity = 0.45, Color = Colors.Black } : null;
        ApplyScale();
        _scrim = new Border { CornerRadius = CornerRadius, Background = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * style.ScrimAlpha), style.Scrim.R, style.Scrim.G, style.Scrim.B)), IsHitTestVisible = false };
        // A soft sheen along the top edge makes the gradient read as a lit surface instead of a flat fill.
        var gloss = new Border { CornerRadius = CornerRadius, IsHitTestVisible = false, Background = new LinearGradientBrush(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 90) };

        _title = new TextBlock { Foreground = _fg, FontWeight = FontWeights.SemiBold, FontSize = _expanded ? 18 : 13, TextTrimming = TextTrimming.CharacterEllipsis };
        _artist = new TextBlock { Foreground = _fgDim, FontSize = _expanded ? 13.5 : 11, TextTrimming = TextTrimming.CharacterEllipsis };
        _source = new TextBlock { Foreground = _fgDim, FontSize = 10.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        _dot = new Ellipse { Width = 6, Height = 6, Margin = new Thickness(0, 0, 6, 0), Fill = _fgDim, VerticalAlignment = VerticalAlignment.Center };
        _elapsed = new TextBlock { Foreground = _fgDim, FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Left };
        _remaining = new TextBlock { Foreground = _fgDim, FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Right };
        _art = new Image { Stretch = Stretch.UniformToFill };
        _artKey = "";

        double side = _expanded ? 38 : 30; // Previous / Next
        PreviousButton = Glyph("\uE892", 15, "Previous", () => _ = _send(MediaCommand.Previous, TimeSpan.Zero), side);
        PlayPauseButton = Glyph("\uE768", _expanded ? 22 : 15, "Play / Pause", () => _ = _send(MediaCommand.PlayPause, TimeSpan.Zero), _expanded ? 56 : 34, filled: true);
        NextButton = Glyph("\uE893", _expanded ? 15 : 12, "Next", () => _ = _send(MediaCommand.Next, TimeSpan.Zero), side);
        BackButton = Skip("\uE7A7", "Back 10 seconds", -SeekMath.SkipStep);
        ForwardButton = Skip("\uE7A6", "Forward 10 seconds", SeekMath.SkipStep);
        CollapseButton = Glyph("\uE70D", 11, "Collapse", () => Expanded = false, 28);
        HideButton = Glyph("\uE711", 11, "Hide the Island", () => HideRequested?.Invoke(), 28);
        FavouriteButton = Glyph("\u2661", _expanded ? 24 : 21, "Save this song to Favourites", ToggleFavourite, Appearance.HeartIcon.ButtonSide(_expanded ? 40 : 34, Heart));
        Appearance.HeartIcon.Apply((TextBlock)FavouriteButton.Content, Heart, false, _fg, _expanded ? 24 : 21);
        AdSkipButton = new Button
        {
            Content = new TextBlock { Text = "Skip ad", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = _fg },
            Template = Template(),
            Background = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xB0, 0x20)),
            Padding = new Thickness(10, 4, 10, 4),
            Margin = new Thickness(6, 0, 0, 0),
            Cursor = Cursors.Hand,
            Focusable = false,
            Visibility = Visibility.Collapsed,
            Tag = "Skip ad",
        };
        AdSkipButton.Click += (_, _) =>
        {
            Interacted?.Invoke();
            AdSkip?.Invoke();
        };
        _adText = new TextBlock { Text = "Advertisement playing", FontSize = 11.5, Foreground = _fg, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        ResizeGrip = null;
        _bar = new IslandSlider(_fg);
        _bar.Committed += f =>
        {
            Interacted?.Invoke();
            if (_session is { } s) _ = _send(MediaCommand.Seek, SeekMath.Target(f, s.Duration));
        };
        _volume = new IslandSlider(_fg);
        _volume.Committed += f =>
        {
            Interacted?.Invoke();
            if (SendVolume is { } send) _ = send(f);
        };
        LyricsButton = new Button
        {
            Content = new TextBlock { Text = "Lyrics", FontSize = 11, FontWeight = _settings.ShowLyrics ? FontWeights.SemiBold : FontWeights.Normal, Foreground = _fg },
            Template = Template(),
            Background = _settings.ShowLyrics ? new SolidColorBrush(Color.FromArgb(0x55, 0x80, 0x80, 0x80)) : Brushes.Transparent,
            Padding = new Thickness(11, 4, 11, 4),
            Cursor = Cursors.Hand,
            Focusable = false,
            ToolTip = _settings.ShowLyrics ? "Hide the lyrics" : "Show the lyrics",
            Tag = "Lyrics",
        };
        LyricsButton.Click += (_, _) =>
        {
            Interacted?.Invoke();
            _settings.ShowLyrics = !_settings.ShowLyrics;
            SettingsEdited?.Invoke();
            Rebuild();
        };

        EdgeButton = new Button
        {
            Template = Template(),
            Padding = new Thickness(10, 4, 10, 4),
            Margin = new Thickness(6, 0, 0, 0),
            Cursor = Cursors.Hand,
            Focusable = false,
            Tag = "Edge",
        };
        EdgeButton.Click += (_, _) => ToggleEdge();
        _edgeKey = null; // a new button has not been drawn yet
        RefreshEdge();

        EqButton = new Button { Template = Template(), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 0), Cursor = Cursors.Hand, Focusable = false, Tag = "Equalizer" };
        EqButton.Click += (_, _) => ToggleTool(ref _eqOpen);
        _eqKey = null;
        RefreshEq();
        PresetsButton = new Button { Template = Template(), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 0), Cursor = Cursors.Hand, Focusable = false, Tag = "Presets" };
        PresetsButton.Click += (_, _) => ToggleTool(ref _presetsOpen);
        RefreshPresetsButton();

        double artSize = !_expanded ? (preset.Layout == IslandPreset.Card ? 46 : preset.Layout == IslandPreset.Bar ? 36 : 32) : preset.Layout == IslandPreset.Card ? 108 : preset.Layout == IslandPreset.Bar ? 68 : 84;
        double artRadius = !_expanded && preset.Layout == IslandPreset.Pill ? artSize / 2 : Math.Max(8, artSize / 5);
        _artGlyph = new TextBlock { Text = "\uE8D6", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = artSize / 2.5, Foreground = _fgDim, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _artHolder = new Border
        {
            Width = artSize, Height = artSize, CornerRadius = new CornerRadius(artRadius), ClipToBounds = true,
            Background = new SolidColorBrush(light ? Color.FromRgb(0xDD, 0xE0, 0xE8) : Color.FromRgb(0x2A, 0x2D, 0x38)),
            Child = new Grid { Children = { _artGlyph, _art } },
            Visibility = _settings.ShowArtwork ? Visibility.Visible : Visibility.Collapsed,
            // A thin light edge instead of a drop shadow: a shadow effect on this clipped, rounded tile left a square-edged strip beside it in the rendered check.
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
        };
        _lyrics = null;

        UIElement content = _expanded ? BuildExpanded(preset) : BuildCompact(preset);
        var host = new Grid { Children = { _scrim, gloss, content } };
        if (_expanded)
        {
            ResizeGrip = MakeGrip();
            host.Children.Add(ResizeGrip);
        }

        Child = host;
        if (_animateNext)
        {
            _animateNext = false;
            EaseIn(host);
        }

        if (_sessions.Count > 0 || _sample) Update(_sessions, _session, DateTime.UtcNow, _sample);
    }

    /// <summary>Expanding or collapsing: the new content grows out of the top centre with a slight spring, and fades in. It changes no layout, only how it is drawn.</summary>
    private static void EaseIn(FrameworkElement host)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var scale = new ScaleTransform(1, 1);
        host.RenderTransformOrigin = new Point(0.5, 0);
        host.RenderTransform = scale;
        var spring = new DoubleAnimation(0.88, 1, TimeSpan.FromMilliseconds(380)) { EasingFunction = new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, spring);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, spring);
        host.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { FillBehavior = FillBehavior.Stop });
    }

    /// <summary>Width of the expanded content in Island units (0 when collapsed); for tests.</summary>
    internal double ExpandedContentWidth => _expandedRoot?.Width ?? 0;

    private Grid? _compactGrid;
    private StackPanel? _expandedRoot;

    private Thickness CompactMargin(IslandPreset preset)
    {
        double extra = Math.Clamp(_settings.CompactExtraHeight, 0, IslandSizes.MaxCompactExtra) / 2;
        return preset.Layout == IslandPreset.Pill ? new Thickness(8, 7 + extra, 10, 7 + extra) : new Thickness(10, 8 + extra, 10, 8 + extra);
    }

    /// <summary>Applies the width and height settings to the Island on screen without rebuilding it (used while the user drags the resize grip).</summary>
    public void ApplySizes()
    {
        IslandPreset preset = IslandPresets.Find(_settings.Preset);
        if (_compactGrid is not null)
        {
            _compactGrid.Width = IslandSizes.CompactWidth(_settings, preset);
            _compactGrid.Margin = CompactMargin(preset);
        }

        if (_expandedRoot is not null) _expandedRoot.Width = IslandSizes.ExpandedWidth(_settings, preset);
        _lyrics?.SetBodyHeight(_settings.LyricsHeight);
    }

    private static void SetColumn(UIElement e, int c) => Grid.SetColumn(e, c);

    /// <summary>Flips the edge visualizer through the host's hook and shows the new state at once.</summary>
    private void ToggleEdge()
    {
        Interacted?.Invoke();
        if (EdgeSet is not { } set || _sample) return;
        bool want = !(EdgeState?.Invoke() ?? false);
        try
        {
            set(want);
        }
        catch (Exception ex)
        {
            AppLog.Error("The Island could not switch the edge visualizer", ex);
        }

        RefreshEdge();
    }

    /// <summary>Redraws the Edge button from the saved setting: filled dot and highlight when ON, hollow dot when OFF. Cheap, so it can be called often.</summary>
    public void RefreshEdge()
    {
        bool usable = EdgeSet is not null && !_sample;
        bool on = EdgeState?.Invoke() == true;
        string key = (on ? "1" : "0") + (usable ? "1" : "0");
        if (key == _edgeKey) return;
        _edgeKey = key;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock { Text = on ? "\u25CF" : "\u25CB", FontSize = 10, Foreground = on ? _fg : _fgDim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        row.Children.Add(new TextBlock { Text = on ? "Edge ON" : "Edge OFF", FontSize = 11, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal, Foreground = on ? _fg : _fgDim });
        EdgeButton.Content = row;
        EdgeButton.Background = on ? new SolidColorBrush(Color.FromArgb(0x55, 0x80, 0x80, 0x80)) : Brushes.Transparent;
        EdgeButton.IsEnabled = usable;
        EdgeButton.Opacity = usable ? 1 : 0.45;
        EdgeButton.ToolTip = !usable ? "Edge visualizer on/off (works on the real Island, not in the preview)" : on ? "Edge visualizer is ON - click to turn it off" : "Edge visualizer is OFF - click to turn it on";
        System.Windows.Automation.AutomationProperties.SetName(EdgeButton, on ? "Edge visualizer, on" : "Edge visualizer, off");
    }

    /// <summary>Opens or closes the equalizer / presets panel. Nothing is lost by closing: the settings live in Audio Studio's one saved file.</summary>
    private void ToggleTool(ref bool flag)
    {
        Interacted?.Invoke();
        if (_sample) return;
        flag = !flag;
        Rebuild();
    }

    /// <summary>Redraws the Equalizer button from the saved setting: filled dot and "EQ ON" when it is in effect, hollow dot and "EQ OFF" when not. Cheap, so it can be called often.</summary>
    public void RefreshEq()
    {
        bool usable = !_sample;
        bool on = usable && Studio.Settings.Equalizer.Enabled;
        string key = (on ? "1" : "0") + (usable ? "1" : "0") + (_eqOpen ? "1" : "0");
        if (key == _eqKey) return;
        _eqKey = key;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock { Text = on ? "\u25CF" : "\u25CB", FontSize = 10, Foreground = on ? _fg : _fgDim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        row.Children.Add(new TextBlock { Text = on ? "EQ ON" : "EQ OFF", FontSize = 11, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal, Foreground = on ? _fg : _fgDim });
        EqButton.Content = row;
        EqButton.Background = _eqOpen ? new SolidColorBrush(Color.FromArgb(0x55, 0x80, 0x80, 0x80)) : Brushes.Transparent;
        EqButton.IsEnabled = usable;
        EqButton.Opacity = usable ? 1 : 0.45;
        EqButton.ToolTip = !usable ? "Equalizer (works on the real Island, not in the preview)" : (on ? "Equalizer is ON" : "Equalizer is OFF") + (_eqOpen ? " - click to hide the sliders" : " - click to show the sliders");
        System.Windows.Automation.AutomationProperties.SetName(EqButton, on ? "Equalizer, on" : "Equalizer, off");
    }

    private void RefreshPresetsButton()
    {
        bool usable = !_sample;
        PresetsButton.Content = new TextBlock { Text = "Presets", FontSize = 11, FontWeight = _presetsOpen ? FontWeights.SemiBold : FontWeights.Normal, Foreground = _presetsOpen ? _fg : _fgDim };
        PresetsButton.Background = _presetsOpen ? new SolidColorBrush(Color.FromArgb(0x55, 0x80, 0x80, 0x80)) : Brushes.Transparent;
        PresetsButton.IsEnabled = usable;
        PresetsButton.Opacity = usable ? 1 : 0.45;
        PresetsButton.ToolTip = !usable ? "Visualizer presets (work on the real Island, not in the preview)" : _presetsOpen ? "Hide the visualizer presets" : "Choose a look for the visualizers: edge, floating and Island";
        System.Windows.Automation.AutomationProperties.SetName(PresetsButton, "Visualizer presets");
    }

    private void ToggleFavourite()
    {
        if (_session is not { } s || FavouriteToggle is null) return;
        FavouriteToggle(s);
        UpdateFavourite(s);
    }

    private void UpdateFavourite(MediaSessionInfo? s)
    {
        bool usable = s is not null && s.Title.Length > 0 && FavouriteToggle is not null && !_sample;
        bool on = usable && FavouriteState?.Invoke(s!) == true;
        var t = (TextBlock)FavouriteButton.Content;
        Appearance.HeartSettings heart = Heart;
        Appearance.HeartIcon.Apply(t, heart, on, _fg, _expanded ? 24 : 21);
        double side = Appearance.HeartIcon.ButtonSide(_expanded ? 40 : 34, heart);
        if (Math.Abs(FavouriteButton.Width - side) > 0.5) FavouriteButton.Width = FavouriteButton.Height = side;
        FavouriteButton.IsEnabled = usable;
        FavouriteButton.Opacity = usable ? 1 : 0.45;
        FavouriteButton.ToolTip = !usable ? "Play a song to save it to Favourites" : on ? "In your Favourites (click to remove it from the list)" + (FavouriteNote?.Invoke(s!) is { Length: > 0 } note ? "\n" + note : "") : "Save this song to Favourites";
    }

    private void ApplyAd(AdInfo? ad)
    {
        _adBanner.Visibility = ad is not null && _expanded ? Visibility.Visible : Visibility.Collapsed;
        AdSkipButton.Visibility = ad is not null ? Visibility.Visible : Visibility.Collapsed;
        if (ad is null) return;
        ((TextBlock)AdSkipButton.Content).Text = ad.SkipPending ? "Skipping..." : ad.Outcome == "not-available" ? "Can't skip yet" : "Skip ad";
        AdSkipButton.ToolTip = ad.CanSkip ? "Press YouTube's own Skip button" : "YouTube shows its Skip button after a few seconds, and some ads cannot be skipped";
        _adText.Text = ad.CanSkip ? "Advertisement - it can be skipped" : "Advertisement playing";
    }

    /// <summary>The three little bars that move while something is playing.</summary>
    private Panel MakeEqualizer()
    {
        _eqBars.Clear();
        _eqOn = false;
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Visibility = Visibility.Collapsed };
        double[] seconds = { 0.55, 0.8, 0.65 };
        for (int i = 0; i < seconds.Length; i++)
        {
            var scale = new ScaleTransform(1, 0.5);
            panel.Children.Add(new Border
            {
                Width = 3, Height = 14, Margin = new Thickness(i == 0 ? 0 : 2, 0, 0, 0), CornerRadius = new CornerRadius(1.5), Background = _fg,
                RenderTransformOrigin = new Point(0.5, 1), RenderTransform = scale,
            });
            _eqBars.Add((scale, seconds[i]));
        }

        return panel;
    }

    private void SetEqualizer(bool on)
    {
        if (on == _eqOn) return;
        _eqOn = on;
        _equalizer.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        foreach ((ScaleTransform scale, double seconds) in _eqBars)
        {
            if (on && SystemParameters.ClientAreaAnimation)
            {
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.25, 1, TimeSpan.FromSeconds(seconds)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() });
            }
            else
            {
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            }
        }
    }

    /// <summary>A 10-second jump button: an arrow with the number on it.</summary>
    private Button Skip(string arrow, string tip, TimeSpan delta)
    {
        Button b = Glyph(arrow, 17, tip, () => _ = _send(MediaCommand.Skip, delta), 42);
        b.Content = new Grid
        {
            Children =
            {
                new TextBlock { Text = arrow, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 21, Foreground = _fg, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                new TextBlock { Text = "10", FontSize = 7.5, FontWeight = FontWeights.Bold, Foreground = _fg, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            },
        };
        return b;
    }

    private Border MakeGrip()
    {
        var lines = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M11,3 L3,11 M11,7 L7,11"),
            Stroke = _fgDim, StrokeThickness = 1.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        return new Border
        {
            Width = 16, Height = 16, Margin = new Thickness(0, 0, 8, 5), Background = Brushes.Transparent, Cursor = Cursors.SizeNWSE,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Child = lines, ToolTip = "Drag to change the width and height (hold Shift to scale everything together; Ctrl + mouse wheel also scales)",
        };
    }

    /// <summary>Shows a session (null = nothing playing). Called about four times a second; progress moves between Windows' updates.</summary>
    public void Update(IReadOnlyList<MediaSessionInfo> sessions, MediaSessionInfo? selected, DateTime utcNow, bool sample, string? note = null)
    {
        bool idsChanged = !_sessions.Select(s => s.Id).SequenceEqual(sessions.Select(s => s.Id));
        // The new state is stored FIRST: switching the theme can rebuild the Island, and the rebuild calls Update again with the stored session. Storing it
        // afterwards made that nested call read the previous track (or none), recompute its theme and overwrite the new one: the colours stayed grey or stale.
        _sessions = sessions;
        _session = selected;
        _sample = sample;
        // The Island's colours follow the artwork of the track playing (when the Automatic Artwork Theme is on and the track has artwork).
        ArtworkTheme? theme = _settings.ArtworkThemeActive && !sample ? ArtworkThemes.For(selected?.Art) : null;
        if (!SameTheme(theme, _theme)) SetTheme(theme);
        MediaSessionInfo? s = selected;

        _ad = sample ? null : AdSource?.Invoke(utcNow);
        string? lyricLine = s is null || (_ad is not null && !_expanded) ? null : CompactLyricLine(s, utcNow, sample);
        _title.Text = s is null ? "Nothing playing" : _ad is not null && !_expanded ? "Advertisement" : lyricLine ?? s.Display;
        StyleCompactTitle(lyricLine is not null);
        if (_miniViz is not null)
        {
            // Only the real, expanded Island shows it, and only when switched on in Audio Studio; it listens to audio only while it is visible.
            Visibility want = !_sample && Audio.AudioStudio.Shared.Settings.Visualizer.ShowInIsland && !EffectsOff() ? Visibility.Visible : Visibility.Collapsed;
            if (_miniViz.Visibility != want) _miniViz.Visibility = want;
        }
        _artist.Text = s is null ? "Start music or a video in an app that supports media controls" : s.Artist.Length > 0 ? s.Artist : s.Album;
        _source.Text = s is null ? "" : note is not null ? note : (sample ? "SAMPLE - not a real source" : s.Source) + (s.Status == MediaStatus.Playing ? " · Playing" : s.Status == MediaStatus.Paused ? " · Paused" : " · Stopped");
        if (s is not null && note is not null && !_expanded) _artist.Text = note; // the compact pill has no source line

        IslandControls c = IslandControls.For(s);
        Apply(PlayPauseButton, c.PlayPause, IslandControls.WhyOff(s, "Play / Pause"));
        Apply(PreviousButton, c.Previous, IslandControls.WhyOff(s, "Previous"));
        Apply(NextButton, c.Next, IslandControls.WhyOff(s, "Next"));
        ((TextBlock)PlayPauseButton.Content).Text = s?.Status == MediaStatus.Playing ? "\uE769" : "\uE768";
        SetEqualizer(s?.Status == MediaStatus.Playing);
        _dot.Fill = s?.Status == MediaStatus.Playing ? PlayingGreen : _fgDim;
        _chipScroll.Visibility = _sessions.Count > 1 && _settings.ShowSource ? Visibility.Visible : Visibility.Collapsed;
        UpdateLyrics(s, utcNow);
        UpdateFavourite(s);
        RefreshEdge();
        RefreshEq();
        RefreshPresetsButton();
        ApplyAd(_ad);
        Apply(BackButton, c.Skip, IslandControls.WhyOff(s, "Back / forward 10 seconds"));
        Apply(ForwardButton, c.Skip, IslandControls.WhyOff(s, "Back / forward 10 seconds"));
        _bar.Interactive = c.Seek;
        _bar.Opacity = c.Seek ? 1 : 0.45;
        _bar.ToolTip = c.Seek ? "Click or drag to seek" : s is null ? null : $"{s.Source} does not support seeking here";
        _volume.Interactive = c.Volume;
        _volume.Opacity = c.Volume ? 1 : 0.45;
        _volume.ToolTip = c.Volume ? "App volume (the same one as in the Windows volume mixer)" : s is null ? null : $"{s.Source} has no volume control Windows can reach right now (it appears while the app is making sound)";
        _volume.Show(s?.Volume ?? 0);

        if (!_bar.IsDragging)
        {
            _bar.Show(s?.FractionNow(utcNow) ?? 0);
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

}

/// <summary>
/// Connects the Island's Edge button to the one existing edge visualizer: the mode manager that opens the overlays on the configured monitors and the one saved
/// setting it reads. The Island has no overlay or settings code of its own, and the switch works without the main window, Settings or Audio Studio.
/// </summary>
internal static class IslandEdgeSwitch
{
    public static void Attach(IslandView view, Audio.AudioStudio studio, Audio.VisualizerModes modes)
    {
        view.EdgeState = () => studio.Settings.Edge.Enabled;
        view.EdgeSet = on =>
        {
            modes.SetEdge(on); // saves the setting, opens or closes the overlays for the monitors that exist now, and tells everyone who shows the state
            studio.SaveNow();  // written at once (the usual save waits a moment), so the choice survives closing Drift right after
        };
    }
}
