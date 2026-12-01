using System.IO;
using System.Text.Json;
using Drift.Audio;
using Xunit;

namespace Drift.Tests;

/// <summary>On battery the visualizers draw in their lighter power-saver mode by themselves; plugged in, or on a PC with no battery, nothing changes.</summary>
public class BatteryPowerSaverTests
{
    [Fact]
    public void LightMode_FollowsTheSettingAndThePowerSource()
    {
        try
        {
            foreach (bool onBattery in new[] { false, true })
            {
                BatteryState.ProbeForTests = () => onBattery;
                Assert.Equal(onBattery, BatteryState.LightModeFor(new VisualizerSettings { PowerSaverOnBattery = true }));
                Assert.False(BatteryState.LightModeFor(new VisualizerSettings { PowerSaverOnBattery = false }));
                Assert.True(BatteryState.LightModeFor(new VisualizerSettings { PowerSaver = true, PowerSaverOnBattery = false })); // the manual choice always wins
                Assert.True(BatteryState.LightModeFor(new VisualizerSettings { PowerSaver = true }));
            }
        }
        finally
        {
            BatteryState.ProbeForTests = null;
        }
    }

    [Fact]
    public void TheOption_IsOnByDefault_OlderFilesKeepIt_AndTurningItOffIsSaved()
    {
        Assert.True(new VisualizerSettings().PowerSaverOnBattery);
        Assert.True(JsonSerializer.Deserialize<VisualizerSettings>("{\"Fps\":30}")!.PowerSaverOnBattery);

        string path = Path.Combine(AudioFixtures.Temp(), "audio-studio.json");
        var store = new AudioStudioStore(path);
        store.Settings.Visualizer.PowerSaverOnBattery = false;
        store.Save();
        Assert.False(new AudioStudioStore(path).Settings.Visualizer.PowerSaverOnBattery);
    }

    [Fact]
    [Trait("Category", "Windows")]
    public void OnBattery_TheVisualizerUsesFewerBands_AndGoesBackWhenPluggedIn()
    {
        DynamicFixtures.Sta(() =>
        {
            try
            {
                BatteryState.ProbeForTests = () => false;
                var v = new VisualizerControl { Settings = new VisualizerSettings(), AutoCapture = false, FrameSource = () => null };
                v.Tick(0.016);
                int plugged = v.Mapper.Count;

                BatteryState.ProbeForTests = () => true;
                v.Tick(0.016);
                Assert.True(v.Mapper.Count < plugged, "fewer bands on battery");

                v.Settings.PowerSaverOnBattery = false; // the user turned the option off
                v.Tick(0.016);
                Assert.Equal(plugged, v.Mapper.Count);

                v.Settings.PowerSaverOnBattery = true;
                BatteryState.ProbeForTests = () => false; // plugged in again
                v.Tick(0.016);
                Assert.Equal(plugged, v.Mapper.Count);
            }
            finally
            {
                BatteryState.ProbeForTests = null;
            }
        });
    }

    [Fact]
    [Trait("Category", "Windows")]
    public void TheStudioCheckbox_ShowsAndSavesTheOption()
    {
        DynamicFixtures.Sta(() =>
        {
            var studio = new AudioStudio(new AudioStudioStore(Path.Combine(AudioFixtures.Temp(), "a.json")), new AudioAnalysisService(() => throw new InvalidOperationException("not needed")));
            var view = new AudioStudioView(studio);
            Assert.True(view.BatteryBox.IsChecked);
            view.BatteryBox.IsChecked = false;
            view.BatteryBox.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); // as a click does
            Assert.False(studio.Settings.Visualizer.PowerSaverOnBattery);
        });
    }
}
