using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using Drift.Audio;
using Xunit;

namespace Drift.Tests;

// ---------------------------------------------------------------- the mouse option

public sealed class MouseEndRuleTests
{
    [Fact]
    public void BeforeTheGracePeriod_NothingCounts()
    {
        var rule = new MouseEndRule();
        Assert.False(rule.Observe((0, 0), armed: false));
        Assert.False(rule.Observe((500, 500), armed: false)); // the click or key that started the saver, a mouse still settling
    }

    [Fact]
    public void ANudgeIsIgnored_ARealMoveEndsTheSaver()
    {
        var rule = new MouseEndRule();
        Assert.False(rule.Observe((800, 450), armed: true)); // where the pointer rests: the starting point
        Assert.False(rule.Observe((805, 455), armed: true)); // jitter, a bumped desk
        Assert.False(rule.Observe((800 + MouseEndRule.Threshold, 450), armed: true)); // exactly at the threshold: still not
        Assert.True(rule.Observe((800 + MouseEndRule.Threshold + 1, 450), armed: true));
    }

    [Fact]
    public void TheStartingPointIsWhereThePointerWasWhenTheSaverWasReady()
    {
        var rule = new MouseEndRule();
        rule.Observe((0, 0), armed: false);
        Assert.False(rule.Observe((300, 300), armed: true)); // moved before it was ready: this is the new starting point, not a move
        Assert.False(rule.Observe((302, 301), armed: true));
        Assert.True(rule.Observe((330, 300), armed: true));
    }
}

[Collection("SettingsFolder")]
public sealed class MouseOptionSettingTests : IDisposable
{
    private readonly string _original = SettingsStore.FolderPath;
    private readonly string _folder = M1Folders.New();

    public MouseOptionSettingTests() => SettingsStore.FolderPath = _folder;

    public void Dispose()
    {
        SettingsStore.FolderPath = _original;
        M1Folders.Delete(_folder);
    }

    [Fact]
    public void ItIsOffByDefault_SoTheIslandCanBeUsedWithTheMouse_AndTheChoiceIsKept()
    {
        Assert.False(new SaverSettings().EndOnMouseMove);
        Assert.False(SettingsStore.Load().EndOnMouseMove);
        File.WriteAllText(SettingsStore.FilePath, "{\"Muted\":true}"); // a settings file from before the option existed
        Assert.False(SettingsStore.Load().EndOnMouseMove);

        Assert.True(SettingsStore.Update(s => s.EndOnMouseMove = true));
        Assert.True(SettingsStore.Load().EndOnMouseMove);
    }
}

// ---------------------------------------------------------------- names for screen readers

public sealed class AccessibleNamesTests
{
    /// <summary>The name a screen reader is given (what UI Automation reports), or the label's text when the control is labelled by one.</summary>
    private static string Spoken(FrameworkElement e)
    {
        AutomationPeer peer = UIElementAutomationPeer.CreatePeerForElement(e);
        string name = peer.GetName();
        if (string.IsNullOrWhiteSpace(name) && AutomationProperties.GetLabeledBy(e) is TextBlock label) name = label.Text;
        return name;
    }

    private static TextBlock Glyph(string g) => new() { Text = g, FontFamily = new FontFamily("Segoe MDL2 Assets") };

