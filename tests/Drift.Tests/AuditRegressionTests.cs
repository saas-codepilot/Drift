using Drift.Audio;
using Drift.Troubleshooting;
using Xunit;

namespace Drift.Tests;

/// <summary>Regression tests from the stability audit of build 44d36ad.</summary>
public class AuditRegressionTests
{
    private sealed class Cap : ILoopbackCapture
    {
        public bool EmitOnDispose;
        public int SampleRate => 48000;
        public int Channels => 1;
        public event Action<float[], int>? Samples;
        public event Action<Exception?>? Stopped;
        public void Start() { }
        public void Stop() { }
        public void Dispose()
        {
            if (EmitOnDispose) Emit(); // a packet that was already in flight when the capture closed
        }

        public void Emit()
        {
            var data = new float[8192];
            for (int i = 0; i < data.Length; i++) data[i] = (float)(0.5 * Math.Sin(2 * Math.PI * 440 * i / 48000.0));
            Samples?.Invoke(data, data.Length);
        }

        public void End() => Stopped?.Invoke(null);
    }

    private static AudioAnalysisService Service(List<Cap> made, bool emitOnDispose = false) =>
        new(sel => { var c = new Cap { EmitOnDispose = emitOnDispose }; lock (made) made.Add(c); return c; }, TimeSpan.FromHours(1));

    [Fact]
    public void Live_capture_publishes_a_frame()
    {
        var made = new List<Cap>();
        var svc = Service(made);
        using IDisposable lease = svc.Acquire();
        made[0].Emit();
        Assert.NotNull(svc.Latest);
    }

    [Fact]
    public void Releasing_the_last_lease_drops_the_picture_even_if_a_last_packet_arrives_while_closing()
    {
        var made = new List<Cap>();
        var svc = Service(made, emitOnDispose: true);
        IDisposable lease = svc.Acquire();
        made[0].Emit();
        Assert.NotNull(svc.Latest);
        lease.Dispose();
        Assert.Null(svc.Latest); // before the fix a late packet left the old frame behind as a stale reading
        Assert.False(svc.Running);
    }

    [Fact]
    public void Switching_source_never_shows_a_frame_of_the_old_source()
    {
        var made = new List<Cap>();
        var svc = Service(made, emitOnDispose: true);
        using IDisposable lease = svc.Acquire();
        made[0].Emit();
        svc.SetSource(AudioSourceSelection.ForApp("spotify"));
        Assert.Null(svc.Latest);
        made[0].Emit(); // the old capture is still delivering: it must be ignored
        Assert.Null(svc.Latest);
        made[1].Emit();
        Assert.NotNull(svc.Latest);
    }

    [Fact]
    public void A_stopped_capture_leaves_no_stale_frame_while_waiting_to_restart()
    {
        var made = new List<Cap>();
        var svc = Service(made);
        using IDisposable lease = svc.Acquire();
        made[0].Emit();
        svc.HandleStopped(made[0]);
        Assert.Null(svc.Latest);
    }

    [Fact]
    public void Report_never_contains_the_names_of_the_users_videos_downloads_or_favourites()
    {
        string log = "Playlist has 2 video(s): Holiday 2024 private; Wedding secret clip";
        string c = ReportRedactor.Clean(log);
        Assert.DoesNotContain("Holiday", c);
        Assert.DoesNotContain("Wedding", c);
        Assert.Contains("Playlist has 2 video(s)", c);

        string dl = ReportRedactor.Clean("Download of 'My Secret Song' failed (Network): timed out");
        Assert.DoesNotContain("Secret", dl);
        Assert.Contains("failed", dl);

        string ok = ReportRedactor.Clean("Downloaded 'Another Private Title' (12345 bytes) from https://example.com/watch?v=abc");
        Assert.DoesNotContain("Private", ok);
        Assert.DoesNotContain("abc", ok);

        string fav = ReportRedactor.Clean("Could not read online tags for Mum's birthday.mp4: System.Net.Http.HttpRequestException: x");
        Assert.DoesNotContain("birthday", fav);
    }
}
