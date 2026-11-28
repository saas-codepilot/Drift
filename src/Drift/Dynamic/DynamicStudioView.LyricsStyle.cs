using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Drift.Widgets;

using Drift.Appearance;

namespace Drift.Dynamic;

internal sealed partial class DynamicStudioView
{
    // ---- lyrics text style ----

    private CheckBox _autoHideLyricsCheck = new(), _cItalic = new();
    private Slider _cSize = new();
    private ComboBox _cFont = new(), _cWeight = new();
    private TextBox _cColor = new();
    private Border _cColorSwatch = new();
    private ComboBox _lFont = new(), _lUrduFont = new(), _lWeight = new(), _lAlign = new();
    private Slider _lSize = new(), _lSpacing = new(), _lContext = new(), _lOtherOpacity = new(), _lPanel = new();
    private CheckBox _lItalic = new(), _lShadow = new(), _lAnimate = new();
    private TextBox _lColor = new(), _lOtherColor = new();
    private Border _lColorSwatch = new(), _lOtherSwatch = new();
    private static string[]? s_fonts;

    private static string[] InstalledFonts() => s_fonts ??= System.Windows.Media.Fonts.SystemFontFamilies.Select(f => f.Source).Distinct().OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToArray();

    private ComboBox FontBox(Action<string> set)
    {
        var box = new ComboBox { MinWidth = 170, MaxDropDownHeight = 320 };
        box.Items.Add("Automatic");
        foreach (string f in InstalledFonts()) box.Items.Add(f);
        box.SelectionChanged += (_, _) =>
        {
            if (_loading || box.SelectedItem is not string name) return;
            set(box.SelectedIndex == 0 ? "" : name);
            Edited();
        };
        return box;
    }

    private static void SelectFont(ComboBox box, string value)
    {
        if (value.Length == 0) { box.SelectedIndex = 0; return; }
        int i = box.Items.IndexOf(value);
        if (i < 0) { box.Items.Insert(1, value); i = 1; } // a font from another computer keeps its name rather than silently resetting
        box.SelectedIndex = i;
    }

    private static TextBlock MutedLabel(string text)
    {
        var t = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return t;
    }

    private Panel ColourRow(string label, Action<string> set, out TextBox box, out Border swatch)
    {
        var row = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
        var name = new TextBlock { Text = label, Width = 124, VerticalAlignment = VerticalAlignment.Center };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var field = new ColorField("", "", allowEmpty: true);
        field.HexBox.ToolTip = "A colour such as #FFD166. Empty = automatic (follows the Island's colours).";
        field.HexBox.TextChanged += (_, _) =>
        {
            bool empty = field.HexBox.Text.Trim().Length == 0;
            bool ok = ColorMath.TryParse(field.HexBox.Text, out System.Windows.Media.Color c);
            if (_loading || !(ok || empty)) return;
            set(empty ? "" : ColorMath.ToHex(c));
            Edited();
        };
        var auto = SmallButton("Automatic", "Follow the Island's own text colours", () => field.HexBox.Text = "");
        row.Children.Add(name);
        row.Children.Add(field);
        row.Children.Add(auto);
        box = field.HexBox;
        swatch = field.Swatch;
        return row;
    }

