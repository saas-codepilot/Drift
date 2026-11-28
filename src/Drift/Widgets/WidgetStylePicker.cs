using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Drift.Widgets;

/// <summary>
/// The centered popup of one widget type: a scrollable grid of every style with a live preview each, a larger preview of the chosen style, and Add Widget, Customize and Close.
/// It only reports what the user chose; the Widget Studio adds the widget.
/// </summary>
internal sealed class WidgetStylePicker : Window
{
    private const double TileMinWidth = 170, TileHeight = 132, TilePreviewHeight = 78;

    public event Action<WidgetPreset, bool>? Chosen;

    public event Action<string>? FavouriteToggled;

    private readonly WidgetTypeInfo _type;
    private readonly string _theme;
    private readonly HashSet<string> _matchKeys;
    private readonly List<WidgetHost> _hosts = new();
    private readonly Dictionary<string, Border> _tiles = new();
    private readonly Dictionary<string, Button> _stars = new();
    private readonly System.Windows.Threading.DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Border _bigHolder = new() { Width = 280, Height = 120 };
    private readonly TextBlock _selName = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _selNote = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
    private readonly TextBlock _selShape = new() { FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
    private WidgetHost? _bigHost;
    private IReadOnlyCollection<string> _favourites;

    /// <summary>The style that is currently chosen in the popup.</summary>
    public WidgetPreset Selected { get; private set; }

    public WidgetStylePicker(WidgetTypeInfo type, IReadOnlyList<WidgetPreset> highlighted, string theme, IReadOnlyCollection<string> favourites)
    {
        AccessibleNames.Watch(this); // names for screen readers, also for controls added later
        _type = type;
        _theme = theme;
        _favourites = favourites.ToList();
        _matchKeys = highlighted.Select(p => p.Key).ToHashSet();
        Selected = highlighted.Count > 0 ? highlighted[0] : type.Representative;

        Title = type.PopupTitle;
        ThemeManager.Attach(this);
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        Width = 940;
        Height = 700;
        Loaded += (_, _) =>
        {
            if (Owner is { } o)
            {
                Width = Math.Clamp(o.ActualWidth * 0.82, 640, 980);
                Height = Math.Clamp(o.ActualHeight * 0.86, 480, 760);
                Left = o.Left + (o.ActualWidth - Width) / 2;
                Top = o.Top + (o.ActualHeight - Height) / 2;
            }

            _timer.Start();
            if (_tiles.TryGetValue(Selected.Key, out Border? t)) t.BringIntoView();
        };
        Closed += (_, _) => _timer.Stop();
        _timer.Tick += (_, _) =>
        {
            foreach (WidgetHost h in _hosts) h.TickNow();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Close();
            }
        };

        // Header
        var title = new TextBlock { Text = type.PopupTitle, FontSize = 20, FontWeight = FontWeights.SemiBold };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        var subtitle = new TextBlock { Text = type.CountText + ". Click a style to preview it; double-click to add it.", FontSize = 12, Margin = new Thickness(0, 2, 0, 0) };
        subtitle.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var close = new Button { Content = "✕", Width = 34, Height = 30, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Top, ToolTip = "Close (Esc)", Cursor = Cursors.Hand };
        close.Click += (_, _) => Close();
        System.Windows.Automation.AutomationProperties.SetName(close, "Close");
        var header = new Grid { Margin = new Thickness(22, 18, 18, 10) };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(new StackPanel { Children = { title, subtitle } });
        Grid.SetColumn(close, 1);
        header.Children.Add(close);
        header.MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is not Button && e.ButtonState == MouseButtonState.Pressed) DragMove();
        };

        // Style grid (scrolls inside the popup)
        var grid = new ResponsiveGrid { MinItemWidth = TileMinWidth, ItemHeight = TileHeight, Gap = 12 };
        foreach (WidgetPreset p in type.Styles) grid.Children.Add(Tile(p));
        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = grid,
            Margin = new Thickness(22, 0, 14, 0),
            Padding = new Thickness(2, 2, 10, 2),
        };

        // Footer: large preview, the chosen style, actions
        _selName.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        _selNote.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        _selShape.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var add = new Button { Content = "Add Widget", Padding = new Thickness(18, 7, 18, 7), Margin = new Thickness(0, 0, 8, 0), FontWeight = FontWeights.SemiBold, Cursor = Cursors.Hand, ToolTip = "Adds the chosen style to your layout and closes this window", IsDefault = true };
        add.SetResourceReference(BackgroundProperty, "AccentFill");
        add.SetResourceReference(ForegroundProperty, "AccentText");
        var customize = new Button { Content = "Customize", Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand, ToolTip = "Adds it and jumps to its settings" };
        var closeBottom = new Button { Content = "Close", Padding = new Thickness(16, 7, 16, 7), Cursor = Cursors.Hand };
        add.Click += (_, _) => Choose(false);
        customize.Click += (_, _) => Choose(true);
        closeBottom.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0), Children = { add, customize, closeBottom } };
        var details = new StackPanel { Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { _selName, _selNote, _selShape, buttons } };
        var footer = new Grid { Margin = new Thickness(22, 12, 22, 18) };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition());
        footer.Children.Add(_bigHolder);
        Grid.SetColumn(details, 1);
        footer.Children.Add(details);
        var footerLine = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Top, Opacity = 0.6 };
        footerLine.SetResourceReference(Border.BackgroundProperty, "Line");
        var footerHolder = new Grid { Children = { footerLine, footer } };

        var body = new Grid();
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition());
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(header, 0);
        Grid.SetRow(scroll, 1);
        Grid.SetRow(footerHolder, 2);
        body.Children.Add(header);
        body.Children.Add(scroll);
        body.Children.Add(footerHolder);

        // Frosted surface: an opaque base so the popup never shows the desktop through it, with the glass fill and rim on top.
        var baseLayer = new Border { CornerRadius = new CornerRadius(16) };
        baseLayer.SetResourceReference(Border.BackgroundProperty, "Panel");
        var glassLayer = new Border { CornerRadius = new CornerRadius(16), IsHitTestVisible = false, BorderThickness = new Thickness(1) };
        glassLayer.SetResourceReference(Border.BackgroundProperty, "GlassFill");
        glassLayer.SetResourceReference(Border.BorderBrushProperty, "GlassRim");
        var surface = new Grid
        {
            Margin = new Thickness(26),
            Effect = new DropShadowEffect { BlurRadius = 28, ShadowDepth = 6, Direction = 270, Opacity = 0.5, Color = Colors.Black },
            Children = { baseLayer, glassLayer, body },
        };
        Content = surface;

        UpdateSelection();
    }

    /// <summary>Redraws the stars after the favourites changed.</summary>
    public void SetFavourites(IReadOnlyCollection<string> favourites)
    {
        _favourites = favourites.ToList();
        foreach ((string key, Button star) in _stars) DrawStar(star, key);
    }

    private void DrawStar(Button star, string key)
    {
        bool fav = _favourites.Contains(key);
        star.Content = fav ? "★" : "☆";
        star.ToolTip = fav ? "Remove from favourites" : "Add to favourites";
    }

    private void Choose(bool customize)
    {
        Chosen?.Invoke(Selected, customize);
        Close();
    }

    private UIElement Tile(WidgetPreset p)
    {
        Border chip = PresetPreview.Chip(p, _theme, TilePreviewHeight, _hosts);
        var name = new TextBlock { Text = p.StyleName, FontSize = 12.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, ToolTip = p.StyleName };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        var star = new Button
        {
            FontSize = 14,
            Padding = new Thickness(4, 0, 4, 1),
            MinWidth = 0,
            MinHeight = 0,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
        };
        star.SetResourceReference(ForegroundProperty, "Accent");
        _stars[p.Key] = star;
        DrawStar(star, p.Key);
        star.Click += (_, e) =>
        {
            e.Handled = true;
            FavouriteToggled?.Invoke(p.Key);
        };
        var row = new Grid { Margin = new Thickness(2, 6, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(name);
        Grid.SetColumn(star, 1);
        row.Children.Add(star);

        var tile = new Border
        {
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(7),
            Cursor = Cursors.Hand,
            Focusable = true,
            Background = Brushes.Transparent,
            Child = new StackPanel { Children = { chip, row } },
            ToolTip = p.StyleNote.Length > 0 ? p.StyleName + ": " + p.StyleNote : p.StyleName,
        };
        System.Windows.Automation.AutomationProperties.SetName(tile, p.StyleName);
        _tiles[p.Key] = tile;
        tile.MouseEnter += (_, _) => StyleTile(tile, p, true);
        tile.MouseLeave += (_, _) => StyleTile(tile, p, false);
        tile.MouseLeftButtonUp += (_, _) => Select(p);
        tile.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2)
            {
                Select(p);
                Choose(false);
            }
        };
        tile.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Space)
            {
                e.Handled = true;
                Select(p);
            }
        };
        StyleTile(tile, p, false);
        return tile;
    }

    private void StyleTile(Border tile, WidgetPreset p, bool hot)
    {
        bool selected = p.Key == Selected.Key;
        tile.SetResourceReference(Border.BorderBrushProperty, selected ? "Accent" : hot ? "GlassRimHover" : _matchKeys.Contains(p.Key) ? "Warn" : "GlassRim");
        tile.BorderThickness = new Thickness(selected ? 2 : 1);
        tile.SetResourceReference(Border.BackgroundProperty, selected || hot ? "GlassFill" : "CardGlassFill");
        tile.Effect = selected ? new DropShadowEffect { BlurRadius = 16, ShadowDepth = 0, Opacity = 0.55, Color = Color.FromRgb(0x3F, 0x8C, 0xFF) } : null;
    }

    /// <summary>The keys of the styles shown in the popup (used by tests).</summary>
    internal IReadOnlyCollection<string> TileKeys => _tiles.Keys;

    internal void Select(WidgetPreset p)
    {
        Selected = p;
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        foreach (WidgetPreset p in _type.Styles)
        {
            if (_tiles.TryGetValue(p.Key, out Border? t)) StyleTile(t, p, t.IsMouseOver);
        }

        if (_bigHost is not null) _hosts.Remove(_bigHost);
        Border big = PresetPreview.Chip(Selected, _theme, 120, _hosts, 280);
        _bigHost = (big.Child as Viewbox)?.Child as WidgetHost;
        _bigHolder.Child = big;
        _selName.Text = Selected.StyleName;
        _selNote.Text = Selected.StyleNote.Length > 0 ? Selected.StyleNote : _type.Description;
        _selShape.Text = Selected.Shape;
    }
}
