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
    // ---- lyrics: sources, key, script, correction ----

    private Button SmallButton(string text, string tip, Action click)
    {
        var b = new Button { Content = text, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 0), ToolTip = tip };
        b.Click += (_, _) => click();
        return b;
    }

    private void BuildLyricsControls(StackPanel root)
    {
        root.Children.Add(Section("Lyrics"));
        _lyricsCheck = Check("Show lyrics in the expanded Island", v => _s.ShowLyrics = v);
        root.Children.Add(_lyricsCheck);
        _compactLyricsCheck = Check("Show the current lyric line instead of the title when collapsed", v => _s.LyricsInCompact = v);
        root.Children.Add(_compactLyricsCheck);
        _autoHideLyricsCheck = Check("Close the lyrics area when a song has no lyrics", v => _s.AutoHideEmptyLyrics = v);
        root.Children.Add(_autoHideLyricsCheck);
        root.Children.Add(Muted("Collapsed Island: how the lyric line looks (the song title keeps its normal look)."));
        _cSize = SliderRow(root, "Collapsed lyric size", IslandSettings.MinCompactLyricsSize, IslandSettings.MaxCompactLyricsSize, 1, v => _s.CompactLyricsSize = Math.Round(v), v => (int)Math.Round(v) + " px");
        _cFont = FontBox(v => _s.CompactLyricsFont = v);
        var fontRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
        fontRow.Children.Add(new TextBlock { Text = "Collapsed font", Width = 124, VerticalAlignment = VerticalAlignment.Center });
        fontRow.Children.Add(_cFont);
        root.Children.Add(fontRow);
        _cWeight = new ComboBox { MinWidth = 140, Items = { "Light", "Normal", "Semibold", "Bold" } };
        _cWeight.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            _s.CompactLyricsWeight = new[] { "light", "normal", "semibold", "bold" }[Math.Max(0, _cWeight.SelectedIndex)];
            Edited();
        };
        var weightRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
        weightRow.Children.Add(new TextBlock { Text = "Collapsed weight", Width = 124, VerticalAlignment = VerticalAlignment.Center });
        weightRow.Children.Add(_cWeight);
        root.Children.Add(weightRow);
        _cItalic = Check("Italic collapsed lyric line", v => _s.CompactLyricsItalic = v);
        root.Children.Add(_cItalic);
        root.Children.Add(ColourRow("Collapsed colour", v => _s.CompactLyricsColor = v, out _cColor, out _cColorSwatch));

        var scriptRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
        scriptRow.Children.Add(new TextBlock { Text = "Show lyrics as", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        _script = new ComboBox { MinWidth = 170, Items = { "Original", "اردو رسم الخط (Urdu script)", "Roman (Latin letters)" }, SelectedIndex = 0 };
        _script.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            _s.LyricsDisplay = IslandSettings.ScriptKey(_script.SelectedIndex == 1 ? LyricsScript.Urdu : _script.SelectedIndex == 2 ? LyricsScript.Roman : LyricsScript.Original);
            Edited();
        };
        scriptRow.Children.Add(_script);
        root.Children.Add(scriptRow);
        root.Children.Add(Muted("Hindi (Devanagari), Punjabi (Gurmukhi) and Roman Hindi lyrics can be shown in Urdu script; Hindi, Punjabi and Urdu lyrics can be shown in Roman letters. This writes the same words in other letters (transliteration, not translation), runs on this computer, and can be switched in the Island without fetching again. Urdu is spelled by a built-in dictionary of common words plus sound rules, so rare words and names can differ from standard Urdu spelling."));

        BuildLyricsTextControls(root);

        root.Children.Add(Section("Lyrics sources (tried in this order)"));
        _lrclib = Check("LRCLIB (lrclib.net): free, open, no key; has synced lyrics", v => _s.LyricsLrclib = v);
        root.Children.Add(_lrclib);
        _musix = Check("Musixmatch (official API): needs your own API key", v => _s.LyricsMusixmatch = v);
        root.Children.Add(_musix);
        var keyRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 2, 0, 2) };
        _keyBox = new PasswordBox { Width = 170, MaxLength = 128, ToolTip = "Your Musixmatch API key. It is stored encrypted for your Windows account, never in the settings file." };
        keyRow.Children.Add(_keyBox);
        keyRow.Children.Add(new Border { Width = 8 });
        keyRow.Children.Add(SmallButton("Save key", "Store the key encrypted for this Windows account", () => SaveKey(_keyBox.Password)));
        keyRow.Children.Add(SmallButton("Remove key", "Delete the saved key", () => SaveKey("")));
        root.Children.Add(keyRow);
        _keyNote = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(18, 0, 0, 4) };
        _keyNote.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        root.Children.Add(_keyNote);
        UpdateKeyNote();
        root.Children.Add(Muted("Musixmatch is not built in with a key: you create a developer account at developer.musixmatch.com and paste your own key. Their plans decide how much of each lyric is returned and whether commercial use is allowed (Drift could not check those terms from here - please read them). Its lyrics carry its copyright line, are shown as plain text and are never saved to disk. Until a key is saved this source is skipped and is not reported as a failure."));
        var serverRow = new StackPanel { Margin = new Thickness(0, 4, 0, 2) };
        serverRow.Children.Add(new TextBlock { Text = "Another LRCLIB-compatible server (optional, https)" });
        _customServer = new TextBox { VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "For example your own LRCLIB server" };
        _customServer.TextChanged += (_, _) =>
        {
            if (_loading) return;
            string text = _customServer.Text.Trim();
            bool ok = text.Length == 0 || LyricsProviders.IsAcceptableServer(text, out _);
            _serverNote.Text = ok ? "" : "Use an https:// address (http:// works only for this computer).";
            if (ok)
            {
                _s.LyricsCustomServer = text;
                Edited();
            }
        };
        serverRow.Children.Add(_customServer);
        root.Children.Add(serverRow);
        _serverNote = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        _serverNote.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        root.Children.Add(_serverNote);

        root.Children.Add(Section("Correct the song"));
        root.Children.Add(Muted("If lyrics are wrong or missing because the player reports an odd title (YouTube titles often do), tell Drift which song it is. This is remembered for that track."));
        _fixTitle = new TextBox { VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 4), ToolTip = "Song title" };
        _fixArtist = new TextBox { VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 4), ToolTip = "Artist" };
        root.Children.Add(new TextBlock { Text = "Song title" });
        root.Children.Add(_fixTitle);
        root.Children.Add(new TextBlock { Text = "Artist" });
        root.Children.Add(_fixArtist);
        var fixRow = new WrapPanel { Margin = new Thickness(0, 2, 0, 2) };
        fixRow.Children.Add(SmallButton("Use what is playing", "Fill the boxes from the track playing now", FillFixFromPlaying));
        fixRow.Children.Add(SmallButton("Search with this", "Look for lyrics for this title and artist", ApplyFix));
        fixRow.Children.Add(SmallButton("Back to automatic", "Forget the correction for this track", ClearFix));
        fixRow.Children.Add(SmallButton("Search again", "Ask every source again", RetryNow));
        fixRow.Children.Add(SmallButton("Import .lrc…", "Use a lyrics file (.lrc or .txt) from this computer for the song playing now", ImportLrc));
        fixRow.Children.Add(SmallButton("Remove imported", "Forget the imported file for the song playing now and search online again", RemoveLrc));
        fixRow.Children.Add(SmallButton("Clear saved lyrics", "Delete the lyrics Drift saved on this computer", ClearCache));
        root.Children.Add(fixRow);
        _fixNote = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 2, 0, 4) };
        _fixNote.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        root.Children.Add(_fixNote);
        root.Children.Add(Muted("Privacy: while the expanded Island shows lyrics, the song's title, artist, album and length are sent to the sources switched on above (lrclib.net and, with your key, Musixmatch). Nothing else is sent. LRCLIB results are saved on this computer so a song is looked up once; use Clear saved lyrics to delete them."));
    }

    internal string KeyNote => _keyNote.Text;

    internal string FixNote => _fixNote.Text;

    private void UpdateKeyNote() => _keyNote.Text = SecretStore.Has(LyricsProviders.MusixmatchKeyName)
        ? "A key is saved (encrypted for this Windows account)."
        : "No key saved - Musixmatch is skipped.";

    internal void SaveKey(string key)
    {
        bool ok = SecretStore.Set(LyricsProviders.MusixmatchKeyName, key);
        _keyBox.Clear();
        UpdateKeyNote();
        if (!ok) _keyNote.Text = "The key could not be saved.";
        LyricsService.Shared.Reset();
    }

    internal void FillFixFromPlaying()
    {
        MediaSessionInfo? t = LyricsService.Shared.CurrentTrack;
        if (t is null)
        {
            _fixNote.Text = "Nothing is playing in the expanded Island yet. Open the Island, play a song, then try again.";
            return;
        }

        _fixTitle.Text = t.Title;
        _fixArtist.Text = t.Artist;
        _fixNote.Text = "";
    }

    internal void ApplyFix()
    {
        MediaSessionInfo? t = LyricsService.Shared.CurrentTrack;
        if (t is null)
        {
            _fixNote.Text = "Nothing is playing in the expanded Island yet.";
            return;
        }

        if (_fixTitle.Text.Trim().Length == 0)
        {
            _fixNote.Text = "Type the song title first.";
            return;
        }

        LyricsService.Shared.SetOverride(t, _fixTitle.Text.Trim(), _fixArtist.Text.Trim());
        _fixNote.Text = "Searching with the corrected song…";
    }

    private void ClearFix()
    {
        if (LyricsService.Shared.CurrentTrack is { } t) LyricsService.Shared.ClearOverride(t);
        _fixNote.Text = "Using the song as the player reports it.";
    }

    private void ImportLrc()
    {
        if (LyricsService.Shared.CurrentTrack is not { } t) { _fixNote.Text = "Play a song first, then import its lyrics file."; return; }
        _fixNote.Text = LyricsImportDialog.Pick(t) ? "Imported: these lyrics are now used for this song." : "Nothing imported.";
    }

    private void RemoveLrc()
    {
        if (LyricsService.Shared.CurrentTrack is not { } t) return;
        _fixNote.Text = LyricsService.Shared.HasLocal(t) ? "Imported lyrics removed; searching online again." : "No imported file for this song.";
        if (LyricsService.Shared.HasLocal(t)) LyricsService.Shared.RemoveLocal(t);
    }

    private void RetryNow()
    {
        if (LyricsService.Shared.CurrentTrack is { } t) LyricsService.Shared.Retry(t);
        _fixNote.Text = "Searching again…";
    }

    private void ClearCache()
    {
        LyricsDiskCache.Shared.Clear();
        LyricsService.Shared.Reset();
        _fixNote.Text = "Saved lyrics deleted.";
    }

    private TextBlock Section(string text)
    {
        var t = new TextBlock { Text = text.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 6) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return t;
    }

    /// <summary>Fills the monitor list for the desktop Island (main monitor first) and selects the saved choice.</summary>
    private void LoadMonitorChoices()
    {
        _monitorChoices = MonitorHelper.GetMonitors().ToList();
        _desktopMonitor.Items.Clear();
        _desktopMonitor.Items.Add("Main monitor");
        foreach (MonitorInfo m in _monitorChoices) _desktopMonitor.Items.Add(m.Describe());
        MonitorInfo? picked = string.IsNullOrWhiteSpace(_s.DesktopMonitor) ? null : _monitorChoices.FirstOrDefault(m => string.Equals(m.Key, _s.DesktopMonitor, StringComparison.OrdinalIgnoreCase));
        _desktopMonitor.SelectedIndex = picked is null ? 0 : _monitorChoices.IndexOf(picked) + 1; // a monitor that is not attached shows as the main one, which is where the Island is
    }

    internal ComboBox DesktopMonitorBox => _desktopMonitor;

    private CheckBox Check(string text, Action<bool> set)
    {
        var c = new CheckBox { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, Margin = new Thickness(0, 3, 0, 3) }; // long labels wrap instead of running off the panel
        c.SetResourceReference(Control.ForegroundProperty, "Text");
        void Changed(object s, RoutedEventArgs e)
        {
            if (_loading) return;
            set(c.IsChecked == true);
            Edited();
        }

        c.Checked += Changed;
        c.Unchecked += Changed;
        return c;
    }

    private Slider SliderRow(Panel parent, string label, double min, double max, double step, Action<double> set, Func<double, string> format)
    {
        var grid = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(124) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var name = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var slider = new Slider { Minimum = min, Maximum = max, SmallChange = step, LargeChange = step * 5, VerticalAlignment = VerticalAlignment.Center };
        var value = new TextBlock { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        value.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        var pill = new Border { Child = value };
        if (TryFindResource("ValuePill") is Style vp) pill.Style = vp;
        pill.MinWidth = 56;
        pill.Margin = new Thickness(10, 0, 0, 0);
        slider.ValueChanged += (_, e) =>
        {
            value.Text = format(e.NewValue);
            if (_loading) return;
            set(e.NewValue);
            UpdateMap();
            Edited();
        };
        SetColumn(name, 0);
        SetColumn(slider, 1);
        SetColumn(pill, 2);
        grid.Children.Add(name);
        grid.Children.Add(slider);
        grid.Children.Add(pill);
        parent.Children.Add(grid);
        return slider;
    }

    private void BeginRecording()
    {
        _recording = true;
        _shortcutButton.Content = "Press the new shortcut...";
        _shortcutButton.Focus();
    }

    private void EndRecording()
    {
        if (!_recording) return;
        _recording = false;
        _shortcutButton.Content = _s.ToggleShortcut;
    }

    private void OnShortcutKey(object sender, KeyEventArgs e)
    {
        if (!_recording) return;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        e.Handled = true;
        if (key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            EndRecording();
            return;
        }

        ShortcutSpec? spec = ShortcutSpec.FromKey(key, Keyboard.Modifiers);
        if (spec is null) return; // only modifier keys so far
        _recording = false;
        ShowShortcutResult(IslandShortcut.Change(_s, spec), true);
        _shortcutButton.Content = _s.ToggleShortcut;
    }

    private void ShowShortcutResult(ShortcutResult result, bool showReset = false)
    {
        _shortcutNote.Text = result.Message;
        _shortcutNote.SetResourceReference(TextBlock.ForegroundProperty, result.Ok ? "Muted" : "Danger"); // the theme's own colours, readable in Light and Dark
        if (showReset) _shortcutButton.Content = _s.ToggleShortcut;
    }

    /// <summary>Test hook: the same path a key press in the recorder takes.</summary>
    internal ShortcutResult ApplyShortcutForTest(ShortcutSpec spec)
    {
        ShortcutResult result = IslandShortcut.Change(_s, spec);
        ShowShortcutResult(result, true);
        return result;
    }

    internal string ShortcutText => _shortcutButton.Content as string ?? "";

    internal string ShortcutNote => _shortcutNote.Text;

    private void LoadControls()
    {
        _loading = true;
        try
        {
            _enabled.IsChecked = _s.Enabled;
            _expanded.IsChecked = _s.StartExpanded;
            _hideNoMedia.IsChecked = _s.HideWhenNoMedia;
            _autoHide.IsChecked = _s.AutoHide;
            _seconds.Value = _s.AutoHideSeconds;
            _scale.Value = _s.Scale;
            IslandPreset sizePreset = IslandPresets.Find(_s.Preset);
            _expW.Value = IslandSizes.ExpandedWidth(_s, sizePreset);
            _lyrH.Value = _s.LyricsHeight;
            _compW.Value = IslandSizes.CompactWidth(_s, sizePreset);
            _compH.Value = _s.CompactExtraHeight;
            LoadLyricsText();
            _opacity.Value = _s.Opacity;
            _radius.Value = _s.CornerRadius;
            _art.IsChecked = _s.ShowArtwork;
            _progress.IsChecked = _s.ShowProgress;
            _src.IsChecked = _s.ShowSource;
            _lyricsCheck.IsChecked = _s.ShowLyrics;
            _compactLyricsCheck.IsChecked = _s.LyricsInCompact;
            _autoHideLyricsCheck.IsChecked = _s.AutoHideEmptyLyrics;
            _cSize.Value = _s.CompactLyricsSize;
            SelectFont(_cFont, _s.CompactLyricsFont);
            _cWeight.SelectedIndex = Math.Max(0, Array.IndexOf(new[] { "light", "normal", "semibold", "bold" }, _s.CompactLyricsWeight));
            _cItalic.IsChecked = _s.CompactLyricsItalic;
            _cColor.Text = _s.CompactLyricsColor;
            _favCheck.IsChecked = _s.ShowFavouriteButton;
            _adCheck.IsChecked = _s.AdHelper;
            _adAutoCheck.IsChecked = _s.AdAutoSkip;
            UpdateAdStatus();
            _artTheme.IsChecked = _s.ArtworkThemeActive;
            _script.SelectedIndex = _s.ScriptMode == LyricsScript.Urdu ? 1 : _s.ScriptMode == LyricsScript.Roman ? 2 : 0;
            _lrclib.IsChecked = _s.LyricsLrclib;
            _musix.IsChecked = _s.LyricsMusixmatch;
            _customServer.Text = _s.LyricsCustomServer;
            _shortcutOn.IsChecked = _s.ToggleShortcutEnabled;
            _shortcutButton.Content = _s.ToggleShortcut;
            _playPause?.Reload();
            _popup?.Reload();
            _quiet?.Reload();
            _focus?.Reload();
            _px.Value = _s.PositionX;
            _py.Value = _s.PositionY;
            _dx.Value = _s.DesktopX;
            _dy.Value = _s.DesktopY;
            _desktop.IsChecked = _s.DesktopEnabled;
            _fullscreen.IsChecked = _s.DesktopHideInFullscreen;
            LoadMonitorChoices();
            _startup.IsChecked = StartupRegistration.IsEnabled();
            _angle.Value = _s.GradientAngle;
            _border.IsChecked = _s.ShowBorder;
            _shadow.IsChecked = _s.ShowShadow;
            _startHex.Text = _s.GradientStart;
            _endHex.Text = _s.GradientEnd;
        }
        finally
        {
            _loading = false;
        }

        MarkSelectedPreset();
        MarkSwatches();
        RefreshSaved();
        UpdateMap();
    }

    private void OnDesktopChanged()
    {
        _loading = true;
        try
        {
            _desktop.IsChecked = _s.DesktopEnabled;
        }
        finally
        {
            _loading = false;
        }

        bool running = DesktopIslandController.Shared.IsRunning;
        bool tray = !SettingsStore.Load().CloseToTray;
        _desktopNote.Text = (running ? "Running now. It only shows while something is playing (see \"Hide while nothing is playing\")." : "Not running.")
            + (tray ? " Note: 'Close to tray' is off in Settings, so closing Drift's window also stops the desktop Island." : " Closing this window keeps Drift (and the Island) running in the tray.");
    }

    private void BuildStyleControls(StackPanel root)
    {
        var swatches = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        void AddSwatch(string key, string name, Brush fill, Action pick)
        {
            var b = new Border { Width = 38, Height = 26, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 6, 6), Background = fill, BorderThickness = new Thickness(2), Cursor = System.Windows.Input.Cursors.Hand, ToolTip = name };
            b.SetResourceReference(Border.BorderBrushProperty, "Line");
            b.MouseLeftButtonUp += (_, _) => pick();
            _swatches[key] = b;
            swatches.Children.Add(b);
        }

        AddSwatch(IslandGradients.FromPreset, "Preset surface (flat, no gradient)", new SolidColorBrush(Color.FromRgb(0x20, 0x22, 0x28)), () =>
        {
            _s.GradientKey = IslandGradients.FromPreset;
            { _s.GradientChosenByUser = true; _s.AutoArtworkTheme = false; }
            Edited();
        });
        foreach (IslandGradient g in IslandGradients.All)
        {
            IslandGradient gradient = g;
            (Point a, Point b) = IslandStyleResolver.Points(g.Angle);
            ColorMath.TryParse(g.Start, out Color c0);
            ColorMath.TryParse(g.End, out Color c1);
            AddSwatch(g.Key, g.Name, new LinearGradientBrush(c0, c1, 0) { StartPoint = a, EndPoint = b }, () =>
            {
                _s.ApplyGradient(gradient, byUser: true);
                LoadControls();
                Edited();
            });
        }

        root.Children.Add(swatches);

        ColorField Hex(Action<string> set, string defaultValue)
        {
            var field = new ColorField("", defaultValue);
            field.HexBox.TextChanged += (_, _) =>
            {
                bool ok = ColorMath.TryParse(field.HexBox.Text, out Color c);
                if (_loading || !ok) return;
                set(ColorMath.ToHex(c));
                _s.GradientKey = IslandGradients.Custom;
                { _s.GradientChosenByUser = true; _s.AutoArtworkTheme = false; }
                Edited();
            };
            return field;
        }

        var colours = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        colours.Children.Add(MutedLabel("From"));
        ColorField startField = Hex(v => _s.GradientStart = v, "#7A5CFF");
        _startHex = startField.HexBox;
        _startSwatch = startField.Swatch;
        colours.Children.Add(startField);
        colours.Children.Add(MutedLabel("To"));
        ColorField endField = Hex(v => _s.GradientEnd = v, "#2BA7FF");
        _endHex = endField.HexBox;
        _endSwatch = endField.Swatch;
        colours.Children.Add(endField);
        root.Children.Add(colours);
        root.Children.Add(Muted("Click a swatch to open the colour picker, or type a colour such as #FF7A59. Text, artwork and buttons switch between light and dark automatically so they stay readable on any gradient."));

        _angle = SliderRow(root, "Direction", 0, 360, 5, v =>
        {
            _s.GradientAngle = v;
            if (_s.GradientKey.Length > 0 && !string.Equals(_s.GradientKey, IslandGradients.Custom, StringComparison.OrdinalIgnoreCase) && IslandGradients.Find(_s.GradientKey) is { } g)
            {
                // Turning a built-in gradient keeps its colours and becomes a custom one.
                _s.GradientStart = g.Start;
                _s.GradientEnd = g.End;
                _s.GradientKey = IslandGradients.Custom;
            }

            { _s.GradientChosenByUser = true; _s.AutoArtworkTheme = false; }
        }, v => (int)v + "°");
        _border = Check("Subtle border", v => _s.ShowBorder = v);
        root.Children.Add(_border);
        _shadow = Check("Soft shadow", v => _s.ShowShadow = v);
        root.Children.Add(_shadow);

        var save = new DockPanel { Margin = new Thickness(0, 8, 0, 4) };
        var saveButton = new Button { Content = "Save style", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(6, 0, 0, 0) };
        DockPanel.SetDock(saveButton, Dock.Right);
        _styleName = new TextBox { MaxLength = 24, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "A name for this style" };
        saveButton.Click += (_, _) =>
        {
            string name = _styleName.Text.Trim();
            if (name.Length == 0) return;
            _s.SavedStyles.RemoveAll(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            _s.SavedStyles.Add(_s.ToCustomStyle(name));
            _styleName.Text = "";
            RefreshSaved();
            QueueSave();
        };
        save.Children.Add(saveButton);
        save.Children.Add(_styleName);
        root.Children.Add(save);
        _savedPanel = new WrapPanel();
        root.Children.Add(_savedPanel);
    }

    private void RefreshSaved()
    {
        _savedPanel.Children.Clear();
        foreach (IslandCustomStyle st in _s.SavedStyles.ToList())
        {
            IslandCustomStyle style = st;
            var apply = new Button { Content = style.Name, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 0, 4), ToolTip = "Use this saved style" };
            apply.Click += (_, _) =>
            {
                _s.ApplyCustomStyle(style);
                LoadControls();
                Edited();
            };
            var delete = new Button { Content = "×", Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, 8, 4), ToolTip = "Delete this saved style" };
            delete.Click += (_, _) =>
            {
                _s.SavedStyles.Remove(style);
                RefreshSaved();
                QueueSave();
            };
            _savedPanel.Children.Add(apply);
            _savedPanel.Children.Add(delete);
        }
    }

    private void MarkSwatches()
    {
        foreach ((string key, Border b) in _swatches)
        {
            bool on = string.Equals(key, _s.GradientKey, StringComparison.OrdinalIgnoreCase);
            b.SetResourceReference(Border.BorderBrushProperty, on ? "Accent" : "Line");
        }
    }

    private void UpdateMap()
    {
        Canvas.SetLeft(_dot, Math.Clamp(_s.PositionX * 160 - 6, 0, 148));
        Canvas.SetTop(_dot, Math.Clamp(_s.PositionY * 90, 0, 84));
    }

    private void FillSources(IReadOnlyList<MediaSessionInfo> sessions, MediaSessionInfo? selected)
    {
        string key = string.Join("|", sessions.Select(s => s.Id)) + "#" + _s.PreferredSourceId;
        if (key != _sourceKey)
        {
            _sourceKey = key;
            _loading = true;
            try
            {
                _sources.Items.Clear();
                _sources.Items.Add(new SourceItem("", "Automatic - whatever is playing"));
                foreach (MediaSessionInfo s in sessions) _sources.Items.Add(new SourceItem(s.Id, s.Source + (s.Title.Length > 0 ? " - " + s.Title : "")));
                if (_s.PreferredSourceId.Length > 0 && sessions.All(s => !string.Equals(s.Id, _s.PreferredSourceId, StringComparison.OrdinalIgnoreCase)))
                {
                    _sources.Items.Add(new SourceItem(_s.PreferredSourceId, SourceNames.Friendly(_s.PreferredSourceId) + " (not running now)"));
                }
            }
            finally
            {
                _loading = false;
            }

            SelectSourceItem();
        }

        RefreshCaps(sessions, selected);
    }

    private void SelectSourceItem()
    {
        _loading = true;
        try
        {
            SourceItem? match = _sources.Items.OfType<SourceItem>().FirstOrDefault(i => string.Equals(i.Id, _s.PreferredSourceId, StringComparison.OrdinalIgnoreCase));
            _sources.SelectedItem = match ?? _sources.Items.OfType<SourceItem>().FirstOrDefault();
        }
        finally
        {
            _loading = false;
        }
    }

    private void RefreshCaps() => RefreshCaps(_service.Poll(DateTime.UtcNow), SourceChooser.Pick(_service.Poll(DateTime.UtcNow), _s.PreferredSourceId));

    private void RefreshCaps(IReadOnlyList<MediaSessionInfo> sessions, MediaSessionInfo? selected)
    {
        if (sessions.Count == 0)
        {
            _capsText.Text = "No app is publishing a media session right now. Windows only lists apps that expose media controls.";
            return;
        }

        if (selected is null) return;
        string Yes(bool b) => b ? "yes" : "no";
        _capsText.Text = $"{sessions.Count} source(s) found. {selected.Source} reports - Play/Pause: {Yes(selected.Caps.CanTogglePlayPause)}, Previous: {Yes(selected.Caps.Previous)}, Next: {Yes(selected.Caps.Next)}, Seek: {Yes(selected.Caps.Seek)}. Anything marked 'no' is disabled on the Island.";
    }
}
