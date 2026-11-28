using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Drift.Audio;

/// <summary>Runs the samples of a source through the equalizer. This is real processing: what comes out is what Drift's player sends to the speakers.</summary>
internal sealed class EqSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly EqEngine _eq;

    public EqSampleProvider(ISampleProvider source, EqEngine eq)
    {
        _source = source;
        _eq = eq;
    }

    public WaveFormat WaveFormat => _source.WaveFormat;

    public int Read(float[] buffer, int offset, int count)
    {
        int n = _source.Read(buffer, offset, count);
        _eq.Process(buffer, offset, n, WaveFormat.Channels, WaveFormat.SampleRate);
        return n;
    }
}

/// <summary>Reads a source under a lock, so a seek from the window thread never runs while the audio thread is inside the file reader.</summary>
internal sealed class LockedSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly object _gate;

    public LockedSampleProvider(ISampleProvider source, object gate)
    {
        _source = source;
        _gate = gate;
    }

    public WaveFormat WaveFormat => _source.WaveFormat;

    public int Read(float[] buffer, int offset, int count)
    {
        lock (_gate) return _source.Read(buffer, offset, count);
    }
}

/// <summary>Pink noise (equal energy per octave), the standard signal for hearing what an equalizer does. Quiet on purpose.</summary>
internal sealed class PinkNoiseProvider : ISampleProvider
{
    private readonly Random _random = new(12345);
    private readonly float _amplitude;
    private double _b0, _b1, _b2, _b3, _b4, _b5, _b6;

    public PinkNoiseProvider(int sampleRate, float amplitude = 0.12f)
    {
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2);
        _amplitude = amplitude;
    }

    public WaveFormat WaveFormat { get; }

    public int Read(float[] buffer, int offset, int count)
    {
        for (int i = 0; i < count; i += 2)
        {
            double white = _random.NextDouble() * 2 - 1;
            _b0 = 0.99886 * _b0 + white * 0.0555179;
            _b1 = 0.99332 * _b1 + white * 0.0750759;
            _b2 = 0.96900 * _b2 + white * 0.1538520;
            _b3 = 0.86650 * _b3 + white * 0.3104856;
            _b4 = 0.55000 * _b4 + white * 0.5329522;
            _b5 = -0.7616 * _b5 - white * 0.0168980;
            double pink = (_b0 + _b1 + _b2 + _b3 + _b4 + _b5 + _b6 + white * 0.5362) * 0.11;
            _b6 = white * 0.115926;
            float v = (float)(pink * _amplitude / 0.12 * 0.5);
            buffer[offset + i] = v;
            if (i + 1 < count) buffer[offset + i + 1] = v;
        }

        return count;
    }
}

/// <summary>
/// Drift's own player for the equalizer: it plays a file (or pink noise) to the default speakers through WASAPI with the equalizer in the chain.
/// This is the part of Drift whose sound the equalizer really changes. It does not touch any other program's sound.
/// </summary>
internal sealed class DriftPlayer : IDisposable
{
    private readonly EqEngine _eq;
    private readonly object _lock = new();
    private readonly object _readGate = new();
    private IWavePlayer? _out;
    private MediaFoundationReader? _reader;
    private VolumeSampleProvider? _volume;
    private float _volumeValue = 0.8f;

    private readonly PlayerTap _tap;

    // Each output gets a number; closing or replacing it moves the number on. WasapiOut reports PlaybackStopped later (posted to the UI thread
    // after it was disposed), so an event carrying an old number belongs to an output that is gone and must not mark the new playback stopped.
    private int _output;

    private readonly Func<IWavePlayer> _newOutput;

    public DriftPlayer(EqEngine eq, PlayerTap? tap = null, Func<IWavePlayer>? newOutput = null)
    {
        _eq = eq;
        _tap = tap ?? PlayerTap.Shared;
        _newOutput = newOutput ?? (() => new WasapiOut(AudioClientShareMode.Shared, 100));
    }

    public event Action<string>? Error;
    public event Action? Stopped;

    public bool IsPlaying { get; private set; }
    public bool IsPaused { get; private set; }
    public string Title { get; private set; } = "";

    public TimeSpan Position => _reader?.CurrentTime ?? TimeSpan.Zero;
    public TimeSpan Duration => _reader?.TotalTime ?? TimeSpan.Zero;

    public float Volume
    {
        get => _volumeValue;
        set
        {
            _volumeValue = Math.Clamp(value, 0f, 1f);
            if (_volume is { } v) v.Volume = _volumeValue;
        }
    }

