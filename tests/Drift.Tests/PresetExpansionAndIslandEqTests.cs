using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Drift.Audio;
using Drift.Dynamic;
using Drift.Widgets;
using Xunit;

namespace Drift.Tests;

public class PresetExpansionAndIslandEqTests
{
    private static string NewPath()
    {
        string dir = AudioFixtures.Temp();
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "audio-studio.json");
    }

    private static AudioStudio NewStudio(string? path = null) =>
        new(new AudioStudioStore(path ?? NewPath()), new AudioAnalysisService(() => throw new InvalidOperationException("no audio in this test")));

    private static void Flush() => Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));

    private static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static IslandView View(AudioStudio studio, double width = 0, bool expanded = true)
    {
        var settings = new IslandSettings();
        if (width > 0) settings.ExpandedWidth = width;
        var v = new IslandView(settings, (_, _) => Task.CompletedTask, _ => { }) { Expanded = expanded, Studio = studio };
        v.Update(new[] { DynamicFixtures.Session("Spotify.exe") }, DynamicFixtures.Session("Spotify.exe"), DateTime.UtcNow, false);
        return v;
    }

    // ---------------- presets ----------------

    [Fact]
    public void TheLibraryGrewByTwentyFiveToThirty_AndKeepsEveryOriginalPresetFirst()
    {
        Assert.InRange(VisualizerPresetCatalog.Added.Count, 25, 30);
        string[] original = { "Drift Classic", "Neon Spectrum", "Deep Bass", "Crystal Highs", "Aurora Night", "Fluid Calm", "Particle Storm", "Warp Tunnel", "Edge Glow", "Minimal Mono" };
        for (int i = 0; i < original.Length; i++) Assert.Contains(original[i], VisualizerPresets.BuiltIn.Take(original.Length).Select(p => p.Name));
        Assert.Equal(VisualizerPresets.BuiltIn.Count, VisualizerPresets.BuiltIn.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(VisualizerPresets.BuiltIn, p => Assert.InRange(p.Name.Length, 3, VisualizerPresets.MaxNameLength));
    }

    [Fact]
    public void EveryPreset_HasACategory_ABlurb_ASwatch_AndAKnownStyle_AndAddedOnesCoverEveryStyle()
    {
        foreach (VisualizerPreset p in VisualizerPresets.BuiltIn)
        {
            Assert.True(VisualizerPresetCatalog.HasInfo(p.Name), p.Name + " has no catalog entry");
            Assert.Contains(VisualizerPresetCatalog.CategoryOf(p.Name), PresetCategories.All);
            Assert.NotEqual(PresetCategories.Mine, VisualizerPresetCatalog.CategoryOf(p.Name));
            Assert.False(string.IsNullOrWhiteSpace(VisualizerPresetCatalog.BlurbOf(new VisualizerSettings(), p.Name)));
            Assert.True(VisualizerSettings.IsStyle(p.Style), p.Name);
            string[] sw = VisualizerPresetCatalog.Swatch(p);
            Assert.Equal(3, sw.Length);
            Assert.All(sw, c => Assert.Matches("^#[0-9A-Fa-f]{6}$", c));
        }

        foreach ((string key, string _) in VisualizerSettings.Styles) Assert.Contains(VisualizerPresetCatalog.Added, p => p.Style == key);
        // every group has several presets
        foreach (string c in PresetCategories.All.Where(c => c != PresetCategories.Mine))
            Assert.True(VisualizerPresets.BuiltIn.Count(p => VisualizerPresetCatalog.CategoryOf(p.Name) == c) >= 3, c);
    }

    [Fact]
    public void NewPresets_AreVisuallyDistinct_ByColourStyleAndMovement()
    {
        foreach (VisualizerPreset a in VisualizerPresetCatalog.Added)
            foreach (VisualizerPreset b in VisualizerPresets.BuiltIn.Where(x => x != a))
            {
                Assert.False(a.SameAs(b.ToSettings()), a.Name + " = " + b.Name);
                bool sameFace = a.Style == b.Style && a.ColorMode == b.ColorMode && VisualizerPresetCatalog.Swatch(a).SequenceEqual(VisualizerPresetCatalog.Swatch(b))
                    && Math.Abs(a.Speed - b.Speed) < 0.01 && Math.Abs(a.Sensitivity - b.Sensitivity) < 0.01;
                Assert.False(sameFace, a.Name + " looks like " + b.Name);
            }
    }

    [Fact]
    public void Applying_EachNewPreset_ChangesTheLiveLook_WithoutTouchingFpsOrIslandOption_OrRestartingAudio()
    {
        var studio = NewStudio();
        studio.Settings.Visualizer.ShowInIsland = true;
        studio.Settings.Visualizer.PowerSaver = true;
        int raised = 0;
        studio.VisualizerChanged += () => raised++;
        foreach (VisualizerPreset p in VisualizerPresetCatalog.Added)
        {
            Assert.True(studio.ApplyVisualizerPreset(p.Name));
            VisualizerSettings v = studio.Settings.Visualizer;
            Assert.Equal(p.Name, v.Preset);
            Assert.Equal(p.Style, v.Style);
            Assert.Equal(p.ColorMode, v.ColorMode);
            Assert.Equal(p.Sensitivity, v.Sensitivity);
            Assert.False(VisualizerPresets.IsModified(v));
            Assert.True(v.ShowInIsland);
            Assert.True(v.PowerSaver);
        }

        Assert.Equal(VisualizerPresetCatalog.Added.Count, raised);
        Assert.Equal(0, studio.Analysis.Leases); // only the settings changed; nothing started or stopped listening
    }

    [Fact]
    public void ThePresetThatSuitsEachSurface_IsDecidedByItsShape_AndTheEdgeAlwaysDrawsTheEdgeShape()
    {
        foreach (VisualizerPreset p in VisualizerPresets.BuiltIn)
        {
            Assert.True(VisualizerPresetCatalog.Suits(p, VisualizerSurface.Edge));
            Assert.True(VisualizerPresetCatalog.Suits(p, VisualizerSurface.Floating));
            Assert.Equal("edge", VisualizerPresetCatalog.RenderedStyle(p, VisualizerSurface.Edge));
            Assert.Equal(p.Style, VisualizerPresetCatalog.RenderedStyle(p, VisualizerSurface.Floating));
            Assert.Equal(p.Style is not ("circular" or "tunnel"), VisualizerPresetCatalog.Suits(p, VisualizerSurface.Island));
        }

        Assert.Contains(VisualizerPresets.BuiltIn, p => VisualizerPresetCatalog.Suits(p, VisualizerSurface.Island));
    }

    [Fact]
    public void CustomPresets_Persist_AndSurviveANewBuiltInTakingTheirName()
    {
        string path = NewPath();
        var first = NewStudio(path);
        first.Settings.Visualizer.Style = "waveform";
        first.Settings.Visualizer.Sensitivity = 2.2;
        Assert.Null(VisualizerPresets.SaveCustom(first.Settings.Visualizer, "Night Drive"));
        first.SaveNow();
        var second = NewStudio(path);
        VisualizerPreset? mine = VisualizerPresets.Find(second.Settings.Visualizer, "Night Drive");
        Assert.NotNull(mine);
        Assert.Equal("waveform", mine!.Style);
        Assert.Equal(2.2, mine.Sensitivity);
        Assert.Equal(VisualizerPresets.BuiltIn.Count + 1, VisualizerPresets.Names(second.Settings.Visualizer).Count());

        // A file saved before the milestone: the user's own preset happens to be called "Sunset Glow", a name that is now built in. It must not be lost or replaced.
        var old = new AudioStudioSettings();
        old.Visualizer.Preset = "Sunset Glow";
        old.Visualizer.Custom.Add(new VisualizerPreset("Sunset Glow", "particles", 1.9, 0.3, 40, 9000, 1.7, 0.2, "single", "#123456", false));
        string legacy = NewPath();
        File.WriteAllText(legacy, JsonSerializer.Serialize(old));
        var migrated = NewStudio(legacy);
        VisualizerSettings v = migrated.Settings.Visualizer;
        Assert.Single(v.Custom);
        Assert.Equal("Sunset Glow (mine)", v.Custom[0].Name);
        Assert.Equal("particles", v.Custom[0].Style);
        Assert.Equal("#123456", v.Custom[0].SingleColor);
        Assert.Equal("Sunset Glow (mine)", v.Preset); // the selection followed the user's own look
        Assert.Equal("edge", VisualizerPresets.Find(v, "Sunset Glow")!.Style); // the built-in one is untouched
        Assert.Equal(VisualizerPresets.BuiltIn.Count + 1, VisualizerPresets.Names(v).Count());
        migrated.SaveNow();
        Assert.Equal("Sunset Glow (mine)", NewStudio(legacy).Settings.Visualizer.Custom[0].Name); // stable on the next start
    }

    [Fact]
    public void ThePicker_ShowsEveryPreset_FiltersByGroupAndSurface_AndAppliesLikeTheList()
    {
        DynamicFixtures.Sta(() =>
        {
            var studio = NewStudio();
            VisualizerPresets.SaveCustom(studio.Settings.Visualizer, "Mine One");
            var picker = new VisualizerPresetPicker(studio);
            Assert.Equal(VisualizerPresets.BuiltIn.Count + 1, picker.Cards.Count);
            Assert.Equal(VisualizerPresets.Names(studio.Settings.Visualizer).Count(), picker.Cards.Select(c => (string)c.Tag).Distinct().Count());
            Assert.Contains(picker.Chips, c => (string)c.Tag == PresetCategories.Mine); // the user's own group appears when there is one

            picker.Category = PresetCategories.Bass;
            Assert.NotEmpty(picker.Cards);
            Assert.All(picker.Cards, c => Assert.Equal(PresetCategories.Bass, VisualizerPresetCatalog.CategoryOf((string)c.Tag)));
            picker.Category = "";
            picker.Surface = VisualizerSurface.Island;
            Assert.DoesNotContain(picker.Cards, c => VisualizerPresets.Find(studio.Settings.Visualizer, (string)c.Tag)!.Style is "circular" or "tunnel");
            picker.Surface = null;

            Click(picker.Cards.First(c => (string)c.Tag == "Cyberpunk"));
            Assert.Equal("Cyberpunk", studio.Settings.Visualizer.Preset);
            Assert.True(VisualizerPresets.Find(studio.Settings.Visualizer, "Cyberpunk")!.SameAs(studio.Settings.Visualizer));
            Assert.Contains("selected", System.Windows.Automation.AutomationProperties.GetName(picker.Cards.First(c => (string)c.Tag == "Cyberpunk")));
            Assert.False(picker.Choose("No such preset"));
        });
    }

    [Fact]
    public void ThePicker_FollowsChangesMadeElsewhere_AndAudioStudioShowsIt()
    {
        DynamicFixtures.Sta(() =>
        {
            var studio = NewStudio();
            var picker = new VisualizerPresetPicker(studio);
            picker.Attach();
            studio.ApplyVisualizerPreset("Ocean Drift"); // e.g. from the floating window's menu
            Flush();
            Assert.Equal("Ocean Drift", picker.SelectedName);
            Assert.Contains("selected", System.Windows.Automation.AutomationProperties.GetName(picker.Cards.First(c => (string)c.Tag == "Ocean Drift")));
            picker.Detach();

            var modes = new VisualizerModes(studio, () => new[] { new MonitorInfo(new Rect(0, 0, 1920, 1080), "A", true, 0) }, (_, _) => new NullSurface(), () => new NullSurface());
            var view = new AudioStudioView(studio, modes);
            Assert.Equal(VisualizerPresets.BuiltIn.Count, view.PresetPicker.Cards.Count);
            Click(view.PresetPicker.Cards.First(c => (string)c.Tag == "Warp Tunnel"));
            view.ReloadForTest(); // the open window would do this when the change event reaches its dispatcher
            Assert.Equal("Warp Tunnel", view.VizPresetBox.SelectedItem as string);
        });
    }

    private sealed class NullSurface : IModeSurface
    {
        public void Place(Rect pixels) { }
        public void Show() { }
        public void Refresh() { }
        public void Dispose() { }
    }

    // ---------------- Island equalizer ----------------

    [Fact]
    public void TheExpandedIsland_HasAnEqualizerButton_ThatShowsOnOrOff_AndOpensAllTenBands()
    {
        DynamicFixtures.Sta(() =>
        {
            var studio = NewStudio();
            IslandView v = View(studio);
            Assert.True(v.Parts().ContainsKey("eqToggle"));
            Assert.True(v.Parts().ContainsKey("presetsToggle"));
            Assert.Contains("EQ ON", Text(v.EqButton));
            Assert.Null(v.EqPanel);
            Click(v.EqButton);
            Assert.NotNull(v.EqPanel);
            Assert.True(v.Parts().ContainsKey("eqPanel"));
            Assert.Equal(EqBands.Count, v.EqPanel!.Bands.Count);
            Assert.NotNull(v.EqPanel.Preamp);
            Assert.Equal("EQ ON", v.EqPanel.PowerText);
            Click(v.EqButton);
            Assert.Null(v.EqPanel); // closes again
        });
    }

    private static string Text(Button b) => string.Concat(((StackPanel)b.Content).Children.OfType<TextBlock>().Select(t => t.Text));

    [Fact]
    public void MovingABand_ChangesTheOneEngineAndTheSavedSetting_Immediately()
    {
        DynamicFixtures.Sta(() =>
        {
            var studio = NewStudio();
            IslandView v = View(studio);
            Click(v.EqButton);
            IslandEqPanel panel = v.EqPanel!;
            panel.Bands[3].SimulateUserSet(6);
            panel.Preamp.SimulateUserSet(-3);
            Assert.Equal(6, studio.Settings.Equalizer.Bands[3]);
            Assert.Equal(-3, studio.Settings.Equalizer.PreampDb);
            Assert.Equal(6, studio.Eq.Settings.Bands[3]); // the same engine Audio Studio and the Drift Player use
            Assert.Equal(-3, studio.Eq.Settings.PreampDb);
            for (int i = 0; i < EqBands.Count; i++) if (i != 3) Assert.Equal(0, studio.Settings.Equalizer.Bands[i]);
            Assert.True(v.EqPanel is not null && v.Expanded); // the Island stayed open and the panel is still there
            studio.SaveNow();
            Assert.Equal(6, NewStudio(studio.Store.FilePath).Settings.Equalizer.Bands[3]); // persisted
        });
    }

    [Fact]
    public void BandValues_AreClampedAndSnapped_AndTheDragMath_RunsFromBottomToTop()
    {
        DynamicFixtures.Sta(() =>
        {
            var band = new IslandEqBand(false, System.Windows.Media.Brushes.White);
            Assert.Equal(-12, band.ValueAtFraction(-1));
            Assert.Equal(12, band.ValueAtFraction(5));
            Assert.Equal(0, band.ValueAtFraction(0.5));
            Assert.Equal(6, band.ValueAtFraction(0.75));
            Assert.Equal(0.5, band.ValueAtFraction(0.5 + 0.5 / 24)); // half-dB steps
            band.Value = 99;
            Assert.Equal(12, band.Value);
            band.Value = double.NaN;
            Assert.Equal(0, band.Value);
            double seen = double.NaN;
            band.Changing += d => seen = d;
            band.SimulateUserSet(-40);
            Assert.Equal(-12, seen);
        });
    }

    [Fact]
    public void ThePowerSwitch_FlipsTheSameSettingAsAudioStudio_AndBothShowIt()
    {
        DynamicFixtures.Sta(() =>
        {
            var studio = NewStudio();
            var modes = new VisualizerModes(studio, () => new[] { new MonitorInfo(new Rect(0, 0, 1920, 1080), "A", true, 0) }, (_, _) => new NullSurface(), () => new NullSurface());
            var studioView = new AudioStudioView(studio, modes);
            IslandView v = View(studio);
            v.FollowStudio();
            Click(v.EqButton);
            Assert.True(studioView.EnabledBox.IsChecked);

            Click(v.EqPanel!.PowerButton);
            Assert.False(studio.Settings.Equalizer.Enabled);
            Assert.False(studio.Eq.Settings.Enabled);
            Assert.Equal("EQ OFF", v.EqPanel.PowerText);
            Assert.Contains("EQ OFF", Text(v.EqButton));
            studioView.SyncEqualizerForTest();
            Assert.False(studioView.EnabledBox.IsChecked); // Audio Studio shows what the Island did

            // and the other way: Audio Studio switches it back on, the Island's label follows
            studio.EditEqualizer(s => s.Enabled = true, studioView);
            Flush();
            Assert.Contains("EQ ON", Text(v.EqButton));
        });
    }

    [Fact]
    public void ChangesInAudioStudio_AppearInTheOpenIslandPanel_AndTheOtherWayRound()
    {
        DynamicFixtures.Sta(() =>
        {
            var studio = NewStudio();
            var modes = new VisualizerModes(studio, () => new[] { new MonitorInfo(new Rect(0, 0, 1920, 1080), "A", true, 0) }, (_, _) => new NullSurface(), () => new NullSurface());
            var studioView = new AudioStudioView(studio, modes);
            IslandView v = View(studio);
            Click(v.EqButton);
            IslandEqPanel panel = v.EqPanel!;
            panel.Attach();

            studioView.Bands[7].Value = 5; // the user drags the 4k slider in Audio Studio
            Flush();
            Assert.Equal(5, studio.Settings.Equalizer.Bands[7]);
            Assert.Equal(5, panel.Bands[7].Value);

            panel.Bands[1].SimulateUserSet(-4); // and then a band on the Island
            studioView.SyncEqualizerForTest();
            Assert.Equal(-4, studioView.Bands[1].Value);
            Assert.Equal(5, studioView.Bands[7].Value); // nothing else moved
        });
    }

    [Fact]
    public void IslandPresets_UseTheSameEqPresets_StepResetAndShowModified()
    {
        DynamicFixtures.Sta(() =>
        {
            var studio = NewStudio();
            studio.Settings.Equalizer.Custom.Add(new EqPreset("My Mix", 0, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1));
            IslandView v = View(studio);
            Click(v.EqButton);
            IslandEqPanel p = v.EqPanel!;
            Assert.Equal("Flat", p.PresetText);
            Click(p.NextPresetButton);
            Assert.Equal("Bass Boost", studio.Settings.Equalizer.Preset);
            Assert.Equal(EqPresets.BuiltIn.First(x => x.Name == "Bass Boost").Bands, studio.Settings.Equalizer.Bands);
            Assert.Equal(6, p.Bands[0].Value);
            Click(p.PreviousPresetButton);
            Click(p.PreviousPresetButton); // wraps past Flat to the last one, the user's own preset
            Assert.Equal("My Mix", studio.Settings.Equalizer.Preset);
            Assert.Equal(1, studio.Eq.Settings.Bands[9]);

            p.Bands[0].SimulateUserSet(-5);
            Assert.EndsWith("*", p.PresetText); // changed from the preset
            Assert.True(p.ResetButton.IsEnabled);
            Click(p.ResetButton);
            Assert.Equal(1, studio.Settings.Equalizer.Bands[0]);
            Assert.False(p.ResetButton.IsEnabled);
        });
    }

    [Fact]
    public void TheIslandPreview_DoesNotTouchTheRealEqualizer()
    {
        DynamicFixtures.Sta(() =>
        {
            var studio = NewStudio();
            var v = new IslandView(new IslandSettings(), (_, _) => Task.CompletedTask, _ => { }) { Expanded = true, Studio = studio };
            v.Update(new[] { DynamicFixtures.Session("Spotify.exe") }, DynamicFixtures.Session("Spotify.exe"), DateTime.UtcNow, true);
            Assert.False(v.EqButton.IsEnabled);
            Assert.False(v.PresetsButton.IsEnabled);
            Click(v.EqButton);
            Assert.Null(v.EqPanel);
            Assert.True(studio.Settings.Equalizer.Enabled);
        });
    }

    [Fact]
    public void IslandPresetPanel_StepsAndPicks_AndTheEdgeButtonAndOtherControlsStillWork()
    {
        DynamicFixtures.Sta(() =>
        {
            var studio = NewStudio();
            IslandView v = View(studio);
            Click(v.PresetsButton);
            Assert.NotNull(v.PresetPanel);
            IslandPresetPanel panel = v.PresetPanel!;
            Assert.Equal(studio.Settings.Visualizer.Preset, panel.NameText);
            Click(panel.Next);
            Assert.Equal(VisualizerPresets.BuiltIn[1].Name, studio.Settings.Visualizer.Preset);
            Click(panel.Prev);
            Click(panel.Prev);
            Assert.Equal(VisualizerPresets.BuiltIn[^1].Name, studio.Settings.Visualizer.Preset);
            Click(panel.Picker.Cards.First(c => (string)c.Tag == "Club Night"));
            Assert.Equal("Club Night", studio.Settings.Visualizer.Preset);
            Assert.Equal("bars", studio.Settings.Visualizer.Style);

            // the other expanded controls are all still there, and the two panels can be open together
            Click(v.EqButton);
            foreach (string part in new[] { "play", "next", "prev", "volume", "lyricsToggle", "edgeToggle", "eqToggle", "presetsToggle", "eqPanel", "presetPanel", "title", "artist" })
                Assert.True(v.Parts().ContainsKey(part), part);
        });
    }

    [Theory]
    [InlineData(300)]
    [InlineData(376)]
    [InlineData(520)]
    [InlineData(760)]
    public void TheEqualizerAndPresetPanels_NeverOverlap_AtAnyIslandWidth(double width)
    {
        DynamicFixtures.Sta(() =>
        {
            var studio = NewStudio();
            IslandView v = View(studio, width);
            Click(v.EqButton);
            Click(v.PresetsButton);
            v.Measure(new Size(width + 200, 5000));
            v.Arrange(new Rect(v.DesiredSize));
            v.UpdateLayout();

            Rect Bounds(FrameworkElement e) => e.TransformToAncestor(v).TransformBounds(new Rect(e.RenderSize));
            static bool Overlap(Rect a, Rect b) => a.Left < b.Right - 0.5 && b.Left < a.Right - 0.5 && a.Top < b.Bottom - 0.5 && b.Top < a.Bottom - 0.5;

            Rect eq = Bounds(v.EqButton), presets = Bounds(v.PresetsButton), edge = Bounds(v.EdgeButton);
            Assert.False(Overlap(eq, presets));
            Assert.False(Overlap(eq, edge));
            Assert.False(Overlap(presets, edge));

            IslandEqPanel panel = v.EqPanel!;
            Rect panelRect = Bounds(panel);
            Assert.True(panelRect.Left >= -0.5 && panelRect.Right <= v.ActualWidth + 0.5, "the panel fits the Island");
            Rect[] bands = panel.Bands.Select(Bounds).ToArray();
            for (int i = 0; i < bands.Length; i++)
            {
                Assert.True(bands[i].Width >= 12, $"band {i} is {bands[i].Width}px wide");
                Assert.True(bands[i].Left >= panelRect.Left - 0.5 && bands[i].Right <= panelRect.Right + 0.5);
                for (int j = i + 1; j < bands.Length; j++) Assert.False(Overlap(bands[i], bands[j]), $"bands {i} and {j} overlap");
            }

            Rect[] cards = v.PresetPanel!.Picker.Cards.Select(Bounds).ToArray();
            Assert.NotEmpty(cards);
            Rect presetRect = Bounds(v.PresetPanel);
            for (int i = 0; i < cards.Length; i++)
            {
                Assert.True(cards[i].Right <= presetRect.Right + 0.5, "a card is cut off on the right");
                for (int j = i + 1; j < Math.Min(cards.Length, i + 12); j++) Assert.False(Overlap(cards[i], cards[j]));
            }

            Assert.False(Overlap(panelRect, presetRect)); // the two panels stack
            foreach (Button b in new[] { v.PlayPauseButton, v.NextButton, v.PreviousButton }) Assert.False(Overlap(Bounds(b), panelRect));
        });
    }

    [Fact]
    public void TheEqualizerPanel_StopsListeningWhenItGoesAway()
    {
        DynamicFixtures.Sta(() =>
        {
            var studio = NewStudio();
            IslandView v = View(studio);
            v.FollowStudio();
            Click(v.EqButton);
            IslandEqPanel panel = v.EqPanel!;
            panel.Attach();
            panel.Detach();
            v.UnfollowStudio();
            studio.EditEqualizer(s => s.Bands[0] = 4, null);
            Flush();
            Assert.Equal(0, panel.Bands[0].Value); // detached: no longer redrawn from the settings
            panel.Attach();
            panel.Refresh();
            Assert.Equal(4, panel.Bands[0].Value);
        });
    }
}
