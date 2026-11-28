using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Drift.Audio;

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
    private bool _float, _stopping, _deviceChangeReported;
    private int _bytesPer = 4;
    private readonly Func<string?> _defaultDeviceId;

    /// <param name="defaultDeviceId">Reads the id of Windows' default playback device now; tests pass a stand-in.</param>
    public NAudioLoopback(Func<string?>? defaultDeviceId = null) => _defaultDeviceId = defaultDeviceId ?? ReadDefaultDeviceId;

    /// <summary>
    /// The default playback device's id, read with an enumerator made on the calling thread. The check runs on a thread-pool timer; the COM enumerator
    /// made when the capture started belongs to the thread that started it and is not used from here.
    /// </summary>
    private static string? ReadDefaultDeviceId()
    {
        using var enumerator = new MMDeviceEnumerator();
        using MMDevice device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        return device.ID;
    }

    /// <summary>For tests: the device the capture listens to, as if Start had opened it.</summary>
    internal void ListenToForTests(string deviceId) => _deviceId = deviceId;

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
        // 32 bits can be floating point (what Windows' shared mode normally gives) or 32-bit integers; reading integers as floats gives noise.
        _float = IsFloat(wf);
        _bytesPer = wf.BitsPerSample / 8;
        if (!_float && wf.BitsPerSample != 16 && wf.BitsPerSample != 24 && wf.BitsPerSample != 32) throw new NotSupportedException($"{wf.BitsPerSample}-bit audio is not supported by the visualizer.");
        _capture.DataAvailable += OnData;
        _capture.RecordingStopped += (_, e) =>
        {
            if (!_stopping) Stopped?.Invoke(e.Exception);
        };
        _capture.StartRecording();
        _watch = new Timer(_ => CheckDevice(), null, 3000, 3000);
    }

    internal static bool IsFloat(WaveFormat wf) =>
        wf.Encoding == WaveFormatEncoding.IeeeFloat
        || (wf is WaveFormatExtensible ext && ext.ToStandardWaveFormat().Encoding == WaveFormatEncoding.IeeeFloat);

    /// <summary>Every few seconds: when Windows' default playback device is another one now, the capture ends once, so the service opens the new one.</summary>
    internal void CheckDevice()
    {
        if (_stopping || _deviceChangeReported || _deviceId.Length == 0) return;
        try
        {
            string? now = _defaultDeviceId();
            if (now == _deviceId) return;
            _deviceChangeReported = true;
            Stopped?.Invoke(null);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or InvalidCastException)
        {
            _deviceChangeReported = true; // no device at all right now (all unplugged): reported once, the service tries again at its own pace
            Stopped?.Invoke(ex);
        }
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        int bytesPer = _bytesPer;
        int count = e.BytesRecorded / bytesPer;
        if (count <= 0) return;
        if (_buffer.Length < count) _buffer = new float[count];
        byte[] b = e.Buffer;
        if (_float)
        {
            Buffer.BlockCopy(b, 0, _buffer, 0, count * 4);
        }
        else if (bytesPer == 4)
        {
            for (int i = 0; i < count; i++) _buffer[i] = BitConverter.ToInt32(b, i * 4) / 2147483648f;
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
    private readonly Func<AudioSourceSelection, ILoopbackCapture> _factory;
    private readonly TimeSpan _retry;
    private readonly object _lock = new();
    private ILoopbackCapture? _capture;
    private SpectrumAnalyzer? _analyzer;
    private Timer? _retryTimer;
    private int _leases;

    public AudioAnalysisService(Func<ILoopbackCapture>? factory = null, TimeSpan? retry = null)
    {
        Func<AudioSourceSelection, ILoopbackCapture> viaSource = sel => AudioSources.Create(sel);
        Func<AudioSourceSelection, ILoopbackCapture> single = _ => factory!();
        _factory = factory is null ? viaSource : single;
        _retry = retry ?? TimeSpan.FromSeconds(3);
    }

    /// <summary>A service whose capture depends on the chosen source (system audio, one application or the Drift Player).</summary>
    public AudioAnalysisService(Func<AudioSourceSelection, ILoopbackCapture> factory, TimeSpan? retry = null)
    {
        _factory = factory;
        _retry = retry ?? TimeSpan.FromSeconds(3);
    }

    /// <summary>The sound being listened to.</summary>
    public AudioSourceSelection Source { get; private set; } = AudioSourceSelection.System;

    /// <summary>
    /// Switches the source. While a visualizer is listening the old capture is closed (its audio session is given back to Windows) and the new one is
    /// opened straight away; the old picture is dropped so no frame of the old source is shown for the new one. With nobody listening nothing is opened.
    /// </summary>
    public void SetSource(AudioSourceSelection selection)
    {
        lock (_lock)
        {
            if (selection == Source) return;
            Source = selection;
            _analyzer = null;
            Problem = "";
            if (_leases > 0)
            {
                StopCapture();
                TryStart();
            }
        }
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
            _analyzer = null;
            cap = _factory(Source);
            // Listen before starting, so no early packet is lost. The analyser is made from the first packet, when the real sample rate is known, and made
            // again if the rate ever changes (the Drift Player plays at the rate of whatever file it was given).
            SpectrumAnalyzer? analyzer = null;
            ILoopbackCapture started = cap;
            bool live = false; // samples that arrive while Start is still running are ignored
            cap.Samples += (buffer, count) =>
            {
                // Only the capture that is current may publish: a capture that is being closed (source switched, stopped) can still deliver a last packet.
                if (!Volatile.Read(ref live) || !ReferenceEquals(Volatile.Read(ref _capture), started)) return;
                int rate = started.SampleRate;
                if (analyzer is null || analyzer.SampleRate != Math.Max(8000, rate)) _analyzer = analyzer = new SpectrumAnalyzer(rate);
                analyzer.Write(buffer, count, started.Channels);
            };
            cap.Stopped += error => OnStopped(started, error);
            cap.Start();
            Volatile.Write(ref _capture, cap);
            Volatile.Write(ref live, true);
            Running = true;
            Problem = "";
        }
        catch (Exception ex)
        {
            ReportProblem(ex);
            try { cap?.Dispose(); } catch (Exception) { }
            Running = false;
            _capture = null;
            ScheduleRetry();
        }
    }

    private void ReportProblem(Exception ex)
    {
        if (ex is AudioSourceUnavailableException) AppLog.Info("The chosen audio source is not available: " + ex.Message);
        else AppLog.Error("The visualizer could not listen to the chosen sound", ex);
        Problem = ex is AudioSourceUnavailableException ? ex.Message : "Drift could not listen to the sound that is playing: " + ex.Message;
    }

    private void OnStopped(ILoopbackCapture which, Exception? error)
    {
        // This is called on the capture's own thread (or a watcher's). Disposing a capture from its own thread waits for that thread to end, which
        // never happens, and the lock would freeze whoever opens or closes a visualizer: so the clean-up is handed to the thread pool.
        ThreadPool.QueueUserWorkItem(_ => HandleStopped(which, error));
    }

    /// <summary>
    /// A capture ended by itself. Without an error (the default device was switched) it is opened again quickly. With an error (Windows refused, or a
    /// capture that starts in the background failed late) the reason is shown and it is tried again at the normal pace, not hammered every half second.
    /// </summary>
    internal void HandleStopped(ILoopbackCapture which, Exception? error = null)
    {
        lock (_lock)
        {
            if (!ReferenceEquals(which, _capture)) return;
            StopCapture();
            if (error is not null) ReportProblem(error);
            if (_leases > 0) ScheduleRetry(error is null ? TimeSpan.FromMilliseconds(500) : null);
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
        // A packet that was already in flight when the capture closed may have published its analyser: drop it, so a stopped or replaced source never leaves a picture behind.
        _analyzer = null;
    }

    private sealed class Lease : IDisposable
    {
        private AudioAnalysisService? _owner;

        public Lease(AudioAnalysisService owner) => _owner = owner;

        public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Release();
    }
}