    private void BuildLyricsTextControls(StackPanel root)
    {
        root.Children.Add(Section("Lyrics text"));
        root.Children.Add(Muted("Everything about how the lyrics look. Changes show at once in the preview below and in the Island."));

        Panel Labelled(string text, FrameworkElement control)
        {
            var row = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
            var name = new TextBlock { Text = text, Width = 124, VerticalAlignment = VerticalAlignment.Center };
            name.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            row.Children.Add(name);
            row.Children.Add(control);
            return row;
        }

        _lFont = FontBox(v => _s.LyricsText.Font = v);
        root.Children.Add(Labelled("Font", _lFont));
        _lUrduFont = FontBox(v => _s.LyricsText.UrduFont = v);
        root.Children.Add(Labelled("Urdu font", _lUrduFont));
        _lSize = SliderRow(root, "Size", LyricsStyle.MinSize, LyricsStyle.MaxSize, 1, v => _s.LyricsText.Size = v, v => (int)Math.Round(v) + " pt");
        _lWeight = new ComboBox { MinWidth = 140, Items = { "Light", "Normal", "Semibold", "Bold" } };
        _lWeight.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            _s.LyricsText.Weight = new[] { "light", "normal", "semibold", "bold" }[Math.Max(0, _lWeight.SelectedIndex)];
            Edited();
        };
        root.Children.Add(Labelled("Weight", _lWeight));
        _lItalic = Check("Italic", v => _s.LyricsText.Italic = v);
        root.Children.Add(_lItalic);
        _lAlign = new ComboBox { MinWidth = 140, Items = { "Left", "Centre", "Right" } };
        _lAlign.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            _s.LyricsText.Align = new[] { "left", "center", "right" }[Math.Max(0, _lAlign.SelectedIndex)];
            Edited();
        };
        root.Children.Add(Labelled("Alignment", _lAlign));
        _lSpacing = SliderRow(root, "Line spacing", LyricsStyle.MinSpacing, LyricsStyle.MaxSpacing, 0.05, v => _s.LyricsText.LineSpacing = v, v => v.ToString("0.00") + "x");
        _lContext = SliderRow(root, "Lines around", 0, LyricsStyle.MaxContext, 1, v => _s.LyricsText.ContextLines = (int)Math.Round(v), v => ((int)Math.Round(v)).ToString());
        root.Children.Add(ColourRow("Current line colour", v => _s.LyricsText.Color = v, out _lColor, out _lColorSwatch));
        root.Children.Add(ColourRow("Other lines colour", v => _s.LyricsText.OtherColor = v, out _lOtherColor, out _lOtherSwatch));
        _lOtherOpacity = SliderRow(root, "Other lines opacity", 0.2, 1, 0.05, v => _s.LyricsText.OtherOpacity = v, v => (int)Math.Round(v * 100) + "%");
        _lShadow = Check("Soft shadow behind the text", v => _s.LyricsText.Shadow = v);
        root.Children.Add(_lShadow);
        _lAnimate = Check("Fade the line in when it changes", v => _s.LyricsText.Animate = v);
        root.Children.Add(_lAnimate);
        _lPanel = SliderRow(root, "Panel background", 0, LyricsStyle.MaxPanelOpacity, 0.05, v => _s.LyricsText.PanelOpacity = v, v => (int)Math.Round(v * 100 / LyricsStyle.MaxPanelOpacity) + "%");
        root.Children.Add(Muted("How many lines show around the current one is limited by the lyrics height (set under Look), and the Island's collapsed pill always shows one line."));

        var reset = SmallButton("Reset lyrics text", "Back to the standard look", () =>
        {
            _s.LyricsText = new LyricsStyle();
            LoadControls();
            Edited();
        });
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        root.Children.Add(reset);

        var fg = TryFindResource("Text") as Brush ?? Brushes.White;
        var dim = TryFindResource("Muted") as Brush ?? Brushes.Gray;
        _stylePreview = new LyricsPanel(fg, dim, _s.LyricsText, _s.LyricsHeight) { Margin = new Thickness(0, 8, 0, 8), HorizontalAlignment = HorizontalAlignment.Stretch };
        root.Children.Add(Muted("Preview (sample words, not a real song):"));
        root.Children.Add(_stylePreview);
    }

    private void LoadLyricsText()
    {
        LyricsStyle t = _s.LyricsText;
        SelectFont(_lFont, t.Font);
        SelectFont(_lUrduFont, t.UrduFont);
        _lSize.Value = t.Size;
        _lWeight.SelectedIndex = Math.Max(0, Array.IndexOf(new[] { "light", "normal", "semibold", "bold" }, t.Weight));
        _lItalic.IsChecked = t.Italic;
        _lAlign.SelectedIndex = Math.Max(0, Array.IndexOf(new[] { "left", "center", "right" }, t.Align));
        _lSpacing.Value = t.LineSpacing;
        _lContext.Value = t.ContextLines;
        _lColor.Text = t.Color;
        _lOtherColor.Text = t.OtherColor;
        _lOtherOpacity.Value = t.OtherOpacity;
        _lShadow.IsChecked = t.Shadow;
        _lAnimate.IsChecked = t.Animate;
        _lPanel.Value = t.PanelOpacity;
        RefreshStylePreview();
    }

    private static readonly string[] SampleWords =
    {
        "Sample line one", "Sample line two", "Sample line three", "This line is being sung", "Sample line five", "Sample line six", "Sample line seven",
    };

    private void RefreshStylePreview()
    {
        if (_stylePreview is null) return;
        var lines = SampleWords.Select((w, i) => new LyricLine(TimeSpan.FromSeconds(i * 10), w)).ToList();
        _stylePreview.TextStyle = _s.LyricsText;
        _stylePreview.SetBodyHeight(_s.LyricsHeight);
        _stylePreview.Show(new LyricsState(LyricsStatus.Found, "style-preview", lines, "", "", "SAMPLE - style preview"), "style-preview", TimeSpan.FromSeconds(32));
    }

    private void Edited()
    {
        bool wasLoading = _loading;
        _loading = true;
        _artTheme.IsChecked = _s.ArtworkThemeActive; // a gradient picked by hand turns the artwork theme off
        _loading = wasLoading;
        _preview.Restyle();
        RefreshStylePreview();
        DesktopIslandController.Shared.Window?.Refresh();
        MarkSwatches();
        QueueSave();
    }
}
