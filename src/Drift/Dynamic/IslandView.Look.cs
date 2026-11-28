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

internal sealed partial class IslandView
{
    private static readonly Brush PlayingGreen = MakeFrozen(Color.FromRgb(0x3D, 0xD6, 0x8C));

    private static Brush MakeFrozen(Color c)
    {
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        return brush;
    }

    private int _lineIndex = -2;
    private LyricsState? _lineState;
    private string _lineText = "";
    private LyricsScript _lineScript;

    /// <summary>
    /// While the Island is collapsed, the line being sung (in the chosen script) replaces the song title. Null means "show the title": lyrics off, a sample,
    /// nothing found yet, no synced timestamps, or a gap between lines. Asking the service is the same cheap, non-blocking call the expanded view makes.
    /// </summary>
    private string? CompactLyricLine(MediaSessionInfo s, DateTime utcNow, bool sample)
    {
        if (_expanded || sample || !_settings.ShowLyrics || !_settings.LyricsInCompact || LyricsSource is null) return null;
        LyricsState state = LyricsSource(s);
        if (state.Status != LyricsStatus.Found || !state.HasSynced || state.Key != LyricsService.KeyFor(s)) return null;
        int index = LrcParser.IndexAt(state.Synced, s.PositionNow(utcNow));
        if (index < 0) return null;
        LyricsScript script = _settings.ScriptMode;
        if (!ReferenceEquals(state, _lineState) || index != _lineIndex || script != _lineScript)
        {
            _lineState = state;
            _lineIndex = index;
            _lineScript = script;
            string text = state.Synced[index].Text.Trim();
            if (script != LyricsScript.Original && text.Length > 0)
            {
                TextScript from = ScriptDetector.Detect(string.Join("\n", state.Synced.Take(60).Select(l => l.Text)));
                bool applies = script == LyricsScript.Urdu
                    ? from is TextScript.Devanagari or TextScript.Gurmukhi or TextScript.RomanHindi
                    : from is TextScript.Devanagari or TextScript.Gurmukhi or TextScript.Arabic;
                if (applies) text = Transliterator.ConvertLine(text, from, script);
            }

            _lineText = text;
        }

        return _lineText.Length > 0 ? _lineText : null;
    }

    /// <summary>The collapsed lyric line has its own look (Dynamic Studio > Lyrics); the song title keeps the normal one.</summary>
    private void StyleCompactTitle(bool lyric)
    {
        if (_expanded) return;
        double size = lyric ? _settings.CompactLyricsSize : 13;
        if (_title.FontSize != size) _title.FontSize = size;
        FontWeight weight = !lyric ? FontWeights.SemiBold : _settings.CompactLyricsWeight switch { "light" => FontWeights.Light, "normal" => FontWeights.Normal, "bold" => FontWeights.Bold, _ => FontWeights.SemiBold };
        if (_title.FontWeight != weight) _title.FontWeight = weight;
        FontStyle style = lyric && _settings.CompactLyricsItalic ? FontStyles.Italic : FontStyles.Normal;
        if (_title.FontStyle != style) _title.FontStyle = style;
        string font = lyric ? _settings.CompactLyricsFont : "";
        FontFamily family = font.Length > 0 ? new FontFamily(font) : System.Windows.Documents.TextElement.GetFontFamily(this);
        if (!Equals(_title.FontFamily?.Source, family.Source)) _title.FontFamily = family;
        Brush brush = _fg;
        if (lyric && ColorMath.TryParse(_settings.CompactLyricsColor, out Color c))
        {
            if (_lyricBrush is null || _lyricBrushKey != _settings.CompactLyricsColor)
            {
                _lyricBrush = MakeFrozen(c);
                _lyricBrushKey = _settings.CompactLyricsColor;
            }

            brush = _lyricBrush;
        }

        if (!ReferenceEquals(_title.Foreground, brush)) _title.Foreground = brush;
    }

    private void UpdateLyrics(MediaSessionInfo? s, DateTime utcNow)
    {
        if (_lyrics is null) return;
        _lyrics.Visibility = Visibility.Visible;
        if (s is null) _lyrics.ShowMessage("Nothing playing");
        else if (_sample) _lyrics.ShowMessage("Sample track - lyrics are looked up for real songs");
        else if (LyricsSource is null) _lyrics.ShowMessage("Lyrics are not available here");
        else
        {
            LyricsState state = LyricsSource(s);
            string key = LyricsService.KeyFor(s);
            _lyrics.Show(state, key, s.PositionNow(utcNow));
            // A song with no lyrics: close the lyrics area instead of leaving an empty box (the next song that has lyrics opens it again).
            bool empty = state.Key == key && state.Status is LyricsStatus.NotFound or LyricsStatus.Instrumental && state.Candidates.Count == 0; // possible matches to confirm keep it open
            if (empty && _settings.AutoHideEmptyLyrics) _lyrics.Visibility = Visibility.Collapsed;
        }
    }

    private static bool SameTheme(ArtworkTheme? a, ArtworkTheme? b) =>
        ReferenceEquals(a, b) || (a is not null && b is not null && a.Start == b.Start && a.End == b.End && a.Angle == b.Angle);

    /// <summary>The theme that is applied now (null = the saved gradient). For tests and the Studio.</summary>
    internal ArtworkTheme? Theme => _theme;

    internal ResolvedIslandStyle? AppliedStyle => _style;

    /// <summary>
    /// Switches to the colours of a new track. The gradient, the scrim and the dim text colour fade over about 0.6 s. Only when the text colour itself has to
    /// flip (light on dark, or the other way) is the Island rebuilt, because every glyph carries that brush.
    /// </summary>
    private void SetTheme(ArtworkTheme? theme)
    {
        _theme = theme;
        if (!_sample) Audio.AudioStudio.Shared.SetArtwork(theme?.Start, theme?.End);
        if (_style is null || _bg is null)
        {
            Rebuild();
            return;
        }

        ResolvedIslandStyle next = IslandStyleResolver.Resolve(_settings, theme);
        if (next.Fg != _style.Fg)
        {
            Rebuild();
            return;
        }

        (Point p0, Point p1) = IslandStyleResolver.Points(next.Angle);
        _bg.StartPoint = p0;
        _bg.EndPoint = p1;
        Fade(_bg.GradientStops[0], GradientStop.ColorProperty, Color.FromArgb(next.Alpha, next.Start.R, next.Start.G, next.Start.B));
        Fade(_bg.GradientStops[1], GradientStop.ColorProperty, Color.FromArgb(next.Alpha, next.End.R, next.End.G, next.End.B));
        if (_scrim.Background is SolidColorBrush scrimBrush)
        {
            Fade(scrimBrush, SolidColorBrush.ColorProperty, Color.FromArgb((byte)Math.Round(255 * next.ScrimAlpha), next.Scrim.R, next.Scrim.G, next.Scrim.B));
        }

        Fade(_fgDim, SolidColorBrush.ColorProperty, next.FgDim);
        _style = next;
    }

    private static void Fade(Animatable target, DependencyProperty property, Color to)
    {
        if (!SystemParameters.ClientAreaAnimation)
        {
            target.BeginAnimation(property, null);
            target.SetValue(property, to);
            return;
        }

        target.BeginAnimation(property, new ColorAnimation(to, TimeSpan.FromMilliseconds(650)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } });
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