    [Fact]
    public void IconButtons_SlidersAndBoxes_GetARealName_AndTextButtonsKeepTheirOwn()
    {
        DynamicFixtures.Sta(() =>
        {
            var play = new Button { Content = Glyph("\uE768"), ToolTip = "Play" };
            var idOnly = new Button { Content = Glyph("\uE711"), Tag = "chrome.exe#2" }; // an internal id must never be read out
            var caption = new Button { Content = new StackPanel { Children = { Glyph("\uE710"), new TextBlock { Text = "Add widget" } } } };
            var text = new Button { Content = "Install as my Windows screen saver", ToolTip = "Copies Drift and selects it in Windows" };
            var search = new TextBox { Tag = "Search widgets and styles" };
            var label = new TextBlock { Text = "Start after" };
            var minutes = new ComboBox();
            var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { label, minutes, new TextBlock { Text = "minutes" } } };
            var volume = new Slider { ToolTip = "Volume" };
            var root = new StackPanel { Children = { play, idOnly, caption, text, search, row, volume } };
            Window w = M3Ui.Host(root);
            AccessibleNames.Watch(w); // as every Drift window with controls does
            try
            {
                int before = AccessibleNames.Named;
                w.Show();
                M3Ui.Settle();
                Assert.True(AccessibleNames.Named > before, "the Loaded hook named no control");
                string own = AccessibleNames.OwnText(play) ?? "(null)";
                Assert.True(AutomationProperties.GetName(play) == "Play",
                    $"name '{AutomationProperties.GetName(play)}', own text '{string.Join(",", own.Select(c => ((int)c).ToString("X4")))}' readable {AccessibleNames.Readable(own)}, " +
                    $"bound {BindingOperations.IsDataBound(play, AutomationProperties.NameProperty)}, labelled {AutomationProperties.GetLabeledBy(play) is not null}, " +
                    $"tooltip '{play.ToolTip}', loaded {play.IsLoaded}, name-for '{AccessibleNames.NameFor(play, play.ToolTip)}'");
                Assert.Equal("Play", Spoken(play));
                Assert.Equal("Add widget", Spoken(caption));
                Assert.Equal("Install as my Windows screen saver", Spoken(text)); // its own text, not the tooltip
                Assert.Equal("Search widgets and styles", Spoken(search));
                Assert.Equal("Start after", Spoken(minutes));
                Assert.Equal("Volume", Spoken(volume));
                Assert.DoesNotContain("chrome.exe", Spoken(idOnly), StringComparison.Ordinal); // an internal id is never made into a name
                // Nothing readable to go on (no tooltip, no text): no name is invented, and the audit lists it so it can be given a tooltip.
                Assert.Contains(AccessibleNames.Unnamed(root), u => u.StartsWith("Button", StringComparison.Ordinal));
                Assert.Single(AccessibleNames.Unnamed(root));

                play.ToolTip = "Pause"; // the button changes with the playback state
                Assert.Equal("Pause", Spoken(play));
            }
            finally
            {
                w.Close();
            }
        });
    }

    [Fact]
    public void EveryControlInAudioStudio_HasANameAScreenReaderCanRead()
    {
        DynamicFixtures.Sta(() =>
        {
            var studio = new AudioStudio(new AudioStudioStore(Path.Combine(AudioFixtures.Temp(), "audio-studio.json")), new AudioAnalysisService(() => throw new InvalidOperationException("no device")));
            var view = new AudioStudioView(studio);
            Window w = M3Ui.Host(new ScrollViewer { Content = view });
            AccessibleNames.Watch(w);
            w.Width = 1200;
            w.Height = 900;
            try
            {
                w.Show();
                for (int i = 0; i < 4; i++) // past the shortest time between two passes, so controls added after the first pass are covered too
                {
                    M3Ui.Settle();
                    Thread.Sleep(450);
                }

                M3Ui.Settle();
                var missing = new List<string>();
                void Walk(DependencyObject d)
                {
                    // Parts of a control's own template (a slider's step buttons, a combo box's drop-down toggle) are read as part of that control.
                    if (d is FrameworkElement f && f.IsVisible && f.TemplatedParent is null && f is ButtonBase or Slider or ComboBox or TextBox && !AccessibleNames.Readable(Spoken(f)))
                        missing.Add($"{f.GetType().Name} (content: {(f as ContentControl)?.Content}, tooltip: {f.ToolTip})");
                    for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Walk(VisualTreeHelper.GetChild(d, i));
                }

                Walk(view);
                Assert.True(missing.Count == 0, "Controls a screen reader cannot name:\n" + string.Join("\n", missing));
            }
            finally
            {
                w.Close();
            }
        });
    }
}

// ---------------------------------------------------------------- the Light theme

public sealed class LightThemeTests
{
    [Fact]
    public void TheVisualizerCategoryChips_FollowTheThemesTextColours()
    {
        DynamicFixtures.Sta(() =>
        {
            var studio = new AudioStudio(new AudioStudioStore(Path.Combine(AudioFixtures.Temp(), "audio-studio.json")), new AudioAnalysisService(() => throw new InvalidOperationException("no device")));
            var picker = new VisualizerPresetPicker(studio);
            Window w = M3Ui.Host(picker);
            var lightText = new SolidColorBrush(Color.FromRgb(0x1A, 0x1C, 0x22));
            var lightMuted = new SolidColorBrush(Color.FromRgb(0x5A, 0x5E, 0x6A));
            w.Resources["Text"] = lightText; // what the Light theme provides
            w.Resources["Muted"] = lightMuted;
            w.Background = Brushes.White;
            try
            {
                w.Show();
                M3Ui.Settle();
                List<TextBlock> chips = new();
                void Walk(DependencyObject d)
                {
                    if (d is Button { Content: TextBlock tb } b && b.Tag is string && tb.FontSize == 11) chips.Add(tb);
                    for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Walk(VisualTreeHelper.GetChild(d, i));
                }

                Walk(picker);
                Assert.NotEmpty(chips);
                Assert.All(chips, tb => Assert.True(ReferenceEquals(tb.Foreground, lightText) || ReferenceEquals(tb.Foreground, lightMuted),
                    $"chip '{tb.Text}' is drawn in {tb.Foreground}, not in the theme's text colours"));
                Assert.DoesNotContain(chips, tb => tb.Foreground is SolidColorBrush { Color: var c } && c == Colors.White); // invisible on white
            }
            finally
            {
                w.Close();
            }
        });
    }

    [Fact]
    public void InTheIsland_TheChipsKeepTheIslandsOwnColours()
    {
        DynamicFixtures.Sta(() =>
        {
            var studio = new AudioStudio(new AudioStudioStore(Path.Combine(AudioFixtures.Temp(), "audio-studio.json")), new AudioAnalysisService(() => throw new InvalidOperationException("no device")));
            var fg = new SolidColorBrush(Colors.White);
            var dim = new SolidColorBrush(Colors.LightGray);
            var picker = new VisualizerPresetPicker(studio, fg, dim, compact: true);
            Window w = M3Ui.Host(picker);
            try
            {
                w.Show();
                M3Ui.Settle();
                var chips = new List<Button>();
                void Walk(DependencyObject d)
                {
                    if (d is Button { Content: TextBlock tb } b && b.Tag is string && tb.FontSize == 11) chips.Add(b);
                    for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Walk(VisualTreeHelper.GetChild(d, i));
                }

                Walk(picker);
                Assert.NotEmpty(chips);
                Assert.All(chips, b => Assert.True(ReferenceEquals(((TextBlock)b.Content).Foreground, fg) || ReferenceEquals(((TextBlock)b.Content).Foreground, dim)));
                Assert.All(chips, b => Assert.False(b.Focusable)); // the Island never takes the keyboard
            }
            finally
            {
                w.Close();
            }
        });
    }
}