    public void PlayFile(string path)
    {
        Start(rate =>
        {
            _reader = new MediaFoundationReader(path);
            ISampleProvider sp = _reader.ToSampleProvider();
            if (sp.WaveFormat.Channels == 1) sp = new MonoToStereoSampleProvider(sp);
            else if (sp.WaveFormat.Channels != 2) throw new NotSupportedException("Only mono and stereo files can be played here.");
            if (sp.WaveFormat.SampleRate != rate) sp = new WdlResamplingSampleProvider(sp, rate);
            return sp;
        }, System.IO.Path.GetFileName(path));
    }

    public void PlayNoise() => Start(rate => new PinkNoiseProvider(rate), "Pink noise (test sound)");

    private void Start(Func<int, ISampleProvider> build, string title)
    {
        Release(Detach()); // the old output is closed outside the lock (see Detach)
        Detached failed = default;
        string? error = null;
        lock (_lock)
        {
            int output = ++_output;
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                using MMDevice device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                int rate = device.AudioClient.MixFormat.SampleRate;
                ISampleProvider chain = new EqSampleProvider(new LockedSampleProvider(build(rate), _readGate), _eq);
                _volume = new VolumeSampleProvider(chain) { Volume = _volumeValue };
                _out = _newOutput();
                _out.Init(new SampleToWaveProvider(new TapSampleProvider(_volume, _tap))); // the tap only copies what is played, for the visualizer when it is set to the Drift Player
                _out.PlaybackStopped += (_, e) => OnOutputStopped(output, e.Exception);
                _out.Play();
                Title = title;
                IsPlaying = true;
                IsPaused = false;
            }
            catch (Exception ex)
            {
                AppLog.Error("Drift's player could not start", ex);
                failed = DetachLocked();
                error = "Could not play this: " + ex.Message;
            }
        }

        if (error is not null)
        {
            Release(failed);
            Error?.Invoke(error);
        }
    }

    /// <summary>An output reported that it stopped. Only the output that is playing now may change the state; a late event from an old one is ignored.</summary>
    internal void OnOutputStopped(int output, Exception? error)
    {
        lock (_lock)
        {
            if (output != _output) return;
            IsPlaying = false;
            IsPaused = false;
        }

        if (error is not null) Error?.Invoke("Playback stopped: " + error.Message);
        Stopped?.Invoke();
    }

    /// <summary>For tests: starts a new output as Start does, without opening a sound device, and returns its number.</summary>
    internal int BeginOutputForTests(string title, IWavePlayer? output = null)
    {
        Release(Detach());
        lock (_lock)
        {
            int number = ++_output;
            if (output is not null)
            {
                _out = output;
                output.PlaybackStopped += (_, e) => OnOutputStopped(number, e.Exception);
            }

            Title = title;
            IsPlaying = true;
            IsPaused = false;
            return number;
        }
    }

    public void TogglePause()
    {
        lock (_lock)
        {
            if (_out is null) return;
            if (IsPaused)
            {
                _out.Play();
                IsPaused = false;
            }
            else
            {
                _out.Pause();
                IsPaused = true;
            }
        }
    }

    public void Seek(TimeSpan to)
    {
        lock (_lock)
        {
            if (_reader is null) return;
            lock (_readGate) _reader.CurrentTime = to < TimeSpan.Zero ? TimeSpan.Zero : to > _reader.TotalTime ? _reader.TotalTime : to;
        }
    }

    public void Stop()
    {
        Detached d = Detach();
        Release(d);
        if (d.WasPlaying) Stopped?.Invoke();
    }

    private readonly record struct Detached(IWavePlayer? Output, MediaFoundationReader? Reader, bool WasPlaying);

    /// <summary>
    /// Takes the output and the file away from the player. Closing them happens afterwards, outside the lock: closing an output waits for its playback
    /// thread, and that thread can report PlaybackStopped (which takes the lock) before it ends. Closing it while holding the lock froze the player
    /// whenever it was stopped from a thread without a UI dispatcher.
    /// </summary>
    private Detached Detach()
    {
        lock (_lock) return DetachLocked();
    }

    private Detached DetachLocked()
    {
        var d = new Detached(_out, _reader, IsPlaying);
        _output++; // whatever the closed output reports from now on is stale
        _out = null;
        _reader = null;
        _volume = null;
        IsPlaying = false;
        IsPaused = false;
        return d;
    }

    private static void Release(Detached d)
    {
        try { d.Output?.Dispose(); } catch (Exception ex) { AppLog.Error("Closing the player failed", ex); }
        try { d.Reader?.Dispose(); } catch (Exception ex) { AppLog.Error("Closing the file failed", ex); }
    }

    public void Dispose() => Stop();
}
