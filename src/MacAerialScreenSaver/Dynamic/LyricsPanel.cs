using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MacAerialScreenSaver.Dynamic;

/// <summary>
/// The lyrics area of the expanded Island. A thin header says which source supplied the lyrics and whether they are synced or plain, lets the reader switch
/// the script (Original / Urdu script / Roman) without fetching anything again, and offers Retry. Below it, synchronised lyrics show the previous, current and
/// next line and follow the playback position; plain lyrics show in a panel that scrolls with the mouse wheel; everything else shows one short, honest message,
/// with the near-miss matches (never shown as lyrics) offered as buttons.
/// It only ever shows lyrics whose key matches the track playing now. Urdu is laid out right to left, in a larger Nastaliq-style font.
/// Typing is not possible in the Island (it never takes keyboard focus), so correcting a song's name is done in Dynamic Studio.
/// </summary>
internal sealed class LyricsPanel : Border
{
    public const double HeaderHeight = 26, BodyHeight = 100, PanelHeight = HeaderHeight + BodyHeight + 4;

    private static readonly FontFamily UrduFont = new("Urdu Typesetting, Noto Nastaliq Urdu, Segoe UI");

    private readonly Brush _fg, _dim;
    private readonly TextBlock _cur, _message, _plain, _copyright, _info;
    private readonly List<TextBlock> _before = new(), _after = new();
    private LyricsStyle _style = new();
    private double _bodyHeight = BodyHeight;
    private int _styleVersion, _appliedVersion = -1, _builtContext = -1;
    private bool _appliedUrdu;
    private readonly StackPanel _synced, _plainStack, _messageStack, _candidates;
    private readonly ScrollViewer _scroll;
    private readonly Border _original, _urdu, _roman, _retry;
    private readonly Grid _header;
    private string _key = "";
    private int _index = -2;
    private LyricsState? _convertedFor;
    private LyricsScript _convertedScript;
    private LyricsState _converted = LyricsState.None;
    private TextScript _from = TextScript.Latin;
    private LyricsState? _fromState;
    private bool _rtl;

