using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace MacAerialScreenSaver.Audio;

/// <summary>The sound Windows is playing, as a stream of float samples. It is only ever analysed in memory.</summary>
internal interface ILoopbackCapture : IDisposable
{
    int SampleRate { get; }
    int Channels { get; }

    /// <summary>Interleaved samples and how many of them are valid. The array is reused: copy what you need before returning.</summary>
    event Action<float[], int>? Samples;

    /// <summary>The capture ended (the device was unplugged or changed). The exception is null for a normal stop.</summary>
    event Action<Exception?>? Stopped;

    void Start();
    void Stop();
}

/// <summary>
/// WASAPI loopback of the default playback device through NAudio: a read-only tap on what is being played, with no driver and no change to the sound.
/// It watches for the default device being switched and then ends, so the service can start again on the new one.
/// </summary>
internal sealed class NAudioLoopback : ILoopbackCapture
{
    private WasapiLoopbackCapture? _capture;
    private MMDeviceEnumerator? _enumerator;
    private Timer? _watch;
    private string _deviceId = "";
    private float[] _buffer = new float[16384];
    private bool _float, _stopping;

    public int SampleRate { get; private set; } = 48000;
    public int Channels { get; private set; } = 2;
    public event Action<float[], int>? Samples;
    public event Action<Exception?>? Stopped;

    public void Start()
    {
        _enumerator = new MMDeviceEnumerator();
        using MMDevice device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        _deviceId = device.ID;
        _capture = new WasapiLoopbackCapture(device);
        WaveFormat wf = _capture.WaveFormat;
        SampleRate = wf.SampleRate;
        Channels = Math.Max(1, wf.Channels);
        _float = wf.BitsPerSample == 32;
        if (!_float && wf.BitsPerSample != 16 && wf.BitsPerSample != 24) throw new NotSupportedException($"{wf.BitsPerSample}-bit audio is not supported by the visualizer.");
        _capture.DataAvailable += OnData;
        _capture.RecordingStopped += (_, e) =>
        {
            if (!_stopping) Stopped?.Invoke(e.Exception);
        };
        _capture.StartRecording();
        _watch = new Timer(_ => CheckDevice(), null, 3000, 3000);
    }

    private void CheckDevice()
    {
        try
        {
            if (_stopping || _enumerator is null) return;
            using MMDevice now = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            if (now.ID != _deviceId) Stopped?.Invoke(null);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            Stopped?.Invoke(ex);
        }
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        int bytesPer = _float ? 4 : (_capture!.WaveFormat.BitsPerSample / 8);
        int count = e.BytesRecorded / bytesPer;
        if (count <= 0) return;
        if (_buffer.Length < count) _buffer = new float[count];
        byte[] b = e.Buffer;
        if (_float)
        {
            Buffer.BlockCopy(b, 0, _buffer, 0, count * 4);
        }
        else if (bytesPer == 2)
        {
            for (int i = 0; i < count; i++) _buffer[i] = BitConverter.ToInt16(b, i * 2) / 32768f;
        }
        else
        {
            for (int i = 0; i < count; i++) _buffer[i] = ((b[i * 3] << 8) | (b[i * 3 + 1] << 16) | (b[i * 3 + 2] << 24)) / 2147483648f;
        }

        Samples?.Invoke(_buffer, count);
    }

    public void Stop()
    {
        _stopping = true;
        _watch?.Dispose();
        _watch = null;
        try { _capture?.StopRecording(); } catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException) { }
    }

    public void Dispose()
    {
        Stop();
        _capture?.Dispose();
        _capture = null;
        _enumerator?.Dispose();
        _enumerator = null;
    }
}

/// <summary>
/// Starts the loopback tap while at least one visualizer is showing and stops it when the last one goes away, so nothing listens while nothing is drawn.
/// A failed start (no playback device, for example) is remembered in <see cref="Problem"/> and tried again every few seconds while someone is waiting.
/// </summary>
internal sealed class AudioAnalysisService
{
    private readonly Func<ILoopbackCapture> _factory;
    private readonly TimeSpan _retry;
    private readonly object _lock = new();
    private ILoopbackCapture? _capture;
    private SpectrumAnalyzer? _analyzer;
    private Timer? _retryTimer;
    private int _leases;

    public AudioAnalysisService(Func<ILoopbackCapture>? factory = null, TimeSpan? retry = null)
    {
        _factory = factory ?? (() => new NAudioLoopback());
        _retry = retry ?? TimeSpan.FromSeconds(3);
    }

    public AudioFrame? Latest => _analyzer?.Latest;

    public bool Running { get; private set; }

    /// <summary>Why the tap could not be started, or empty.</summary>
    public string Problem { get; private set; } = "";

    public int Leases => _leases;

    /// <summary>Asks for the analysis to run until the returned lease is disposed.</summary>
    public IDisposable Acquire()
    {
        lock (_lock)
        {
            _leases++;
            if (_capture is null) TryStart();
        }

        return new Lease(this);
    }

    private void Release()
    {
        lock (_lock)
        {
            if (_leases > 0) _leases--;
            if (_leases == 0) StopCapture();
        }
    }

    private void TryStart()
    {
        _retryTimer?.Dispose();
        _retryTimer = null;
        ILoopbackCapture? cap = null;
        try
        {
            cap = _factory();
            cap.Start();
            var analyzer = new SpectrumAnalyzer(cap.SampleRate);
            int channels = cap.Channels;
            cap.Samples += (buffer, count) => analyzer.Write(buffer, count, channels);
            cap.Stopped += _ => OnStopped(cap);
            _analyzer = analyzer;
            _capture = cap;
            Running = true;
            Problem = "";
        }
        catch (Exception ex)
        {
            AppLog.Error("The visualizer could not listen to the playback device", ex);
            try { cap?.Dispose(); } catch (Exception) { }
            Problem = "Drift could not listen to the sound that is playing: " + ex.Message;
            Running = false;
            _capture = null;
            ScheduleRetry();
        }
    }

    private void OnStopped(ILoopbackCapture which)
    {
        lock (_lock)
        {
            if (!ReferenceEquals(which, _capture)) return;
            StopCapture();
            if (_leases > 0) ScheduleRetry(TimeSpan.FromMilliseconds(500));
        }
    }

    private void ScheduleRetry(TimeSpan? after = null)
    {
        if (_leases == 0) return;
        _retryTimer?.Dispose();
        _retryTimer = new Timer(_ =>
        {
            lock (_lock)
            {
                if (_leases > 0 && _capture is null) TryStart();
            }
        }, null, after ?? _retry, Timeout.InfiniteTimeSpan);
    }

    private void StopCapture()
    {
        _retryTimer?.Dispose();
        _retryTimer = null;
        ILoopbackCapture? cap = _capture;
        _capture = null;
        Running = false;
        if (cap is null) return;
        try { cap.Dispose(); } catch (Exception ex) { AppLog.Error("Stopping the visualizer's listener failed", ex); }
    }

    private sealed class Lease : IDisposable
    {
        private AudioAnalysisService? _owner;

        public Lease(AudioAnalysisService owner) => _owner = owner;

        public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Release();
    }
}
