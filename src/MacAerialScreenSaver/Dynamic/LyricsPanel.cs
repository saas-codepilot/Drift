using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MacAerialScreenSaver.Dynamic;

/// <summary>
/// The lyrics area of the expanded Island. Synchronised lyrics show the previous, current and next line and follow the playback position;
/// plain lyrics show in a panel that scrolls with the mouse wheel; everything else shows one short, honest message.
/// It only ever shows lyrics whose key matches the track playing now.
/// </summary>
internal sealed class LyricsPanel : Border
{
    public const double PanelHeight = 92;

    private readonly TextBlock _prev, _cur, _next, _message, _plain;
    private readonly StackPanel _synced;
    private readonly ScrollViewer _scroll;
    private string _key = "";
    private int _index = -2;

    public LyricsPanel(Brush fg, Brush dim)
    {
        Height = PanelHeight;
        CornerRadius = new CornerRadius(14);
        Padding = new Thickness(12, 6, 12, 6);
        ClipToBounds = true;
        Background = new SolidColorBrush(Color.FromArgb(0x26, 0x80, 0x80, 0x80));

        _prev = Line(dim, 12, FontWeights.Normal, 1);
        _cur = Line(fg, 15, FontWeights.SemiBold, 2);
        _next = Line(dim, 12, FontWeights.Normal, 1);
        _synced = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _prev, _cur, _next } };
        _plain = new TextBlock { Foreground = fg, FontSize = 12.5, LineHeight = 19, TextWrapping = TextWrapping.Wrap };
        _scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _plain,
            Focusable = false,
            ToolTip = "Scroll with the mouse wheel",
        };
        _message = new TextBlock { Foreground = dim, FontSize = 12, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        Child = new Grid { Children = { _synced, _scroll, _message } };
        ShowMessage("");
    }

    /// <summary>"synced", "plain" or "message" (for tests and the Studio).</summary>
    public string Mode { get; private set; } = "message";

    public string CurrentLine => _cur.Text;

    public string MessageText => _message.Text;

    public string PlainText => _plain.Text;

    private static TextBlock Line(Brush brush, double size, FontWeight weight, int maxLines) => new()
    {
        Foreground = brush,
        FontSize = size,
        FontWeight = weight,
        TextAlignment = TextAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
        TextTrimming = TextTrimming.CharacterEllipsis,
        MaxHeight = maxLines * size * 1.45,
    };

    private void SetMode(string mode)
    {
        Mode = mode;
        _synced.Visibility = mode == "synced" ? Visibility.Visible : Visibility.Collapsed;
        _scroll.Visibility = mode == "plain" ? Visibility.Visible : Visibility.Collapsed;
        _message.Visibility = mode == "message" ? Visibility.Visible : Visibility.Collapsed;
    }

    public void ShowMessage(string text)
    {
        _key = "";
        _index = -2;
        _message.Text = text;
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
            ShowMessage(state.Status == LyricsStatus.NotFound || state.Status == LyricsStatus.Idle ? "" : "Looking for lyrics…");
            return;
        }

        switch (state.Status)
        {
            case LyricsStatus.Loading:
                ShowMessage("Looking for lyrics…");
                return;
            case LyricsStatus.Instrumental:
                ShowMessage("Instrumental - no lyrics");
                return;
            case LyricsStatus.NotFound:
                ShowMessage(state.Message.Length > 0 ? state.Message : "No lyrics found for this track");
                return;
            case LyricsStatus.Error:
                ShowMessage((state.Message.Length > 0 ? state.Message : "Lyrics unavailable") + " - will try again");
                return;
            case LyricsStatus.Found when state.HasSynced:
                ShowSynced(state, currentKey, position);
                return;
            case LyricsStatus.Found when state.Plain.Length > 0:
                ShowPlain(state, currentKey);
                return;
            default:
                ShowMessage("");
                return;
        }
    }

    private void ShowPlain(LyricsState state, string key)
    {
        if (_key != key || Mode != "plain")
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
        _prev.Text = TextAt(index - 1);
        _cur.Text = index >= 0 ? TextAt(index) : "♪";
        _next.Text = TextAt(index + 1);
        if (!firstShow && SystemParameters.ClientAreaAnimation)
        {
            _cur.BeginAnimation(OpacityProperty, new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
    }
}
