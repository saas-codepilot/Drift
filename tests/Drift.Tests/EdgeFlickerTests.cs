using Drift.Audio;
using Xunit;

namespace Drift.Tests;

/// <summary>The edge visualizer must not blink while a song plays: short gaps in the audio, a band near the noise cutoff, and a flapping full-screen report are all bridged.</summary>
public class EdgeFlickerTests
{
    private const double Dt = 1 / 60.0;

    private static void Run(BandMapper m, AudioFrame? frame, VisualizerSettings s, int steps, ref long now)
    {
        for (int i = 0; i < steps; i++)
        {
            now += 16;
            m.Update(frame is null ? null : AudioFixtures.At(frame, now), s, Dt, now);
        }
    }

    [Fact]
    public void AShortGapInTheAudioFrames_DoesNotBlankTheBands_ButARealPauseStillSettles()
    {
        var m = new BandMapper(64);
        var s = new VisualizerSettings();
        long now = Environment.TickCount64;
        AudioFrame music = AudioFixtures.FrameOf(440, 0.4);

        Run(m, music, s, 90, ref now);
        float playing = m.Level;
        Assert.True(playing > 0.01f);

        // The frames stop for 0.3 s (the capture restarting, a late packet): the picture is held, not dropped. The frame also goes stale after 0.4 s,
        // so the gap is counted from when the last live frame was seen.
        Run(m, null, s, 18, ref now);
        Assert.True(m.Level >= playing * 0.95f, $"{m.Level} of {playing} after a short gap");

        Run(m, music, s, 30, ref now); // the audio is back
        Assert.True(m.Level > playing * 0.8f);

        // a real pause: nothing for seconds. It still falls away completely.
        Run(m, null, s, 240, ref now);
        Assert.Equal(0f, m.Level);
        Assert.All(m.Bands, v => Assert.Equal(0f, v));
    }

    [Fact]
    public void AMapperThatNeverHeardAnything_HoldsNothing()
    {
        var m = new BandMapper(64);
        long now = Environment.TickCount64;
        Run(m, null, new VisualizerSettings(), 30, ref now);
        Assert.Equal(0f, m.Level);
    }

    [Fact]
    public void TheNoiseGate_OpensAtOnce_ClosesSlowly_AndFullyClosesAfterwards()
    {
        var m = new BandMapper(64);
        var e = new EdgeEngine();
        var s = new VisualizerSettings();

        Array.Fill(m.Bands, 0.5f);
        for (int i = 0; i < 10; i++) e.Update(m, s, Dt);
        Assert.Equal(1.0, e.GateOpen(EdgeGroup.Treble), 3);

        Array.Fill(m.Bands, 0.05f); // below the cutoff
        for (int i = 0; i < 12; i++) e.Update(m, s, Dt); // 0.2 s
        double after200 = e.GateOpen(EdgeGroup.Treble);
        Assert.InRange(after200, 0.5, 0.7); // still mostly open: a dip between beats does not switch the edge off

        for (int i = 0; i < 40; i++) e.Update(m, s, Dt); // 0.87 s in total
        Assert.Equal(0.0, e.GateOpen(EdgeGroup.Treble), 3);

        Array.Fill(m.Bands, 0.5f); // and it opens again at once
        e.Update(m, s, Dt);
        Assert.Equal(1.0, e.GateOpen(EdgeGroup.Treble), 3);
    }

    [Fact]
    public void ANoiseFloorBelowTheCutoff_NeverOpensTheGate()
    {
        var m = new BandMapper(64);
        var e = new EdgeEngine();
        Array.Fill(m.Bands, 0.10f);
        for (int i = 0; i < 600; i++) e.Update(m, new VisualizerSettings(), Dt);
        foreach (EdgeGroup g in Enum.GetValues<EdgeGroup>()) Assert.Equal(0.0, e.GateOpen(g), 3);
    }
}