    public LyricsPanel(Brush fg, Brush dim, LyricsStyle? style = null, double bodyHeight = BodyHeight)
    {
        _fg = fg;
        _dim = dim;
        _style = (style ?? new LyricsStyle()).Copy();
        _style.Normalize();
        _bodyHeight = Math.Clamp(bodyHeight, IslandSizes.MinLyricsHeight, IslandSizes.MaxLyricsHeight);
        Height = HeaderHeight + _bodyHeight + 4;
        CornerRadius = new CornerRadius(14);
        Padding = new Thickness(10, 3, 10, 4);
        ClipToBounds = true;
        Background = PanelBrush();

        _info = new TextBlock { Foreground = dim, FontSize = 10.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        _original = Chip("Original", "Show the lyrics as they were found", () => Choose(LyricsScript.Original));
        _urdu = Chip("اردو رسم الخط", "Show the lyrics in Urdu script (transliteration: the same words, written in Urdu letters; not a translation)", () => Choose(LyricsScript.Urdu), rtl: true);
        _roman = Chip("Roman", "Show the lyrics in Roman (Latin) letters (transliteration, not a translation)", () => Choose(LyricsScript.Roman));
        _retry = Chip("", "Search again in every lyrics source", () => RetryRequested?.Invoke(), glyph: true);
        _import = Chip("Import .lrc", "Use a lyrics file (.lrc or .txt) from this computer for this song", () => ImportRequested?.Invoke());
        var chips = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { _original, _urdu, _roman, _import, _retry } };
        _header = new Grid { Height = HeaderHeight, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
        _header.Children.Add(_info);
        Grid.SetColumn(chips, 1);
        _header.Children.Add(chips);

        _cur = Line(fg, 15, FontWeights.SemiBold, 2);
        _synced = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _plain = new TextBlock { Foreground = fg, FontSize = 12.5, LineHeight = 19, TextWrapping = TextWrapping.Wrap };
        _copyright = new TextBlock { Foreground = dim, FontSize = 9.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
        _plainStack = new StackPanel { Children = { _plain, _copyright } };
        _scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _plainStack,
            Focusable = false,
            ToolTip = "Scroll with the mouse wheel",
        };
        _message = new TextBlock { Foreground = dim, FontSize = 12, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        _candidates = new StackPanel { Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        _messageStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _message, _candidates } };
        var body = new Grid { Children = { _synced, _scroll, _messageStack } };
        Grid.SetRow(body, 1);
        Child = new Grid
        {
            RowDefinitions = { new RowDefinition { Height = new GridLength(HeaderHeight) }, new RowDefinition { Height = new GridLength(1, GridUnitType.Star) } },
            Children = { _header, body },
        };
        ShowMessage("");
    }

    private Brush PanelBrush() => new SolidColorBrush(Color.FromArgb((byte)Math.Round(_style.PanelOpacity * 255), 0x80, 0x80, 0x80));

    /// <summary>How many lines are shown on each side of the current one: what the style asks for, limited to what fits in the lyrics area.</summary>
    public int EffectiveContext
    {
        get
        {
            double other = _style.Size * 0.8 * _style.LineSpacing, current = 2 * _style.Size * _style.LineSpacing;
            int fit = (int)Math.Floor((_bodyHeight - 4 - current) / (2 * other));
            return Math.Clamp(Math.Min(_style.ContextLines, fit), 0, LyricsStyle.MaxContext);
        }
    }

    /// <summary>The style in use (a copy; change it with <see cref="TextStyle"/>).</summary>
    public LyricsStyle TextStyle
    {
        get => _style.Copy();
        set
        {
            _style = value.Copy();
            _style.Normalize();
            _styleVersion++;
            Background = PanelBrush();
            Redraw();
        }
    }

    /// <summary>The height of the lyrics area (below the header), changed live while the Island is being resized.</summary>
    public void SetBodyHeight(double height)
    {
        _bodyHeight = Math.Clamp(height, IslandSizes.MinLyricsHeight, IslandSizes.MaxLyricsHeight);
        Height = HeaderHeight + _bodyHeight + 4;
        _styleVersion++; // fewer or more surrounding lines may fit now
        Redraw();
    }

    public double BodyHeightNow => _bodyHeight;

    internal TextBlock CurrentBlock => _cur;

    internal IReadOnlyList<TextBlock> SurroundingBlocks => _before.Concat(_after).ToList();

    /// <summary>Number of lines on screen in the synced view (surrounding lines plus the current one), for tests.</summary>
    public int SyncedLineCount => _synced.Children.Count;

    private void Redraw()
    {
        _index = -2;
        _key = "";
        if (_lastState is not null) Show(_lastState, _lastKey, _lastPosition);
    }

    /// <summary>The user chose another script in the header (the host saves it).</summary>
    public event Action<LyricsScript>? ScriptChosen;

    public event Action? RetryRequested;

    /// <summary>The user asked to pick a local lyrics file for this song (shown when no online source has the lyrics).</summary>
    public event Action? ImportRequested;

    private readonly Border _import;

    public bool ImportVisible => _import.Visibility == Visibility.Visible;

    internal Border ImportChip => _import;

    /// <summary>The user confirmed one of the possible matches.</summary>
    public event Action<LyricsPossible>? PossibleChosen;

    /// <summary>How the lyrics are shown. Switching it re-draws the lyrics already found; nothing is fetched again.</summary>
    public LyricsScript Script { get; set; } = LyricsScript.Original;

    /// <summary>"synced", "plain" or "message" (for tests and the Studio).</summary>
    public string Mode { get; private set; } = "message";

    public string CurrentLine => _cur.Text;

    public string MessageText => _message.Text;

    public string PlainText => _plain.Text;

    /// <summary>The header's source line, such as "LRCLIB · Synced".</summary>
    public string InfoText => _info.Text;

    /// <summary>True while the lyrics on screen are laid out right to left.</summary>
    public bool IsRightToLeft => _rtl;

    /// <summary>The script the lyrics on screen were written in before any conversion.</summary>
    internal TextScript SourceScript => _from;

    /// <summary>Which script buttons are on offer, e.g. "original,urdu,roman" (empty when the lyrics are in Latin letters and nothing can be converted).</summary>
    public string OfferedScripts => string.Join(",", new[] { (_original, "original"), (_urdu, "urdu"), (_roman, "roman") }.Where(t => t.Item1.Visibility == Visibility.Visible).Select(t => t.Item2));

    public bool RetryVisible => _retry.Visibility == Visibility.Visible;

    public IReadOnlyList<string> CandidateTexts => _candidates.Children.OfType<Border>().Select(b => ((TextBlock)b.Child).Text).ToList();

    internal IReadOnlyList<Border> CandidateButtons => _candidates.Children.OfType<Border>().ToList();

    internal Border ScriptChip(LyricsScript s) => s == LyricsScript.Urdu ? _urdu : s == LyricsScript.Roman ? _roman : _original;

    internal Border RetryChip => _retry;

    private void Choose(LyricsScript s)
    {
        if (Script == s) return;
        Script = s;
        ScriptChosen?.Invoke(s);
        _index = -2; // redraw with the new script
        _key = "";
        if (_lastState is not null) Show(_lastState, _lastKey, _lastPosition);
    }

    private LyricsState? _lastState;
    private string _lastKey = "";
    private TimeSpan _lastPosition;

    private static TextBlock Line(Brush brush, double size, FontWeight weight, int maxLines) => new()
    {
        Foreground = brush,
        FontSize = size,
        FontWeight = weight,
        TextAlignment = TextAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
        TextTrimming = TextTrimming.CharacterEllipsis,
        MaxHeight = maxLines * size * 1.45,
        Tag = maxLines,
    };

    private void BuildLines(int context)
    {
        _builtContext = context;
        _before.Clear();
        _after.Clear();
        _synced.Children.Clear();
        for (int i = 0; i < context; i++)
        {
            TextBlock b = Line(_dim, 12, FontWeights.Normal, 1);
            _before.Add(b);
            _synced.Children.Add(b);
        }

        _synced.Children.Add(_cur);
        for (int i = 0; i < context; i++)
        {
            TextBlock a = Line(_dim, 12, FontWeights.Normal, 1);
            _after.Add(a);
            _synced.Children.Add(a);
        }
    }

    private Border Chip(string text, string tip, Action click, bool rtl = false, bool glyph = false)
    {
        var label = new TextBlock
        {
            Text = text,
            FontSize = glyph ? 12 : 10.5,
            Foreground = _dim,
            VerticalAlignment = VerticalAlignment.Center,
            FlowDirection = rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
        };
        if (glyph) label.FontFamily = new FontFamily("Segoe MDL2 Assets");
        var chip = new Border
        {
            Child = label,
            CornerRadius = new CornerRadius(9),
            Padding = glyph ? new Thickness(7, 3, 7, 3) : new Thickness(7, 2, 7, 3),
            Margin = new Thickness(2, 0, 0, 0),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            ToolTip = tip,
            Focusable = false,
        };
        chip.MouseEnter += (_, _) => { if (chip.Tag as string != "on") chip.Background = new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80)); };
        chip.MouseLeave += (_, _) => { if (chip.Tag as string != "on") chip.Background = Brushes.Transparent; };
        // The press must be handled here: otherwise it bubbles to the Island, which starts a drag, captures the mouse (so this chip never sees the release)
        // and treats the release as a click on the background, collapsing the Island.
        chip.MouseLeftButtonDown += (_, e) => e.Handled = true;
        chip.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            click();
        };
        return chip;
    }

    private void Mark(Border chip, bool on)
    {
        if (on == (chip.Tag as string == "on")) return;
        chip.Tag = on ? "on" : null;
        chip.Background = on ? new SolidColorBrush(Color.FromArgb(0x50, 0x80, 0x80, 0x80)) : Brushes.Transparent;
        var label = (TextBlock)chip.Child;
        label.Foreground = on ? _fg : _dim;
        label.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
    }

    private void SetMode(string mode)
    {
        Mode = mode;
        _synced.Visibility = mode == "synced" ? Visibility.Visible : Visibility.Collapsed;
        _scroll.Visibility = mode == "plain" ? Visibility.Visible : Visibility.Collapsed;
        _messageStack.Visibility = mode == "message" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void HideHeader()
    {
        _info.Text = "";
        _info.ToolTip = null;
        _original.Visibility = _urdu.Visibility = _roman.Visibility = _retry.Visibility = _import.Visibility = Visibility.Collapsed;
    }

    public void ShowMessage(string text)
    {
        _key = "";
        _index = -2;
        _lastState = null;
        _message.Text = text;
        _candidates.Children.Clear();
        _rtl = false;
        HideHeader();
        SetMode("message");
    }

    /// <summary>
    /// Shows what the lyrics service knows. <paramref name="state"/> is used only when it was found for <paramref name="currentKey"/>,
    /// so lyrics of another track can never appear, even for a moment.
    /// </summary>
    public void Show(LyricsState state, string currentKey, TimeSpan position)
    {
        if (currentKey.Length == 0 || state.Key != currentKey)
        {
            ShowMessage(state.Status == LyricsStatus.NotFound || state.Status == LyricsStatus.Idle ? "" : "Searching lyrics sources…");
            return;
        }

        _lastState = state;
        _lastKey = currentKey;
        _lastPosition = position;
        switch (state.Status)
        {
            case LyricsStatus.Loading:
                ShowStatus("Searching lyrics sources…", state, "Searching…", retry: false);
                return;
            case LyricsStatus.Instrumental:
                ShowStatus("Instrumental - no lyrics", state, "", retry: true);
                return;
            case LyricsStatus.NotFound:
                ShowStatus(state.Message.Length > 0 ? state.Message : "No lyrics found for this track in any source", state, "", retry: true);
                ShowCandidates(state);
                return;
            case LyricsStatus.Error:
                ShowStatus((state.Message.Length > 0 ? state.Message : "Lyrics unavailable") + " - will try again", state, "", retry: true);
                return;
            case LyricsStatus.Found when state.HasText:
                ShowFound(state, currentKey, position);
                return;
            default:
                ShowMessage("");
                return;
        }
    }

    private void ShowStatus(string text, LyricsState state, string info, bool retry)
    {
        _key = "";
        _index = -2;
        _message.Text = text;
        _candidates.Children.Clear();
        _rtl = false;
        HideHeader();
        _info.Text = info;
        _retry.Visibility = retry ? Visibility.Visible : Visibility.Collapsed;
        _import.Visibility = retry && state.Status is LyricsStatus.NotFound or LyricsStatus.Error ? Visibility.Visible : Visibility.Collapsed;
        SetMode("message");
    }

    private void ShowCandidates(LyricsState state)
    {
        _candidates.Children.Clear();
        if (state.Candidates.Count == 0) return;
        _message.Text += "\nNot sure - is it one of these?";
        foreach (LyricsPossible p in state.Candidates.Take(2))
        {
            LyricsPossible pick = p;
            string label = (p.Artist.Length > 0 ? p.Title + " — " + p.Artist : p.Title) + "  (" + p.Source + ", " + p.Confidence + "%)";
            var text = new TextBlock { Text = label, FontSize = 11, Foreground = _fg, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 300 };
            var button = new Border
            {
                Child = text,
                Background = new SolidColorBrush(Color.FromArgb(0x38, 0x80, 0x80, 0x80)),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(9, 3, 9, 3),
                Margin = new Thickness(0, 2, 0, 0),
                Cursor = Cursors.Hand,
                ToolTip = "Use these lyrics for this track",
                Focusable = false,
            };
            button.MouseLeftButtonDown += (_, e) => e.Handled = true;
            button.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                PossibleChosen?.Invoke(pick);
            };
            _candidates.Children.Add(button);
        }
    }

    /// <summary>The lyrics in the chosen script. Converted once per (lyrics, script); switching back and forth reuses the answer.</summary>
    private LyricsState Display(LyricsState state)
    {
        LyricsScript want = Effective(state);
        if (ReferenceEquals(_convertedFor, state) && _convertedScript == want) return _converted;
        _convertedFor = state;
        _convertedScript = want;
        if (want == LyricsScript.Original)
        {
            _converted = state;
            return state;
        }

        IReadOnlyList<LyricLine> lines = state.Synced.Count == 0
            ? state.Synced
            : state.Synced.Select(l => new LyricLine(l.Time, Transliterator.ConvertLine(l.Text, _from, want))).ToList();
        _converted = state with { Synced = lines, Plain = Transliterator.Convert(state.Plain, _from, want) };
        return _converted;
    }

    /// <summary>The script actually used: a conversion that would change nothing (Urdu for Urdu, Roman for Roman) is the original.</summary>
    private LyricsScript Effective(LyricsState state)
    {
        if (!ReferenceEquals(_fromState, state))
        {
            _fromState = state;
            _from = ScriptDetector.Detect(SampleText(state));
        }

        return Script switch
        {
            LyricsScript.Urdu when _from is TextScript.Devanagari or TextScript.Gurmukhi or TextScript.RomanHindi => LyricsScript.Urdu,
            LyricsScript.Roman when _from is TextScript.Devanagari or TextScript.Gurmukhi or TextScript.Arabic => LyricsScript.Roman,
            _ => LyricsScript.Original,
        };
    }

    private static string SampleText(LyricsState state) =>
        state.HasSynced ? string.Join("\n", state.Synced.Take(60).Select(l => l.Text)) : state.Plain.Length > 3000 ? state.Plain[..3000] : state.Plain;

    private void ShowFound(LyricsState original, string key, TimeSpan position)
    {
        LyricsState state = Display(original);
        LyricsScript effective = _convertedScript;
        bool urdu = _from is TextScript.Devanagari or TextScript.Gurmukhi or TextScript.RomanHindi ? effective == LyricsScript.Urdu : _from == TextScript.Arabic && effective == LyricsScript.Original;
        ApplyTypography(urdu);

        // Header: the source, synced or plain, and the script buttons that make sense for these lyrics.
        string kind = original.HasSynced ? "Synced" : "Plain";
        _info.Text = (original.Source.Length > 0 ? original.Source + " · " : "") + kind;
        string tip = (original.Source.Length > 0 ? "Source: " + original.Source : "") + (original.Confidence > 0 ? " · match " + original.Confidence + "%" : "")
            + (original.Copyright.Length > 0 ? "\n" + original.Copyright : "") + (Transliterator.IsApproximate(_from, effective) ? "\nThis conversion is approximate." : "");
        _info.ToolTip = tip.Trim().Length > 0 ? tip.Trim() : null;
        bool toUrdu = _from is TextScript.Devanagari or TextScript.Gurmukhi or TextScript.RomanHindi;
        bool toRoman = _from is TextScript.Devanagari or TextScript.Gurmukhi or TextScript.Arabic;
        _original.Visibility = toUrdu || toRoman ? Visibility.Visible : Visibility.Collapsed;
        _urdu.Visibility = toUrdu ? Visibility.Visible : Visibility.Collapsed;
        _roman.Visibility = toRoman ? Visibility.Visible : Visibility.Collapsed;
        _retry.Visibility = Visibility.Visible;
        _import.Visibility = Visibility.Collapsed;
        Mark(_original, effective == LyricsScript.Original);
        Mark(_urdu, effective == LyricsScript.Urdu);
        Mark(_roman, effective == LyricsScript.Roman);

        if (state.HasSynced) ShowSynced(state, key, position);
        else ShowPlain(state, key);
        _copyright.Text = original.Copyright;
        _copyright.Visibility = original.Copyright.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyTypography(bool urdu)
    {
        int context = EffectiveContext;
        if (_rtl == urdu && _appliedUrdu == urdu && _appliedVersion == _styleVersion && _builtContext == context) return;
        _rtl = urdu;
        _appliedUrdu = urdu;
        _appliedVersion = _styleVersion;
        if (_builtContext != context) BuildLines(context);
        FlowDirection flow = urdu ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        double scale = urdu ? 1.3 : 1.0; // Nastaliq letters are small for their size and need height for their stacked marks
        double spacing = urdu ? Math.Max(1.75, _style.LineSpacing) : _style.LineSpacing;
        FontFamily family = urdu
            ? (_style.UrduFont.Length > 0 ? new FontFamily(_style.UrduFont) : UrduFont)
            : (_style.Font.Length > 0 ? new FontFamily(_style.Font) : new FontFamily("Segoe UI"));
        Brush current = LyricsStyle.Pick(_style.Color, _fg);
        Brush other = LyricsStyle.Pick(_style.OtherColor, _dim);

        void Set(TextBlock block, double size, FontWeight weight, Brush brush, double opacity, int lines)
        {
            block.FlowDirection = flow;
            block.FontFamily = family;
            block.FontStyle = _style.StyleValue;
            block.FontSize = size;
            block.FontWeight = weight;
            block.Foreground = brush;
            block.Opacity = opacity;
            block.TextAlignment = _style.AlignValue;
            block.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            block.LineHeight = size * spacing;
            block.MaxHeight = lines * size * spacing;
        }

        Set(_cur, _style.Size * scale, _style.WeightValue, current, 1, 2);
        foreach (TextBlock b in _before.Concat(_after)) Set(b, _style.Size * 0.8 * scale, FontWeights.Normal, other, _style.OtherOpacity, 1);

        _plain.FlowDirection = flow;
        _plain.FontFamily = family;
        _plain.FontStyle = _style.StyleValue;
        _plain.FontSize = _style.Size * 0.83 * scale;
        _plain.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        _plain.LineHeight = _style.Size * 0.83 * scale * (urdu ? Math.Max(1.75, spacing) : spacing * 1.05);
        _plain.TextAlignment = urdu && _style.Align == "center" ? TextAlignment.Center : _style.Align == "center" ? TextAlignment.Left : _style.AlignValue;
        _plain.Foreground = current;
        System.Windows.Media.Effects.Effect? shadow = _style.Shadow ? new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 1, BlurRadius = 4, Opacity = 0.75, Color = Colors.Black } : null;
        _synced.Effect = shadow;
        _plainStack.Effect = shadow;
        _index = -2; // lines are re-set with the new fonts
    }

    private void ShowPlain(LyricsState state, string key)
    {
        if (_key != key || Mode != "plain" || _plain.Text != state.Plain)
        {
            _plain.Text = state.Plain;
            _scroll.ScrollToTop();
        }

        _key = key;
        _index = -2;
        SetMode("plain");
    }

    private void ShowSynced(LyricsState state, string key, TimeSpan position)
    {
        int index = LrcParser.IndexAt(state.Synced, position);
        bool changed = _key != key || _index != index || Mode != "synced";
        _key = key;
        SetMode("synced");
        if (!changed) return;

        bool firstShow = _index == -2;
        _index = index;
        string TextAt(int i) => i >= 0 && i < state.Synced.Count ? (state.Synced[i].Text.Length > 0 ? state.Synced[i].Text : "♪") : "";
        for (int i = 0; i < _before.Count; i++) _before[i].Text = TextAt(index - (_before.Count - i));
        _cur.Text = index >= 0 ? TextAt(index) : "♪";
        for (int i = 0; i < _after.Count; i++) _after[i].Text = TextAt(index + 1 + i);
        if (!firstShow && _style.Animate && SystemParameters.ClientAreaAnimation)
        {
            _cur.BeginAnimation(OpacityProperty, new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
    }
}
