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
    private UIElement BuildCompact(IslandPreset preset)
    {
        var grid = new Grid { Width = IslandSizes.CompactWidth(_settings, preset), Margin = CompactMargin(preset) };
        _compactGrid = grid;
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                           // 0 artwork
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });     // 1 text
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                           // 2 Skip ad (only during an ad)
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                           // 3 heart
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                           // 4 equaliser
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                           // 5 play
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                           // 6 next
        _artHolder.Margin = new Thickness(0, 0, 10, 0);
        Grid.SetColumn(_artHolder, 0);
        grid.Children.Add(_artHolder);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _title } };
        if (_settings.ShowSource || preset.Layout != IslandPreset.Pill) text.Children.Add(_artist);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        Grid.SetColumn(AdSkipButton, 2);
        grid.Children.Add(AdSkipButton);
        if (_settings.ShowFavouriteButton)
        {
            Grid.SetColumn(FavouriteButton, 3);
            grid.Children.Add(FavouriteButton);
        }

        _equalizer = MakeEqualizer();
        Grid.SetColumn(_equalizer, 4);
        grid.Children.Add(_equalizer);
        Grid.SetColumn(PlayPauseButton, 5);
        grid.Children.Add(PlayPauseButton);
        Grid.SetColumn(NextButton, 6);
        grid.Children.Add(NextButton);

        if (_settings.ShowProgress && preset.Layout == IslandPreset.Bar)
        {
            var outer = new StackPanel();
            outer.Children.Add(grid);
            _bar.Margin = new Thickness(16, 0, 16, 8);
            outer.Children.Add(_bar);
            return outer;
        }

        return grid;
    }

    private UIElement BuildExpanded(IslandPreset preset)
    {
        var root = new StackPanel { Width = IslandSizes.ExpandedWidth(_settings, preset), Margin = new Thickness(18, 16, 18, 26) }; // the bottom edge leaves room for the resize grip
        _expandedRoot = root;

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
        if (_settings.ShowSource)
        {
            var chip = new Border
            {
                CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 2, 9, 2), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
                Background = new SolidColorBrush(Color.FromArgb(0x2A, 0x80, 0x80, 0x80)),
                Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _dot, _source } },
            };
            text.Children.Add(chip);
        }

        Grid.SetColumn(text, 1);
        top.Children.Add(text);

        var corner = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        corner.Children.Add(CollapseButton);
        corner.Children.Add(HideButton);
        Grid.SetColumn(corner, 2);
        top.Children.Add(corner);
        root.Children.Add(top);

        var adRow = new Grid();
        adRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        adRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_adText, 0);
        Grid.SetColumn(AdSkipButton, 1);
        adRow.Children.Add(_adText);
        adRow.Children.Add(AdSkipButton);
        _adBanner = new Border
        {
            CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 6, 6, 6), Margin = new Thickness(0, 12, 0, 0),
            Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xB0, 0x20)), Visibility = Visibility.Collapsed, Child = adRow,
        };
        root.Children.Add(_adBanner);

        _chips = new StackPanel { Orientation = Orientation.Horizontal };
        _chipScroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _chips, Focusable = false, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
        root.Children.Add(_chipScroll);

        _miniViz = new Audio.VisualizerControl(mini: true) { Height = 56, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
        root.Children.Add(_miniViz);

        if (_settings.ShowProgress)
        {
            _bar.Margin = new Thickness(0, 14, 0, 2);
            root.Children.Add(_bar);
            var times = new Grid();
            times.Children.Add(_elapsed);
            times.Children.Add(_remaining);
            root.Children.Add(times);
        }

        var transport = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
        foreach (Button b in new[] { PreviousButton, BackButton, PlayPauseButton, ForwardButton, NextButton })
        {
            b.Margin = new Thickness(4, 0, 4, 0);
            transport.Children.Add(b);
        }

        root.Children.Add(transport);

        var volumeRow = new Grid { Margin = new Thickness(2, 8, 0, 0) };
        volumeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        volumeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        volumeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        volumeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        volumeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var speaker = new TextBlock { Text = "\uE767", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 13, Foreground = _fgDim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        SetColumn(speaker, 0);
        SetColumn(_volume, 1);
        _volume.Margin = new Thickness(0, 0, 12, 0);
        SetColumn(FavouriteButton, 2);
        SetColumn(LyricsButton, 3);
        SetColumn(EdgeButton, 4);
        volumeRow.Children.Add(speaker);
        volumeRow.Children.Add(_volume);
        if (_settings.ShowFavouriteButton) volumeRow.Children.Add(FavouriteButton);
        volumeRow.Children.Add(LyricsButton);
        volumeRow.Children.Add(EdgeButton);
        root.Children.Add(volumeRow);

        // Equalizer and visualizer presets: two buttons that wrap rather than overlap when the Island is narrow, and a panel under them while one is open.
        var tools = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        tools.Children.Add(EqButton);
        tools.Children.Add(PresetsButton);
        root.Children.Add(tools);
        _eqPanel = null;
        _presetPanel = null;
        if (_eqOpen && !_sample)
        {
            _eqPanel = new IslandEqPanel(Studio, _fg, _fgDim, () => Template(), () => Interacted?.Invoke());
            _eqPanel.Edited += RefreshEq; // the EQ ON/OFF label under the panel changes in the same moment
            root.Children.Add(_eqPanel);
        }

        if (_presetsOpen && !_sample)
        {
            _presetPanel = new IslandPresetPanel(Studio, _fg, _fgDim, () => Template(), () => Interacted?.Invoke());
            root.Children.Add(_presetPanel);
        }

        if (_settings.ShowLyrics)
        {
            _lyrics = new LyricsPanel(_fg, _fgDim, _settings.LyricsText, _settings.LyricsHeight) { Margin = new Thickness(0, 10, 0, 0), Script = _settings.ScriptMode };
            _lyrics.ScriptChosen += m =>
            {
                Interacted?.Invoke();
                _settings.LyricsDisplay = IslandSettings.ScriptKey(m);
                SettingsEdited?.Invoke(); // saved by the host; the panel has already redrawn itself, nothing is fetched again
            };
            _lyrics.RetryRequested += () =>
            {
                Interacted?.Invoke();
                if (_session is { } now) LyricsRetry?.Invoke(now);
            };
            _lyrics.ImportRequested += () =>
            {
                Interacted?.Invoke();
                if (_session is { } now) LyricsImport?.Invoke(now);
            };
            _lyrics.PossibleChosen += pick =>
            {
                Interacted?.Invoke();
                if (_session is { } now) LyricsChoose?.Invoke(now, pick);
            };
            root.Children.Add(_lyrics);
        }

        return root;
    }
}
