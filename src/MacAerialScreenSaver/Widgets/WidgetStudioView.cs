using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace MacAerialScreenSaver.Widgets;

/// <summary>
/// The Widget Studio tab: a stage that shows the widgets exactly as the screen saver draws them (same <see cref="WidgetVisual"/>),
/// drag-and-drop and corner-resize on the stage, snapping guides, a property panel, layout profiles, per-monitor layouts,
/// Clean Mode and undo/redo. Every change is saved to widgets.json at once. The video player is not part of this view.
/// </summary>
internal sealed class WidgetStudioView : UserControl
{
    private enum Drag { None, Move, Resize }

    private readonly SettingsHistory _history = new();
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private readonly WidgetHost _host = new();
    private readonly Grid _stage = new() { ClipToBounds = true, Focusable = true, FocusVisualStyle = null };
    private readonly Canvas _overlay = new() { IsHitTestVisible = false };
    private readonly Rectangle _selection = new() { Stroke = new SolidColorBrush(Color.FromRgb(0x4F, 0xA8, 0xFF)), StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 4, 3 }, Visibility = Visibility.Collapsed };
    private readonly Rectangle[] _handles = new Rectangle[4];
    private readonly Line _guideV = new() { Stroke = new SolidColorBrush(Color.FromRgb(0xFF, 0x5A, 0x8A)), StrokeThickness = 1, Visibility = Visibility.Collapsed };
    private readonly Line _guideH = new() { Stroke = new SolidColorBrush(Color.FromRgb(0xFF, 0x5A, 0x8A)), StrokeThickness = 1, Visibility = Visibility.Collapsed };
    private readonly Grid _stageArea = new();
    private TextBlock? _selectedHeader;
    private Grid _root = null!;
    private ColumnDefinition _leftCol = null!, _rightCol = null!;
    private ContentControl? _leftPanel, _rightPanel;
    private GridSplitter? _splitLeft, _splitRight;
    private CheckBox? _showGallery, _showInspector;
    private ScrollViewer? _inspectorScroll;
    private readonly TextBlock _inspectorTitle = new();
    private readonly TextBlock _inspectorSub = new();
    private double _leftWanted = StudioLayout.LeftDefault, _rightWanted = StudioLayout.RightDefault;
    private bool _leftShown = true, _rightShown = true;
    private WidgetTray? _tray;
    private readonly StackPanel _props = new();
    private readonly ListBox _list = new() { MaxHeight = 150 };
    private readonly ComboBox _layoutBox = new();
    private readonly TextBox _layoutName = new();
    private readonly StackPanel _monitorRows = new();
    private readonly CheckBox _clean = new() { Content = "Clean Mode: hide all widgets on the screen saver (video only)" };
    private readonly Border _banner = new() { Padding = new Thickness(12, 8, 12, 8), CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 0, 8) };
    private readonly TextBlock _bannerText = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly Button _undo = new() { Content = "Undo", ToolTip = "Ctrl+Z" };
    private readonly Button _redo = new() { Content = "Redo", ToolTip = "Ctrl+Y" };
    private readonly List<Action<WidgetConfig>> _sync = new();
    private readonly List<(FrameworkElement Control, Func<WidgetConfig, bool> Enabled)> _enable = new();
    private readonly Dictionary<FrameworkElement, TextBlock> _labels = new();
    private readonly List<(TextBlock Header, Func<WidgetConfig, bool> Visible)> _headers = new();

    private WidgetSettings _s;
    private IReadOnlyList<MonitorInfo> _monitors;
    private int _stageMonitor;
    private string _layoutId;
    private string? _selectedId;
    private bool _loading;
    private Drag _drag = Drag.None;
    private ResizeHandle _handle;
    private Point _dragStart;
    private RectF _rectStart;
    private bool _dragChanged;

    /// <summary>Asks the settings window to save and run the real screen saver.</summary>
    public event Action? TestRequested;

    public WidgetStudioView()
    {
        _s = WidgetStore.Load();
        _monitors = MonitorHelper.GetMonitors();
        _stageMonitor = Math.Max(0, _monitors.ToList().FindIndex(m => m.IsPrimary));
        _layoutId = _s.ActiveLayoutId;
        _selectedId = CurrentLayout.Widgets.OrderByDescending(w => w.ZIndex).FirstOrDefault()?.Id;

        BuildUi();
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            SaveNow();
        };
        Unloaded += (_, _) => Flush();
        RefreshAll(true);
    }

    private WidgetLayout CurrentLayout => _s.Layouts.FirstOrDefault(l => l.Id == _layoutId) ?? _s.ActiveLayout;

    private WidgetConfig? Selected => CurrentLayout.Widgets.FirstOrDefault(w => w.Id == _selectedId);

    /// <summary>Writes any pending change to disk now (called before the screen saver is started for a test).</summary>
    public void Flush()
    {
        if (_saveTimer.IsEnabled)
        {
            _saveTimer.Stop();
            SaveNow();
        }
    }

    // ---------------------------------------------------------------- UI

    private void BuildUi()
    {
        // Three panels: gallery (left), a large live preview (centre) and the inspector of the selected widget (right).
        // The splitters resize them, the toggle buttons hide the side panels, and StudioLayout keeps the preview wide enough when the window is small.
        _root = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        _leftCol = new ColumnDefinition { Width = new GridLength(StudioLayout.LeftDefault), MinWidth = StudioLayout.LeftMin };
        _rightCol = new ColumnDefinition { Width = new GridLength(StudioLayout.RightDefault), MinWidth = StudioLayout.RightMin };
        _root.ColumnDefinitions.Add(_leftCol);
        _root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 200 });
        _root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _root.ColumnDefinitions.Add(_rightCol);

        // ---- left: the gallery ----
        var trayLabel = new TextBlock { Text = "Widget gallery", FontWeight = FontWeights.SemiBold, FontSize = 15 };
        var traySub = new TextBlock { Text = "Click a widget type to choose a style.", FontSize = 11.5, Margin = new Thickness(0, 2, 0, 8), TextWrapping = TextWrapping.Wrap };
        traySub.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var tray = new WidgetTray();
        _tray = tray;
        tray.SetLists(_s.Favourites, _s.Recent);
        tray.FavouriteToggled += key =>
        {
            Edit(null, () => LayoutTransfer.ToggleFavourite(_s, key));
            tray.SetLists(_s.Favourites, _s.Recent);
        };
        tray.Chosen += (preset, _) =>
        {
            // The popup closes itself; the new widget is selected and its settings open in the inspector.
            WidgetConfig created = preset.Create();
            WidgetThemes.Apply(created, _s.DefaultTheme);
            Edit(null, () =>
            {
                _selectedId = LayoutOps.AddConfigured(CurrentLayout, created).Id;
                LayoutTransfer.RecordRecent(_s, preset.Key);
            });
            tray.SetLists(_s.Favourites, _s.Recent);
            Dispatcher.BeginInvoke(new Action(ShowInspector), System.Windows.Threading.DispatcherPriority.Loaded);
        };
        var themeLabel = new TextBlock { Text = "Theme for new widgets", Margin = new Thickness(0, 0, 0, 3) };
        var themeBox = new ComboBox { Margin = new Thickness(0, 0, 0, 8) };
        foreach (WidgetTheme th in WidgetThemes.All) themeBox.Items.Add(new ComboBoxItem { Content = th.Name, Tag = th.Id, ToolTip = th.Description });
        themeBox.SelectedItem = themeBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == _s.DefaultTheme) ?? themeBox.Items[0];
        tray.SetTheme(_s.DefaultTheme);
        themeBox.SelectionChanged += (_, _) =>
        {
            if (themeBox.SelectedItem is not ComboBoxItem { Tag: string id } || id == _s.DefaultTheme) return;
            Edit(null, () => _s.DefaultTheme = id);
            tray.SetTheme(id);
        };
        var leftGrid = new Grid();
        leftGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        leftGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        leftGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        leftGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(trayLabel, 0);
        Grid.SetRow(traySub, 1);
        var themeRow = new StackPanel { Children = { themeLabel, themeBox } };
        Grid.SetRow(themeRow, 2);
        Grid.SetRow(tray, 3);
        leftGrid.Children.Add(trayLabel);
        leftGrid.Children.Add(traySub);
        leftGrid.Children.Add(themeRow);
        leftGrid.Children.Add(tray);
        _leftPanel = SidePanel(leftGrid);
        Grid.SetColumn(_leftPanel, 0);
        _root.Children.Add(_leftPanel);

        _splitLeft = Splitter();
        Grid.SetColumn(_splitLeft, 1);
        _root.Children.Add(_splitLeft);

        // ---- centre: banner, toolbar, the large preview ----
        var centre = new Grid { Margin = new Thickness(2, 0, 2, 0) };
        centre.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        centre.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        centre.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        centre.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var bannerRow = new DockPanel();
        var bannerButton = new Button { Content = "Show widgets on the screen saver", Margin = new Thickness(12, 0, 0, 0), Padding = new Thickness(12, 4, 12, 4) };
        bannerButton.Click += (_, _) => SetClean(false);
        DockPanel.SetDock(bannerButton, Dock.Right);
        bannerRow.Children.Add(bannerButton);
        bannerRow.Children.Add(_bannerText);
        _banner.Child = bannerRow;
        _banner.Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xB0, 0x20));
        Grid.SetRow(_banner, 0);
        centre.Children.Add(_banner);

        var toolbar = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        var previewTitle = new TextBlock { Text = "Live preview", FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 18, 4) };
        _undo.Click += (_, _) => DoUndo();
        _redo.Click += (_, _) => DoRedo();
        _undo.Content = "\u21B6  Undo";
        _redo.Content = "\u21B7  Redo";
        var test = new Button { Content = "\u25B6  Test on screen saver", ToolTip = "Saves everything and starts the real screen saver with your widgets over the video. Move the mouse to stop it." };
        if (TryFindResource("PrimaryButton") is Style primary) test.Style = primary;
        test.Click += (_, _) =>
        {
            Flush();
            TestRequested?.Invoke();
        };
        _showGallery = new CheckBox { Content = "Gallery", IsChecked = true, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Show or hide the gallery panel" };
        _showInspector = new CheckBox { Content = "Inspector", IsChecked = true, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Show or hide the settings panel" };
        if (TryFindResource("ChipCheck") is Style chipCheck)
        {
            _showGallery.Style = chipCheck;
            _showInspector.Style = chipCheck;
        }

        _showGallery.Click += (_, _) => { _leftShown = _showGallery.IsChecked == true; ApplyPanels(); };
        _showInspector.Click += (_, _) => { _rightShown = _showInspector.IsChecked == true; ApplyPanels(); };
        toolbar.Children.Add(previewTitle);
        foreach (UIElement e in new UIElement[] { _undo, _redo, test, _showGallery, _showInspector })
        {
            if (e is FrameworkElement fe) fe.Margin = e == test ? new Thickness(6, 0, 14, 4) : new Thickness(0, 0, 8, 4);
            toolbar.Children.Add(e);
        }

        Grid.SetRow(toolbar, 1);
        centre.Children.Add(toolbar);

        _stage.Background = Brushes.Transparent;
        _stage.Children.Add(_host);
        _overlay.Children.Add(_selection);
        for (int i = 0; i < _handles.Length; i++)
        {
            _handles[i] = new Rectangle { Width = 10, Height = 10, Fill = Brushes.White, Stroke = new SolidColorBrush(Color.FromRgb(0x4F, 0xA8, 0xFF)), StrokeThickness = 1.5, Visibility = Visibility.Collapsed };
            _overlay.Children.Add(_handles[i]);
        }

        _overlay.Children.Add(_guideV);
        _overlay.Children.Add(_guideH);
        _stage.Children.Add(_overlay);
        _stage.MouseLeftButtonDown += OnStageDown;
        _stage.MouseMove += OnStageMove;
        _stage.MouseLeftButtonUp += OnStageUp;
        _stage.KeyDown += OnStageKey;

        // The sample backdrop is on the rounded frame (a Border does not round-clip its child), so the preview has soft corners, a rim and a shadow.
        var frame = new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Background = new LinearGradientBrush(Color.FromRgb(0x12, 0x2A, 0x4A), Color.FromRgb(0x2B, 0x6E, 0x7F), 60),
            Child = _stage,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 30, ShadowDepth = 6, Opacity = 0.5, Color = Colors.Black },
        };
        _stageArea.Children.Add(frame);
        _stageArea.SizeChanged += (_, _) => FitStage();
        IsVisibleChanged += (_, _) => Dispatcher.BeginInvoke(new Action(FitStage), System.Windows.Threading.DispatcherPriority.Loaded);
        Loaded += (_, _) => FitStage();
        Grid.SetRow(_stageArea, 2);
        centre.Children.Add(_stageArea);

        // One line, so the preview keeps the height; the full text is in the tooltip.
        const string hintText = "Drag a widget to move it, drag a corner to resize it (pink lines show snapping). Arrow keys nudge it; Delete removes it. The backdrop is only a sample picture, not your video. Changes are saved at once (Cancel does not undo them; use Undo).";
        var hint = new TextBlock
        {
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 6, 0, 0),
            FontSize = 11.5,
            Text = "Drag to move, drag a corner to resize, arrow keys nudge, Delete removes. Hover for details.",
            ToolTip = hintText,
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        Grid.SetRow(hint, 3);
        centre.Children.Add(hint);
        Grid.SetColumn(centre, 2);
        _root.Children.Add(centre);

        _splitRight = Splitter();
        Grid.SetColumn(_splitRight, 3);
        _root.Children.Add(_splitRight);

        // ---- right: the inspector of the selected widget ----
        _inspectorTitle.FontSize = 17;
        _inspectorTitle.FontWeight = FontWeights.SemiBold;
        _inspectorTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        _inspectorSub.FontSize = 11.5;
        _inspectorSub.TextWrapping = TextWrapping.Wrap;
        _inspectorSub.Margin = new Thickness(0, 2, 0, 6);
        _inspectorSub.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        _inspectorScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _props, Padding = new Thickness(0, 0, 8, 0) };
        var rightGrid = new Grid();
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(_inspectorTitle, 0);
        Grid.SetRow(_inspectorSub, 1);
        Grid.SetRow(_inspectorScroll, 2);
        rightGrid.Children.Add(_inspectorTitle);
        rightGrid.Children.Add(_inspectorSub);
        rightGrid.Children.Add(_inspectorScroll);
        _rightPanel = SidePanel(rightGrid);
        Grid.SetColumn(_rightPanel, 4);
        _root.Children.Add(_rightPanel);

        _root.SizeChanged += (_, _) => ApplyPanels();
        BuildPanel();
        Content = _root;
        ApplyPanels();
    }

    private ContentControl SidePanel(UIElement content)
    {
        // The same glass surface as the rest of the app (plain padding when no theme is loaded, as in unit tests).
        var panel = new ContentControl { Padding = new Thickness(14, 12, 14, 12), Content = content, VerticalAlignment = VerticalAlignment.Stretch };
        if (TryFindResource("GlassPanel") is Style glass) panel.Style = glass;
        return panel;
    }

    private GridSplitter Splitter()
    {
        var splitter = new GridSplitter
        {
            Width = StudioLayout.SplitterWidth,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            ResizeDirection = GridResizeDirection.Columns,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            ShowsPreview = false,
            Background = Brushes.Transparent,
            Cursor = Cursors.SizeWE,
            ToolTip = "Drag to resize the panels",
            Focusable = false,
        };
        splitter.DragCompleted += (_, _) =>
        {
            // Remember what the user chose, so the panels return to it when the window grows again.
            if (_leftShown) _leftWanted = _leftCol.ActualWidth;
            if (_rightShown) _rightWanted = _rightCol.ActualWidth;
            ApplyPanels();
        };
        return splitter;
    }

    /// <summary>Sets the widths of the side panels from what the user chose and the room there is.</summary>
    private void ApplyPanels()
    {
        if (_root is null || _leftCol is null || _rightCol is null) return;
        (double l, double r) = StudioLayout.Fit(_root.ActualWidth, _leftWanted, _rightWanted, _leftShown, _rightShown);
        _leftCol.MinWidth = _leftShown ? StudioLayout.LeftMin : 0;
        _rightCol.MinWidth = _rightShown ? StudioLayout.RightMin : 0;
        if (Math.Abs(_leftCol.Width.Value - l) > 0.5 || !_leftCol.Width.IsAbsolute) _leftCol.Width = new GridLength(l);
        if (Math.Abs(_rightCol.Width.Value - r) > 0.5 || !_rightCol.Width.IsAbsolute) _rightCol.Width = new GridLength(r);
        Visibility left = _leftShown ? Visibility.Visible : Visibility.Collapsed, right = _rightShown ? Visibility.Visible : Visibility.Collapsed;
        if (_leftPanel is not null) _leftPanel.Visibility = left;
        if (_splitLeft is not null) _splitLeft.Visibility = left;
        if (_rightPanel is not null) _rightPanel.Visibility = right;
        if (_splitRight is not null) _splitRight.Visibility = right;
        if (_showGallery is not null) _showGallery.IsChecked = _leftShown;
        if (_showInspector is not null) _showInspector.IsChecked = _rightShown;
    }

    /// <summary>Makes sure the inspector is visible and shows the top of the selected widget's settings (after a widget was added).</summary>
    private void ShowInspector()
    {
        if (!_rightShown)
        {
            _rightShown = true;
            ApplyPanels();
        }

        _inspectorScroll?.ScrollToTop();
    }

    /// <summary>The name shown in the widget list and at the top of the inspector, for example "Flip clock" or "Weather (glass tiles)".</summary>
    internal static string WidgetLabel(WidgetConfig w) =>
        ClockStyles.Name(w.Kind, w.Style) + (w.Kind == WidgetKind.Clock && w.ShowDate ? " + date" : "")
        + (w.Variant.Length > 0 && w.Kind != WidgetKind.Clock ? " (" + (WidgetVariants.For(w.Kind).FirstOrDefault(v => v.Id == w.Variant)?.Name ?? w.Variant).ToLowerInvariant() + ")" : "");

    internal static (string Title, string Detail) InspectorText(WidgetConfig? w) => w is null
        ? ("No widget selected", "Choose a style from the gallery, or click a widget in the preview, to change its settings here.")
        : (WidgetLabel(w), "Settings of the selected widget. Changes appear in the preview at once.");

    private void UpdateInspectorTitle()
    {
        (string title, string detail) = InspectorText(Selected);
        _inspectorTitle.Text = title;
        _inspectorSub.Text = detail;
    }

    /// <summary>The size of the preview screen and of the three columns, for the layout check that runs on Windows.</summary>
    internal string LayoutReport() => $"preview {_stage.Width:0}x{_stage.Height:0}; gallery {_leftCol.ActualWidth:0}; inspector {_rightCol.ActualWidth:0}; total {_root.ActualWidth:0}";

    private void BuildPanel()
    {
        // layouts (moved into a section at the bottom of the inspector, so the selected widget's settings come first)
        int layoutFrom = _props.Children.Count;
        Header("Layout profile");
        _layoutBox.SelectionChanged += (_, _) =>
        {
            if (_loading || _layoutBox.SelectedItem is not ComboBoxItem { Tag: string id }) return;
            _layoutId = id;
            _selectedId = CurrentLayout.Widgets.OrderByDescending(w => w.ZIndex).FirstOrDefault()?.Id;
            RefreshAll(true);
        };
        _props.Children.Add(_layoutBox);
        _layoutName.Margin = new Thickness(0, 6, 0, 0);
        _layoutName.ToolTip = "Rename this layout (press Enter)";
        _layoutName.LostFocus += (_, _) => RenameLayout();
        _layoutName.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) RenameLayout();
        };
        _props.Children.Add(_layoutName);
        var layoutButtons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        layoutButtons.Children.Add(MakeButton("New", () =>
        {
            Edit(null, () => _layoutId = LayoutOps.NewLayout(_s, "Layout").Id);
            _selectedId = CurrentLayout.Widgets.FirstOrDefault()?.Id;
        }));
        layoutButtons.Children.Add(MakeButton("Duplicate", () => Edit(null, () => _layoutId = LayoutOps.DuplicateLayout(_s, _layoutId).Id)));
        layoutButtons.Children.Add(MakeButton("Delete", () =>
        {
            string old = _layoutId;
            Edit(null, () =>
            {
                if (LayoutOps.DeleteLayout(_s, old)) _layoutId = _s.ActiveLayoutId;
            });
        }));
        layoutButtons.Children.Add(MakeButton("Use as default", () => Edit(null, () => _s.ActiveLayoutId = _layoutId)));
        layoutButtons.Children.Add(MakeButton("Export...", ExportLayout));
        layoutButtons.Children.Add(MakeButton("Import...", ImportLayout));
        _props.Children.Add(layoutButtons);

        Header("Displays");
        _props.Children.Add(_monitorRows);
        var refresh = MakeButton("Refresh displays", () =>
        {
            _monitors = MonitorHelper.GetMonitors();
            _stageMonitor = Math.Min(_stageMonitor, _monitors.Count - 1);
            RefreshAll(true);
        });
        _props.Children.Add(refresh);

        _clean.Margin = new Thickness(0, 12, 0, 0);
        _clean.Click += (_, _) => SetClean(_clean.IsChecked == true);
        _props.Children.Add(_clean);
        var layoutPanel = new StackPanel();
        List<UIElement> layoutParts = _props.Children.Cast<UIElement>().Skip(layoutFrom).ToList();
        _props.Children.RemoveRange(layoutFrom, layoutParts.Count);
        foreach (UIElement part in layoutParts) layoutPanel.Children.Add(part);

        // widget list
        Header("Widgets in this layout");
        _list.SelectionChanged += (_, _) =>
        {
            if (_loading || _list.SelectedItem is not ListBoxItem { Tag: string id }) return;
            _selectedId = id;
            SyncProperties();
            UpdateSelectionVisuals();
        };
        _props.Children.Add(_list);
        var listButtons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        listButtons.Children.Add(MakeButton("Duplicate", () => Edit(null, () => _selectedId = LayoutLookup(LayoutOps.Duplicate(CurrentLayout, _selectedId ?? ""))?.Id ?? _selectedId)));
        listButtons.Children.Add(MakeButton("Remove", RemoveSelected));
        listButtons.Children.Add(MakeButton("Bring forward", () => Edit(null, () => LayoutOps.MoveZ(CurrentLayout, _selectedId ?? "", true))));
        listButtons.Children.Add(MakeButton("Send back", () => Edit(null, () => LayoutOps.MoveZ(CurrentLayout, _selectedId ?? "", false))));
        listButtons.Children.Add(MakeButton("Reset widget", () =>
        {
            if (Selected is { } w) Edit(null, () => LayoutOps.ResetWidget(w));
        }));
        _props.Children.Add(listButtons);

        // selected widget
        Header("Selected widget");
        AddCheck("Visible on the screen saver", w => w.Visible, (w, v) => w.Visible = v, always: true);
        AddCombo("Clock style", ClockStyles.All.Select(s => (ClockStyles.Name(s), s)).ToList(), w => w.Style, (w, v) => ClockStyles.ChangeStyle(w, v), w => w.Kind == WidgetKind.Clock);
        AddVariantCombo();
        AddCombo("Position", new[] { WidgetAnchor.Custom }.Concat(LayoutMath.Presets).Select(a => (LayoutMath.AnchorName(a), a)).ToList(), w => w.Anchor, (w, v) => LayoutOps.SetAnchor(w, v));
        AddSlider("Left", 0, 100, w => w.X * 100, (w, v) => MoveTo(w, x: v / 100), "0", "%");
        AddSlider("Top", 0, 100, w => w.Y * 100, (w, v) => MoveTo(w, y: v / 100), "0", "%");
        AddSlider("Width", 4, 100, w => w.W * 100, (w, v) => MoveTo(w, width: v / 100), "0", "%");
        AddSlider("Height", 3, 100, w => w.H * 100, (w, v) => MoveTo(w, height: v / 100), "0", "%");

        Header("Text");
        var fonts = Fonts.SystemFontFamilies.Select(f => f.Source).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        AddFontCombo(fonts);
        AddSlider("Font size", 12, 300, w => w.FontSize, (w, v) => w.FontSize = v, "0", " pt");
        AddCombo("Font weight", WidgetConfig.FontWeights.Select(f => (f, f)).ToList(), w => w.FontWeight, (w, v) => w.FontWeight = v);
        AddCheck("Italic", w => w.Italic, (w, v) => w.Italic = v);
        AddColor("Text colour", w => w.TextColor, (w, v) => w.TextColor = v);
        AddSlider("Opacity", 5, 100, w => w.Opacity * 100, (w, v) => w.Opacity = v / 100, "0", "%");
        AddSlider("Letter spacing", -5, 30, w => w.LetterSpacing, (w, v) => w.LetterSpacing = v, "0.0", "", w => w.Kind is WidgetKind.Clock or WidgetKind.Date);
        AddCombo("Alignment", new[] { WidgetAlign.Left, WidgetAlign.Center, WidgetAlign.Right }.Select(a => (a.ToString(), a)).ToList(), w => w.Alignment, (w, v) => w.Alignment = v);
        AddCheck("Shadow", w => w.Shadow, (w, v) => w.Shadow = v);

        Header("Time and date", w => w.Kind is WidgetKind.Clock or WidgetKind.Date or WidgetKind.WorldClock or WidgetKind.Sunrise or WidgetKind.Weather);
        AddCheck("24-hour clock", w => w.Use24Hour, (w, v) => w.Use24Hour = v, enabled: w => w.Kind is WidgetKind.Clock or WidgetKind.WorldClock or WidgetKind.Sunrise or WidgetKind.Weather);
        AddCheck("Show seconds", w => w.ShowSeconds, (w, v) => w.ShowSeconds = v, enabled: w => w.Kind is WidgetKind.Clock or WidgetKind.WorldClock);
        AddCheck("Show the date with the clock", w => w.ShowDate, (w, v) => w.ShowDate = v, enabled: w => w.Kind == WidgetKind.Clock);
        AddCheck("Show weekday", w => w.ShowWeekday, (w, v) => w.ShowWeekday = v, enabled: w => w.Kind is WidgetKind.Clock or WidgetKind.Date or WidgetKind.WorldClock);
        var now = DateTime.Now;
        AddCombo("Date format", ClockFormatter.DateFormats.Select(kv => (kv.Key + "  -  " + now.ToString(kv.Value, System.Globalization.CultureInfo.CurrentCulture), kv.Key)).ToList(), w => w.DateFormat, (w, v) => w.DateFormat = v, w => w.Kind is WidgetKind.Clock or WidgetKind.Date);

        BuildDataSettings();

        Header("Theme and glass");
        var themeItems = new List<(string Text, string Value)> { ("Custom (no theme)", "") };
        themeItems.AddRange(WidgetThemes.All.Select(th => (th.Name, th.Id)));
        AddCombo("Theme", themeItems, w => w.Theme, (w, v) => WidgetThemes.Apply(w, v));
        _props.Children.Add(MakeButton("Apply this widget's theme to every widget in this layout", () =>
        {
            if (Selected is not { } cur || cur.Theme.Length == 0) return;
            string id = cur.Theme;
            Edit(null, () =>
            {
                foreach (WidgetConfig x in CurrentLayout.Widgets) WidgetThemes.Apply(x, id);
            });
        }));
        AddSlider("Glass intensity", 0, 100, w => w.GlassIntensity * 100, (w, v) => w.GlassIntensity = v / 100, "0", "%", w => w.Background == WidgetBackground.Glass);
        AddSlider("Glow", 0, 100, w => w.Glow * 100, (w, v) => w.Glow = v / 100, "0", "%");
        AddColor("Accent colour (glow)", w => w.AccentColor, (w, v) => w.AccentColor = v);
        AddSlider("Padding (0 = automatic)", 0, 80, w => w.PaddingPx, (w, v) => w.PaddingPx = v, "0", " px");

        Header("Background and border");
        AddCombo("Background", new[] { WidgetBackground.Transparent, WidgetBackground.Solid, WidgetBackground.Glass }.Select(b => (b.ToString(), b)).ToList(), w => w.Background, (w, v) => w.Background = v);
        AddColor("Background colour", w => w.BackgroundColor, (w, v) => w.BackgroundColor = v);
        AddSlider("Background opacity", 0, 100, w => w.BackgroundOpacity * 100, (w, v) => w.BackgroundOpacity = v / 100, "0", "%");
        AddSlider("Border thickness", 0, 8, w => w.BorderThickness, (w, v) => w.BorderThickness = v, "0.0", " px");
        AddColor("Border colour", w => w.BorderColor, (w, v) => w.BorderColor = v);
        AddSlider("Corner radius", 0, 60, w => w.CornerRadius, (w, v) => w.CornerRadius = v, "0", " px");
        AddCheck("Fade in when the screen saver starts", w => w.Animation, (w, v) => w.Animation = v);

        _props.Children.Add(new Expander { Header = Wrapped("Layout profiles, displays and Clean Mode"), Content = layoutPanel, IsExpanded = false, Margin = new Thickness(0, 18, 0, 0) });

        var note = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 0),
            Text = "Glass is a frosted, translucent look; Windows cannot blur the video behind a widget, so the glass is a tinted, lit surface rather than a real blur. Music shows what Windows reports for the current media session; the calendar shows events only from the .ics file or link you give it.",
        };
        note.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        _props.Children.Add(note);
        _props.Children.Add(_status);
    }

    private void Header(string text, Func<WidgetConfig, bool>? visible = null)
    {
        var t = new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, FontSize = 14, Margin = new Thickness(0, 22, 0, 6) };
        if (text == "Selected widget") _selectedHeader = t;
        if (visible is not null) _headers.Add((t, visible));
        // A short accent bar before the title, drawn with the text so hiding the header hides both.
        t.Inlines.Clear();
        var bar = new System.Windows.Documents.Run("\u258C ");
        bar.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Accent");
        t.Inlines.Add(bar);
        t.Inlines.Add(new System.Windows.Documents.Run(text));
        _props.Children.Add(t);
    }

    private void BuildDataSettings()
    {
        Header("Widget settings", w => w.Kind is not (WidgetKind.Clock or WidgetKind.Date));

        // world clock: pick cities
        var cityList = new StackPanel();
        var cityChecks = new List<CheckBox>();
        foreach (City city in WorldCities.All)
        {
            var box = new CheckBox { Content = city.Label, Margin = new Thickness(0, 2, 0, 2), Tag = city.Key };
            box.Click += (_, _) =>
            {
                if (_loading) return;
                string key = city.Key;
                bool on = box.IsChecked == true;
                Apply(w =>
                {
                    if (on && !w.Cities.Contains(key, StringComparer.OrdinalIgnoreCase)) w.Cities.Add(key);
                    if (!on) w.Cities.RemoveAll(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
                }, "cities");
                if (on && Selected is { } sel && !sel.Cities.Contains(key, StringComparer.OrdinalIgnoreCase)) _status.Text = "A world clock shows up to 8 cities.";
            };
            cityChecks.Add(box);
            cityList.Children.Add(box);
        }

        var cityScroll = new ScrollViewer { MaxHeight = 170, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = cityList };
        _sync.Add(w =>
        {
            foreach (CheckBox c in cityChecks) c.IsChecked = w.Cities.Contains((string)c.Tag, StringComparer.OrdinalIgnoreCase);
        });
        AddRow("Cities (up to 8)", cityScroll, w => w.Kind == WidgetKind.WorldClock);
        AddText("Extra cities (one per line: Name | Time zone id, for example Reykjavik | Atlantic/Reykjavik)", w => string.Join("\n", w.CustomCities), (w, s) => w.CustomCities = s.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
            s => s.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).All(l => WorldClockMath.TryParseCustom(l, out _)), w => w.Kind == WidgetKind.WorldClock,
            "Each line needs a name, then a | sign, then a time zone id this PC knows, for example Europe/London or Asia/Karachi.", multiline: true);

        // sunrise and weather: where
        var places = new List<(string, string)> { ("Use the latitude and longitude below", "") };
        places.AddRange(WorldCities.All.Select(c => (c.Label, c.Key)));
        AddCombo("Place", places, w => w.PlaceKey, (w, v) => w.PlaceKey = v, w => w.Kind is WidgetKind.Sunrise or WidgetKind.Weather);
        AddText("Latitude (-90 to 90)", w => w.Latitude?.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) ?? "", (w, s) => w.Latitude = ParseCoordinate(s), s => s.Length == 0 || ParseCoordinate(s) is not null, w => w.Kind is WidgetKind.Sunrise or WidgetKind.Weather && w.PlaceKey.Length == 0, "Use a dot for decimals, for example 24.86");
        AddText("Longitude (-180 to 180)", w => w.Longitude?.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) ?? "", (w, s) => w.Longitude = ParseCoordinate(s), s => s.Length == 0 || ParseCoordinate(s) is not null, w => w.Kind is WidgetKind.Sunrise or WidgetKind.Weather && w.PlaceKey.Length == 0, "Use a dot for decimals, for example 67.01");
        AddText("Place name to show", w => w.PlaceName, (w, s) => w.PlaceName = s, null, w => w.Kind is WidgetKind.Sunrise or WidgetKind.Weather && w.PlaceKey.Length == 0, "");
        AddCheck("Temperature in Celsius (off = Fahrenheit)", w => w.Celsius, (w, v) => w.Celsius = v, enabled: w => w.Kind == WidgetKind.Weather);
        AddCombo("Refresh data", new List<(string, int)> { ("Every 5 minutes", 5), ("Every 10 minutes", 10), ("Every 20 minutes", 20), ("Every 30 minutes", 30), ("Every hour", 60), ("Every 3 hours", 180) }, w => w.RefreshMinutes, (w, v) => w.RefreshMinutes = v, w => w.Kind is WidgetKind.Weather or WidgetKind.Calendar);

        // calendar: the real event source
        AddText("Calendar source: a .ics file on this PC, or an https link to an iCalendar feed", w => w.CalendarSource, (w, s) => w.CalendarSource = s.Trim(), s => s.Trim().Length == 0 || CalendarMath.IsLink(s.Trim()) || System.IO.File.Exists(s.Trim()), w => w.Kind == WidgetKind.Calendar,
            "That is not an existing .ics file or an https link.");
        AddRow("", MakeButton("Choose a .ics file...", ChooseCalendarFile), w => w.Kind == WidgetKind.Calendar);

        // timers
        AddSlider("Focus length", 1, 120, w => w.FocusMinutes, (w, v) => w.FocusMinutes = (int)Math.Round(v), "0", " min", w => w.Kind == WidgetKind.FocusTimer);
        var timerButtons = new WrapPanel();
        timerButtons.Children.Add(MakeButton("Start", () => ChangeTimer(w => TimerMath.Start(w, DateTime.UtcNow))));
        timerButtons.Children.Add(MakeButton("Pause", () => ChangeTimer(w => TimerMath.Pause(w, DateTime.UtcNow))));
        timerButtons.Children.Add(MakeButton("Reset", () => ChangeTimer(TimerMath.Reset)));
        AddRow("Timer (keeps running on the screen saver)", timerButtons, w => w.Kind is WidgetKind.Stopwatch or WidgetKind.FocusTimer);
        AddCheck("Repeat every year (anniversary)", w => w.RepeatYearly, (w, v) => w.RepeatYearly = v, enabled: w => w.Kind == WidgetKind.Countdown);

        // parts the user can switch off
        AddPartChecks();

        // countdown
        AddText("Event title", w => w.CountdownTitle, (w, s) => w.CountdownTitle = s, null, w => w.Kind == WidgetKind.Countdown, "");
        AddText("Date and time (yyyy-MM-dd HH:mm)", w => w.CountdownTarget, (w, s) => w.CountdownTarget = s.Trim(), s => CountdownMath.TryParse(s, out _), w => w.Kind == WidgetKind.Countdown, "Write it like 2027-01-01 00:00 or 2027-01-01");

        // quotes
        AddCheck("Include the built-in quotes", w => w.UseBuiltInQuotes, (w, v) => w.UseBuiltInQuotes = v, enabled: w => w.Kind == WidgetKind.Quote);
        AddText("Your own quotes (one per line, optional: text | author)", w => w.CustomQuotes, (w, s) => w.CustomQuotes = s, null, w => w.Kind == WidgetKind.Quote, "", multiline: true);
        AddCombo("Change quote", new List<(string, int)> { ("Once a day", 0), ("Every minute", 1), ("Every 5 minutes", 5), ("Every 15 minutes", 15), ("Every 30 minutes", 30), ("Every hour", 60), ("Every 3 hours", 180) }, w => w.RotateMinutes, (w, v) => w.RotateMinutes = v, w => w.Kind == WidgetKind.Quote);
    }

    /// <summary>The layout variants of the selected widget's kind. The list is rebuilt whenever the selection changes.</summary>
    private void AddVariantCombo()
    {
        var box = new ComboBox();
        box.SelectionChanged += (_, _) =>
        {
            if (_loading || box.SelectedItem is not ComboBoxItem { Tag: string id }) return;
            Apply(w => ClockStyles.ApplyVariant(w, id), null);
        };
        WidgetKind? shown = null;
        _sync.Add(w =>
        {
            if (shown != w.Kind)
            {
                shown = w.Kind;
                box.Items.Clear();
                foreach (WidgetVariants.Variant v in WidgetVariants.For(w.Kind)) box.Items.Add(new ComboBoxItem { Content = v.Name, Tag = v.Id, ToolTip = v.Description });
            }

            box.SelectedItem = box.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == w.Variant);
        });
        AddRow("Layout", box, w => w.Kind is not (WidgetKind.Clock or WidgetKind.Date) && WidgetVariants.For(w.Kind).Count > 0);
    }

    private void AddPartChecks()
    {
        foreach (WidgetKind kind in Enum.GetValues<WidgetKind>())
        {
            IReadOnlyList<(string Key, string Label)> parts = WidgetVariants.Parts(kind);
            if (parts.Count == 0) continue;
            WidgetKind captured = kind;
            var head = new TextBlock { Text = "Show these parts", Margin = new Thickness(0, 10, 0, 0) };
            head.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            _props.Children.Add(head);
            _enable.Add((head, w => w.Kind == captured));
            foreach ((string key, string label) in parts)
            {
                string part = key;
                AddCheck(label, w => !w.IsHidden(part), (w, v) =>
                {
                    w.HiddenParts.RemoveAll(h => string.Equals(h, part, StringComparison.OrdinalIgnoreCase));
                    if (!v) w.HiddenParts.Add(part);
                }, w => w.Kind == captured);
            }
        }
    }

    private void ChangeTimer(Action<WidgetConfig> change)
    {
        if (Selected is null) return;
        Apply(change, null);
    }

    private void ChooseCalendarFile()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Choose a calendar file", Filter = "Calendar files (*.ics)|*.ics|All files|*.*" };
        if (dialog.ShowDialog() != true) return;
        Apply(w => w.CalendarSource = dialog.FileName, null);
    }

    private void ExportLayout()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { Title = "Export this layout", Filter = "AeroScape layout (*.aeroscape-layout.json)|*.aeroscape-layout.json", FileName = CurrentLayout.Name + ".aeroscape-layout.json" };
        if (dialog.ShowDialog() != true) return;
        try
        {
            System.IO.File.WriteAllText(dialog.FileName, LayoutTransfer.Export(CurrentLayout));
            _status.Text = "Exported \"" + CurrentLayout.Name + "\".";
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            _status.Text = "Could not write that file: " + ex.Message;
        }
    }

    private void ImportLayout()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Import a layout", Filter = "AeroScape layout (*.json)|*.json|All files|*.*" };
        if (dialog.ShowDialog() != true) return;
        string text;
        try
        {
            if (new System.IO.FileInfo(dialog.FileName).Length > LayoutTransfer.MaxFileBytes)
            {
                _status.Text = "The file is too large to be an AeroScape layout.";
                return;
            }

            text = System.IO.File.ReadAllText(dialog.FileName);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            _status.Text = "Could not read that file: " + ex.Message;
            return;
        }

        WidgetLayout? added = null;
        string error = "";
        Edit(null, () =>
        {
            if (LayoutTransfer.TryImport(text, _s, out added, out error) && added is not null)
            {
                _layoutId = added.Id;
                _selectedId = added.Widgets.OrderByDescending(w => w.ZIndex).FirstOrDefault()?.Id;
            }
        });
        _status.Text = added is null ? error : "Imported as \"" + added.Name + "\". Your other layouts were not changed.";
    }

    internal static double? ParseCoordinate(string text) =>
        double.TryParse(text.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) && !double.IsNaN(v) ? v : null;

    private void AddText(string label, Func<WidgetConfig, string> get, Action<WidgetConfig, string> set, Func<string, bool>? valid, Func<WidgetConfig, bool> enabled, string hint, bool multiline = false)
    {
        var box = new TextBox();
        if (multiline)
        {
            box.AcceptsReturn = true;
            box.TextWrapping = TextWrapping.Wrap;
            box.MinHeight = 80;
            box.MaxHeight = 160;
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        }

        void Commit()
        {
            if (_loading) return;
            string text = box.Text;
            if (valid is not null && !valid(text))
            {
                box.BorderBrush = Brushes.IndianRed;
                _status.Text = hint.Length > 0 ? hint : "That value is not valid.";
                return;
            }

            box.ClearValue(Border.BorderBrushProperty);
            _status.Text = "";
            Apply(w => set(w, text), null);
        }

        box.LostFocus += (_, _) => Commit();
        if (!multiline)
        {
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) Commit();
            };
        }

        _sync.Add(w =>
        {
            string current = get(w);
            if (box.Text != current) box.Text = current;
            box.ClearValue(Border.BorderBrushProperty);
        });
        AddRow(label, box, enabled);
    }

    /// <summary>Text that wraps onto a second line in a narrow panel instead of running off its edge.</summary>
    private static TextBlock Wrapped(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };

    private static Button MakeButton(string text, Action click)
    {
        var b = new Button { Content = Wrapped(text), Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(10, 4, 10, 4) };
        b.Click += (_, _) => click();
        return b;
    }

    private void AddRow(string label, FrameworkElement control, Func<WidgetConfig, bool>? enabled)
    {
        var l = new TextBlock { Text = label, Margin = new Thickness(0, 8, 0, 2) };
        l.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        _props.Children.Add(l);
        _props.Children.Add(control);
        _labels[control] = l;
        _enable.Add((control, enabled ?? (_ => true)));
    }

    private void AddSlider(string label, double min, double max, Func<WidgetConfig, double> get, Action<WidgetConfig, double> set, string format, string unit, Func<WidgetConfig, bool>? enabled = null)
    {
        var slider = new Slider { Minimum = min, Maximum = max, SmallChange = (max - min) / 200, LargeChange = (max - min) / 20 };
        var value = new TextBlock { Width = 62, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.Medium, Margin = new Thickness(8, 0, 0, 0) };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(value, 1);
        grid.Children.Add(slider);
        grid.Children.Add(value);
        slider.ValueChanged += (_, e) =>
        {
            value.Text = e.NewValue.ToString(format, System.Globalization.CultureInfo.CurrentCulture) + unit;
            if (_loading) return;
            Apply(w => set(w, e.NewValue), label);
        };
        slider.PreviewMouseUp += (_, _) => _history.Break();
        slider.LostKeyboardFocus += (_, _) => _history.Break();
        _sync.Add(w =>
        {
            slider.Value = Math.Clamp(get(w), min, max);
            value.Text = slider.Value.ToString(format, System.Globalization.CultureInfo.CurrentCulture) + unit;
        });
        AddRow(label, grid, enabled);
    }

    private void AddCombo<T>(string label, List<(string Text, T Value)> items, Func<WidgetConfig, T> get, Action<WidgetConfig, T> set, Func<WidgetConfig, bool>? enabled = null)
    {
        var box = new ComboBox();
        foreach ((string text, T value) in items) box.Items.Add(new ComboBoxItem { Content = text, Tag = value });
        box.SelectionChanged += (_, _) =>
        {
            if (_loading || box.SelectedItem is not ComboBoxItem { Tag: T v }) return;
            Apply(w => set(w, v), null);
        };
        _sync.Add(w =>
        {
            T current = get(w);
            foreach (ComboBoxItem item in box.Items)
            {
                if (item.Tag is T t && EqualityComparer<T>.Default.Equals(t, current))
                {
                    box.SelectedItem = item;
                    return;
                }
            }

            box.SelectedIndex = -1;
        });
        AddRow(label, box, enabled);
    }

    private void AddFontCombo(List<string> fonts)
    {
        var box = new ComboBox { MaxDropDownHeight = 320 };
        foreach (string f in fonts) box.Items.Add(new ComboBoxItem { Content = f, Tag = f, FontFamily = new FontFamily(f) });
        box.SelectionChanged += (_, _) =>
        {
            if (_loading || box.SelectedItem is not ComboBoxItem { Tag: string name }) return;
            Apply(w => w.FontFamily = name, null);
        };
        _sync.Add(w =>
        {
            ComboBoxItem? hit = box.Items.Cast<ComboBoxItem>().FirstOrDefault(i => string.Equals((string)i.Tag, w.FontFamily, StringComparison.OrdinalIgnoreCase));
            if (hit is null)
            {
                hit = new ComboBoxItem { Content = w.FontFamily + " (not installed here)", Tag = w.FontFamily };
                box.Items.Insert(0, hit);
            }

            box.SelectedItem = hit;
        });
        AddRow("Font", box, null);
    }

    private void AddCheck(string text, Func<WidgetConfig, bool> get, Action<WidgetConfig, bool> set, Func<WidgetConfig, bool>? enabled = null, bool always = false)
    {
        var check = new CheckBox { Content = Wrapped(text), Margin = new Thickness(0, 8, 0, 0) };
        check.Click += (_, _) =>
        {
            if (!_loading) Apply(w => set(w, check.IsChecked == true), null);
        };
        _sync.Add(w => check.IsChecked = get(w));
        _props.Children.Add(check);
        _enable.Add((check, enabled ?? (_ => true)));
    }

    private void AddColor(string label, Func<WidgetConfig, string> get, Action<WidgetConfig, string> set)
    {
        var text = new TextBox { Width = 110, HorizontalAlignment = HorizontalAlignment.Left };
        var swatch = new Border { Width = 26, Height = 26, Margin = new Thickness(8, 0, 8, 0), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4) };
        var pick = new Button { Content = "Pick...", Padding = new Thickness(10, 3, 10, 3) };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(text);
        row.Children.Add(swatch);
        row.Children.Add(pick);

        void Show(string hex) => swatch.Background = WidgetVisual.Ink(hex);
        void Commit(string hex)
        {
            if (_loading || !ColorText.TryParse(hex, out _, out _, out _, out _)) return;
            string normalized = ColorText.OrDefault(hex, "#FFFFFF");
            Show(normalized);
            Apply(w => set(w, normalized), null);
        }

        text.LostFocus += (_, _) => Commit(text.Text);
        text.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Commit(text.Text);
        };
        pick.Click += (_, _) =>
        {
            ColorText.TryParse(text.Text, out byte a, out byte r, out byte g, out byte b);
            using var dialog = new System.Windows.Forms.ColorDialog { FullOpen = true, Color = System.Drawing.Color.FromArgb(r, g, b) };
            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                string hex = $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}";
                text.Text = hex;
                Commit(hex);
            }
        };
        _sync.Add(w =>
        {
            text.Text = get(w);
            Show(get(w));
        });
        AddRow(label, row, null);
    }

    // ---------------------------------------------------------------- editing

    /// <summary>Runs a change on the selected widget with an undo checkpoint, then redraws and saves.</summary>
    private void Apply(Action<WidgetConfig> change, string? group)
    {
        WidgetConfig? w = Selected;
        if (w is null || _loading) return;
        _history.Checkpoint(_s, group);
        change(w);
        w.Normalize();
        RefreshAll(false);
        Persist();
    }

    /// <summary>Runs a structural change (layouts, widget list) with an undo checkpoint.</summary>
    private void Edit(string? group, Action change)
    {
        _history.Checkpoint(_s, group);
        change();
        _s.Normalize();
        if (_s.Layouts.All(l => l.Id != _layoutId)) _layoutId = _s.ActiveLayoutId;
        if (CurrentLayout.Widgets.All(w => w.Id != _selectedId)) _selectedId = CurrentLayout.Widgets.OrderByDescending(w => w.ZIndex).FirstOrDefault()?.Id;
        RefreshAll(true);
        Persist();
    }

    private WidgetConfig? LayoutLookup(WidgetConfig? w) => w;

    private static void MoveTo(WidgetConfig w, double? x = null, double? y = null, double? width = null, double? height = null)
    {
        w.Anchor = WidgetAnchor.Custom;
        w.SetRect(LayoutMath.Clamp(new RectF(x ?? w.X, y ?? w.Y, width ?? w.W, height ?? w.H)));
    }

    private void AddWidget(WidgetKind kind, ClockStyle style)
    {
        Edit(null, () => _selectedId = LayoutOps.AddWidget(CurrentLayout, kind, style).Id);
    }

    private void RemoveSelected()
    {
        if (_selectedId is null) return;
        string id = _selectedId;
        Edit(null, () =>
        {
            LayoutOps.RemoveWidget(CurrentLayout, id);
            _selectedId = null;
        });
    }

    private void RenameLayout()
    {
        string name = _layoutName.Text.Trim();
        if (_loading || name.Length == 0 || name == CurrentLayout.Name) return;
        Edit(null, () => CurrentLayout.Name = name);
    }

    private void SetClean(bool on)
    {
        if (_s.CleanMode == on) return;
        Edit(null, () => _s.CleanMode = on);
    }

    private void DoUndo()
    {
        if (_history.Undo(_s) is { } s) Restore(s);
    }

    private void DoRedo()
    {
        if (_history.Redo(_s) is { } s) Restore(s);
    }

    private void Restore(WidgetSettings s)
    {
        _s = s;
        if (_s.Layouts.All(l => l.Id != _layoutId)) _layoutId = _s.ActiveLayoutId;
        if (CurrentLayout.Widgets.All(w => w.Id != _selectedId)) _selectedId = CurrentLayout.Widgets.OrderByDescending(w => w.ZIndex).FirstOrDefault()?.Id;
        RefreshAll(true);
        _tray?.SetLists(_s.Favourites, _s.Recent);
        Persist();
    }

    private void Persist()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveNow()
    {
        _status.Text = WidgetStore.Save(_s) ? "" : "Could not save widgets.json (see the log). Your changes are only in memory.";
    }

    // ---------------------------------------------------------------- refresh

    /// <summary>Redraws the stage. <paramref name="structure"/> also rebuilds the layout, display and widget lists.</summary>
    private void RefreshAll(bool structure)
    {
        _loading = true;
        try
        {
            if (structure)
            {
                _layoutBox.Items.Clear();
                foreach (WidgetLayout l in _s.Layouts)
                {
                    var item = new ComboBoxItem { Content = l.Name + (l.Id == _s.ActiveLayoutId ? "  (default)" : ""), Tag = l.Id };
                    _layoutBox.Items.Add(item);
                    if (l.Id == _layoutId) _layoutBox.SelectedItem = item;
                }

                _layoutName.Text = CurrentLayout.Name;
                BuildMonitorRows();
                _clean.IsChecked = _s.CleanMode;
            }

            _banner.Visibility = _s.CleanMode ? Visibility.Visible : Visibility.Collapsed;
            _bannerText.Text = "Clean Mode is on: the screen saver shows no widgets (video only). Your layouts are kept and come back when you turn it off.";
            _undo.IsEnabled = _history.CanUndo;
            _redo.IsEnabled = _history.CanRedo;

            RebuildList();
            DrawStage();
            SyncProperties();
            UpdateSelectionVisuals();
        }
        finally
        {
            _loading = false;
        }
    }

    private void RebuildList()
    {
        _list.Items.Clear();
        foreach (WidgetConfig w in CurrentLayout.Widgets.OrderByDescending(x => x.ZIndex))
        {
            var check = new CheckBox { IsChecked = w.Visible, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = "Show on the screen saver" };
            string id = w.Id;
            check.Click += (_, _) => Edit(null, () => CurrentLayout.Widgets.First(x => x.Id == id).Visible = check.IsChecked == true);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(check);
            row.Children.Add(new TextBlock { Text = WidgetLabel(w), VerticalAlignment = VerticalAlignment.Center });
            var item = new ListBoxItem { Content = row, Tag = w.Id };
            _list.Items.Add(item);
            if (w.Id == _selectedId) _list.SelectedItem = item;
        }
    }

    private void BuildMonitorRows()
    {
        _monitorRows.Children.Clear();
        for (int i = 0; i < _monitors.Count; i++)
        {
            MonitorInfo m = _monitors[i];
            int index = i;
            var label = new TextBlock { Text = m.Describe(), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 2) };
            var box = new ComboBox { Margin = new Thickness(0, 0, 0, 2) };
            var none = new ComboBoxItem { Content = "Default layout", Tag = "" };
            box.Items.Add(none);
            box.SelectedItem = none;
            foreach (WidgetLayout l in _s.Layouts)
            {
                var item = new ComboBoxItem { Content = l.Name, Tag = l.Id };
                box.Items.Add(item);
                if (_s.MonitorLayouts.TryGetValue(m.Key, out string? mapped) && mapped == l.Id) box.SelectedItem = item;
            }

            box.SelectionChanged += (_, _) =>
            {
                if (_loading || box.SelectedItem is not ComboBoxItem { Tag: string id }) return;
                Edit(null, () => LayoutOps.AssignMonitor(_s, m.Key, id));
            };
            var edit = MakeButton("Show this display's shape and edit its layout", () =>
            {
                _stageMonitor = index;
                _s.MonitorLayouts.TryGetValue(m.Key, out string? id);
                _layoutId = id ?? _s.ActiveLayoutId;
                _selectedId = CurrentLayout.Widgets.OrderByDescending(w => w.ZIndex).FirstOrDefault()?.Id;
                RefreshAll(true);
                FitStage();
            });
            edit.Margin = new Thickness(0, 0, 0, 4);
            _monitorRows.Children.Add(label);
            _monitorRows.Children.Add(box);
            _monitorRows.Children.Add(edit);
        }
    }

    private void SyncProperties()
    {
        bool was = _loading;
        _loading = true;
        try
        {
            WidgetConfig? w = Selected;
            foreach (Action<WidgetConfig> s in _sync)
            {
                if (w is not null) s(w);
            }

            foreach ((FrameworkElement control, Func<WidgetConfig, bool> enabled) in _enable)
            {
                bool on = w is not null && enabled(w);
                control.IsEnabled = on;
                control.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                if (_labels.TryGetValue(control, out TextBlock? label)) label.Visibility = control.Visibility;
            }

            foreach ((TextBlock header, Func<WidgetConfig, bool> visible) in _headers)
            {
                header.Visibility = w is not null && visible(w) ? Visibility.Visible : Visibility.Collapsed;
            }

            UpdateInspectorTitle();
        }
        finally
        {
            _loading = was;
        }
    }

    // ---------------------------------------------------------------- stage

    private void FitStage()
    {
        double aspect = _monitors.Count == 0 ? 16.0 / 9.0 : _monitors[Math.Clamp(_stageMonitor, 0, _monitors.Count - 1)].AspectRatio;
        (double W, double H)? fit = StageFit.Compute(_stageArea.ActualWidth, _stageArea.ActualHeight, aspect);
        if (fit is null) return;
        if (StageFit.NeedsResize(_stage.Width, _stage.Height, fit.Value.W, fit.Value.H))
        {
            _stage.Width = fit.Value.W;
            _stage.Height = fit.Value.H;
            DrawStage();
            UpdateSelectionVisuals();
        }
    }

    private void DrawStage()
    {
        if (double.IsNaN(_stage.Width) || _stage.Width < 20) return;
        // The editor draws every widget in the layout (hidden ones faded) with the same code the screen saver uses.
        _host.Show(CurrentLayout.Widgets.OrderBy(w => w.ZIndex).ToList(), _stage.Width, _stage.Height);
        foreach (WidgetConfig w in CurrentLayout.Widgets)
        {
            if (!w.Visible && _host.ElementOf(w.Id) is { } el) el.Opacity = 0.2;
        }
    }

    private void UpdateSelectionVisuals()
    {
        WidgetConfig? w = Selected;
        double sw = _stage.Width, sh = _stage.Height;
        bool show = w is not null && !double.IsNaN(sw) && sw > 20;
        _selection.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        foreach (Rectangle h in _handles) h.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show || w is null) return;

        RectF r = w.Rect;
        _selection.Width = r.W * sw;
        _selection.Height = r.H * sh;
        Canvas.SetLeft(_selection, r.X * sw);
        Canvas.SetTop(_selection, r.Y * sh);
        PlaceHandle(0, r.X * sw, r.Y * sh);
        PlaceHandle(1, r.Right * sw, r.Y * sh);
        PlaceHandle(2, r.X * sw, r.Bottom * sh);
        PlaceHandle(3, r.Right * sw, r.Bottom * sh);
    }

    private void PlaceHandle(int i, double x, double y)
    {
        Canvas.SetLeft(_handles[i], x - 5);
        Canvas.SetTop(_handles[i], y - 5);
    }

    private void OnStageDown(object sender, MouseButtonEventArgs e)
    {
        _stage.Focus();
        Point p = e.GetPosition(_stage);
        double fx = p.X / _stage.Width, fy = p.Y / _stage.Height;
        WidgetConfig? sel = Selected;
        if (sel is not null && LayoutMath.HandleAt(sel.Rect, fx, fy, 9 / _stage.Width, 9 / _stage.Height) is { } handle)
        {
            _drag = Drag.Resize;
            _handle = handle;
        }
        else
        {
            WidgetConfig? hit = LayoutMath.HitTest(CurrentLayout.Widgets, fx, fy);
            if (hit is null)
            {
                _selectedId = null;
                _loading = true;
                _list.SelectedItem = null;
                _loading = false;
                SyncProperties();
                UpdateSelectionVisuals();
                return;
            }

            if (hit.Id != _selectedId)
            {
                _selectedId = hit.Id;
                _loading = true;
                foreach (ListBoxItem item in _list.Items) if ((string)item.Tag == hit.Id) _list.SelectedItem = item;
                _loading = false;
                SyncProperties();
                UpdateSelectionVisuals();
            }

            _drag = Drag.Move;
        }

        _dragStart = p;
        _rectStart = Selected!.Rect;
        _dragChanged = false;
        _stage.CaptureMouse();
        e.Handled = true;
    }

    private void OnStageMove(object sender, MouseEventArgs e)
    {
        Point p = e.GetPosition(_stage);
        WidgetConfig? w = Selected;
        if (_drag == Drag.None || w is null)
        {
            if (w is not null && LayoutMath.HandleAt(w.Rect, p.X / _stage.Width, p.Y / _stage.Height, 9 / _stage.Width, 9 / _stage.Height) is { } h)
            {
                _stage.Cursor = h is ResizeHandle.TopLeft or ResizeHandle.BottomRight ? Cursors.SizeNWSE : Cursors.SizeNESW;
            }
            else
            {
                _stage.Cursor = LayoutMath.HitTest(CurrentLayout.Widgets, p.X / _stage.Width, p.Y / _stage.Height) is not null ? Cursors.SizeAll : Cursors.Arrow;
            }

            return;
        }

        double dx = (p.X - _dragStart.X) / _stage.Width;
        double dy = (p.Y - _dragStart.Y) / _stage.Height;
        if (!_dragChanged && Math.Abs(dx) * _stage.Width < 2 && Math.Abs(dy) * _stage.Height < 2) return;
        if (!_dragChanged)
        {
            _history.Checkpoint(_s);
            _dragChanged = true;
        }

        var others = CurrentLayout.Widgets.Where(x => x.Id != w.Id && x.Visible).Select(x => x.Rect).ToList();
        if (_drag == Drag.Move)
        {
            bool noSnap = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
            var moved = new RectF(_rectStart.X + dx, _rectStart.Y + dy, _rectStart.W, _rectStart.H);
            SnapResult snap = noSnap ? new SnapResult(LayoutMath.Clamp(moved), Array.Empty<double>(), Array.Empty<double>()) : LayoutMath.SnapMove(LayoutMath.Clamp(moved), others, 8 / _stage.Width);
            w.SetRect(snap.Rect);
            ShowGuides(snap);
        }
        else
        {
            w.SetRect(LayoutMath.Resize(_rectStart, _handle, dx, dy));
            ShowGuides(null);
        }

        w.Anchor = WidgetAnchor.Custom;
        _host.Reposition(w);
        UpdateSelectionVisuals();
    }

    private void OnStageUp(object sender, MouseButtonEventArgs e)
    {
        if (_drag == Drag.None) return;
        _drag = Drag.None;
        _stage.ReleaseMouseCapture();
        ShowGuides(null);
        if (_dragChanged)
        {
            // A resize changes the box but the text scales to fit it, so redraw once at the end.
            DrawStage();
            SyncProperties();
            UpdateSelectionVisuals();
            Persist();
            _undo.IsEnabled = _history.CanUndo;
            _redo.IsEnabled = _history.CanRedo;
        }
    }

    private void ShowGuides(SnapResult? snap)
    {
        double sw = _stage.Width, sh = _stage.Height;
        if (snap is { VerticalGuides.Count: > 0 } sv)
        {
            _guideV.X1 = _guideV.X2 = sv.VerticalGuides[0] * sw;
            _guideV.Y1 = 0;
            _guideV.Y2 = sh;
            _guideV.Visibility = Visibility.Visible;
        }
        else
        {
            _guideV.Visibility = Visibility.Collapsed;
        }

        if (snap is { HorizontalGuides.Count: > 0 } sh2)
        {
            _guideH.Y1 = _guideH.Y2 = sh2.HorizontalGuides[0] * sh;
            _guideH.X1 = 0;
            _guideH.X2 = sw;
            _guideH.Visibility = Visibility.Visible;
        }
        else
        {
            _guideH.Visibility = Visibility.Collapsed;
        }
    }

    private void OnStageKey(object sender, KeyEventArgs e)
    {
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        if (ctrl && e.Key == Key.Z)
        {
            DoUndo();
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key == Key.Y)
        {
            DoRedo();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Delete)
        {
            RemoveSelected();
            e.Handled = true;
            return;
        }

        WidgetConfig? w = Selected;
        if (w is null) return;
        double step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 0.01 : 0.002;
        double dx = e.Key == Key.Left ? -step : e.Key == Key.Right ? step : 0;
        double dy = e.Key == Key.Up ? -step : e.Key == Key.Down ? step : 0;
        if (dx == 0 && dy == 0) return;
        _history.Checkpoint(_s, "nudge");
        MoveTo(w, x: w.X + dx, y: w.Y + dy);
        _host.Reposition(w);
        UpdateSelectionVisuals();
        SyncProperties();
        Persist();
        e.Handled = true;
    }
}
