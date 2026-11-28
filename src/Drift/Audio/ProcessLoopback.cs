using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Drift.Audio;

// ---- Windows' process loopback (ActivateAudioInterfaceAsync with VAD\Process_Loopback), declared by hand because NAudio does not wrap it ----

[ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("41D949AB-9862-444A-80F6-C261334DA5EB")]
internal interface IActivateAudioInterfaceCompletionHandler
{
    void ActivateCompleted(IActivateAudioInterfaceAsyncOperation activateOperation);
}

[ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D")]
internal interface IActivateAudioInterfaceAsyncOperation
{
    void GetActivateResult([MarshalAs(UnmanagedType.Error)] out int activateResult, [MarshalAs(UnmanagedType.IUnknown)] out object activatedInterface);
}

/// <summary>Marks the completion handler as usable from any thread (Windows requires it).</summary>
[ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90")]
internal interface IAgileObject
{
}

[ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2")]
internal interface IAudioClient
{
    [PreserveSig] int Initialize(int shareMode, uint streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
    [PreserveSig] int GetBufferSize(out uint frames);
    [PreserveSig] int GetStreamLatency(out long latency);
    [PreserveSig] int GetCurrentPadding(out uint frames);
    [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
    [PreserveSig] int GetMixFormat(out IntPtr format);
    [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
    [PreserveSig] int Start();
    [PreserveSig] int Stop();
    [PreserveSig] int Reset();
    [PreserveSig] int SetEventHandle(IntPtr eventHandle);
    [PreserveSig] int GetService([MarshalAs(UnmanagedType.LPStruct)] Guid interfaceId, [MarshalAs(UnmanagedType.IUnknown)] out object service);
}

[ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317")]
internal interface IAudioCaptureClient
{
    [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
    [PreserveSig] int ReleaseBuffer(uint frames);
    [PreserveSig] int GetNextPacketSize(out uint frames);
}

[ClassInterface(ClassInterfaceType.None)]
internal sealed class ActivationHandler : IActivateAudioInterfaceCompletionHandler, IAgileObject
{
    private readonly ManualResetEventSlim _done = new(false);
    private readonly object _gate = new();
    private bool _abandoned;

    public IAudioClient? Client { get; private set; }
    public int Result { get; private set; }
    public Exception? Error { get; private set; }

    public bool Wait(TimeSpan timeout) => _done.Wait(timeout);

    /// <summary>
    /// The caller gave up waiting. If Windows answers later, the client it hands over would never be used or released (it would keep an audio session
    /// open for as long as Drift runs), so it is released here instead.
    /// </summary>
    public void Abandon()
    {
        lock (_gate)
        {
            _abandoned = true;
            ReleaseLate();
        }
    }

    private void ReleaseLate()
    {
        if (Client is null) return;
        try { Marshal.FinalReleaseComObject(Client); } catch (ArgumentException) { }
        Client = null;
    }

    public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation activateOperation)
    {
        try
        {
            activateOperation.GetActivateResult(out int hr, out object iface);
            lock (_gate)
            {
                Result = hr;
                if (hr >= 0) Client = (IAudioClient)iface;
                if (_abandoned) ReleaseLate();
            }
        }
        catch (Exception ex)
        {
            Error = ex;
        }
        finally
        {
            _done.Set();
        }
    }
}

internal static class ProcessLoopbackNative
{
    public const string DeviceInterfacePath = "VAD\\Process_Loopback";
    public static readonly Guid IidAudioClient = new("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
    public static readonly Guid IidAudioCaptureClient = new("C8ADBD64-E71E-48A0-A4DE-185C395CD317");

    private const ushort VtBlob = 0x41;

    [DllImport("Mmdevapi.dll", ExactSpelling = true, PreserveSig = false)]
    private static extern void ActivateAudioInterfaceAsync(
        [MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath,
        [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        IntPtr activationParams,
        IActivateAudioInterfaceCompletionHandler completionHandler,
        out IActivateAudioInterfaceAsyncOperation activationOperation);

    /// <summary>Asks Windows for an audio client that hears one process and the processes it started. The returned client is not initialised yet.</summary>
    public static IAudioClient Activate(int processId, TimeSpan timeout)
    {
        // AUDIOCLIENT_ACTIVATION_PARAMS { type = PROCESS_LOOPBACK (1); target process id; mode = INCLUDE_TARGET_PROCESS_TREE (0) } inside a PROPVARIANT blob
        IntPtr blob = Marshal.AllocHGlobal(12);
        int propSize = IntPtr.Size == 8 ? 24 : 16;
        IntPtr prop = Marshal.AllocHGlobal(propSize);
        try
        {
            Marshal.WriteInt32(blob, 0, 1);
            Marshal.WriteInt32(blob, 4, processId);
            Marshal.WriteInt32(blob, 8, 0);
            for (int i = 0; i < propSize; i++) Marshal.WriteByte(prop, i, 0);
            Marshal.WriteInt16(prop, 0, (short)VtBlob);
            Marshal.WriteInt32(prop, 8, 12);                       // cbSize
            Marshal.WriteIntPtr(prop, IntPtr.Size == 8 ? 16 : 12, blob); // pBlobData
            var handler = new ActivationHandler();
            ActivateAudioInterfaceAsync(DeviceInterfacePath, IidAudioClient, prop, handler, out IActivateAudioInterfaceAsyncOperation op);
            GC.KeepAlive(op);
            if (!handler.Wait(timeout))
            {
                handler.Abandon();
                throw new TimeoutException("Windows did not answer the request to listen to the application.");
            }
            if (handler.Error is not null) throw handler.Error;
            if (handler.Result < 0 || handler.Client is null) Marshal.ThrowExceptionForHR(handler.Result < 0 ? handler.Result : unchecked((int)0x80004005));
            return handler.Client!;
        }
        finally
        {
            Marshal.FreeHGlobal(prop);
            Marshal.FreeHGlobal(blob);
        }
    }
}

/// <summary>
/// Listens to one application with Windows' own process loopback: the audio of that process (and the helpers it started) is delivered to Drift, and nothing
/// else on the PC. It is read-only: no driver, no virtual device, no change to what is played. Ends by itself when the application closes.
/// </summary>
internal sealed class ProcessLoopbackCapture : ILoopbackCapture
{
    private const int Rate = 48000, Chan = 2;
    private readonly int _pid;
    private IAudioClient? _client;
    private IAudioCaptureClient? _reader;
    private Thread? _thread;
    private AutoResetEvent? _event;
    private volatile bool _stop;
    private float[] _buffer = new float[16384];
    private short[] _pcm = new short[16384];

    private readonly Func<int, TimeSpan, IAudioClient> _activate;

    /// <param name="activate">Asks Windows for the application's audio client; tests pass a stand-in. It can take seconds, so it never runs on the caller's thread.</param>
    public ProcessLoopbackCapture(int processId, Func<int, TimeSpan, IAudioClient>? activate = null)
    {
        _pid = processId;
        _activate = activate ?? ProcessLoopbackNative.Activate;
    }

    public int SampleRate => Rate;
    public int Channels => Chan;
    public event Action<float[], int>? Samples;
    public event Action<Exception?>? Stopped;

    /// <summary>
    /// Starts listening without waiting for Windows. The quick checks (Windows version, the application still running) fail here at once; asking
    /// Windows for the application's audio can take up to five seconds, so it runs on the capture's own thread, and a failure there is reported
    /// through <see cref="Stopped"/> with the reason. Opening a visualizer or switching the source therefore never freezes the window.
    /// </summary>
    public void Start()
    {
        if (!AudioSources.ProcessLoopbackSupported()) throw new AudioSourceUnavailableException("Listening to a single application needs Windows 10 version 2004 or newer.");
        if (!IsAlive()) throw new AudioSourceUnavailableException("The application closed.");

        _thread = new Thread(Run) { IsBackground = true, Name = "Drift process loopback" };
        _thread.Start();
    }

    private void Run()
    {
        try
        {
            Open();
        }
        catch (Exception ex)
        {
            if (!_stop) Stopped?.Invoke(ex is TimeoutException or COMException or InvalidOperationException
                ? new AudioSourceUnavailableException("Windows did not let Drift listen to this application: " + ex.Message)
                : ex);
            return;
        }

        if (!_stop) Loop();
    }

    /// <summary>Activates and starts the audio client (on the capture's thread). Throws when Windows refuses; quietly does nothing when stopped meanwhile.</summary>
    private void Open()
    {
        IAudioClient client = _activate(_pid, TimeSpan.FromSeconds(5));
        _client = client; // from here on Dispose gives it back, whatever fails below
        if (_stop) return;
        IntPtr format = Marshal.AllocHGlobal(18);
        try
        {
            // 16-bit PCM, 48 kHz, stereo: Windows converts the application's sound to this (process loopback cannot be asked for its own format)
            Marshal.WriteInt16(format, 0, 1);
            Marshal.WriteInt16(format, 2, Chan);
            Marshal.WriteInt32(format, 4, Rate);
            Marshal.WriteInt32(format, 8, Rate * Chan * 2);
            Marshal.WriteInt16(format, 12, Chan * 2);
            Marshal.WriteInt16(format, 14, 16);
            Marshal.WriteInt16(format, 16, 0);
            const uint flags = 0x00020000u | 0x00040000u | 0x08000000u | 0x80000000u; // loopback | event callback | default-quality conversion | automatic PCM conversion
            Check(client.Initialize(0, flags, 0, 0, format, IntPtr.Zero), "initialise the application capture");
        }
        finally
        {
            Marshal.FreeHGlobal(format);
        }

        _event = new AutoResetEvent(false);
        Check(client.SetEventHandle(_event.SafeWaitHandle.DangerousGetHandle()), "set the capture event");
        Check(client.GetService(ProcessLoopbackNative.IidAudioCaptureClient, out object reader), "get the capture reader");
        _reader = (IAudioCaptureClient)reader;
        Check(client.Start(), "start the application capture");
    }

    private static void Check(int hr, string what)
    {
        if (hr < 0) throw new InvalidOperationException($"Windows could not {what} (0x{hr:X8}).");
    }

    private void Loop()
    {
        Exception? failure = null;
        try
        {
            IAudioCaptureClient reader = _reader!;
            AutoResetEvent signal = _event!;
            while (!_stop)
            {
                if (!signal.WaitOne(250))
                {
                    if (!IsAlive())
                    {
                        break; // the application closed: tell the service, which waits for it to come back
                    }

                    continue;
                }

                while (!_stop && reader.GetNextPacketSize(out uint next) >= 0 && next > 0)
                {
                    int hr = reader.GetBuffer(out IntPtr data, out uint frames, out uint flags, out _, out _);
                    if (hr < 0) throw new InvalidOperationException($"Reading the application's sound failed (0x{hr:X8}).");
                    int count = (int)frames * Chan;
                    if (_buffer.Length < count) _buffer = new float[count];
                    if ((flags & 2) != 0 || data == IntPtr.Zero)
                    {
                        Array.Clear(_buffer, 0, count); // Windows marks silent packets
                    }
                    else
                    {
                        if (_pcm.Length < count) _pcm = new short[count];
                        Marshal.Copy(data, _pcm, 0, count);
                        for (int i = 0; i < count; i++) _buffer[i] = _pcm[i] / 32768f;
                    }

                    reader.ReleaseBuffer(frames);
                    Samples?.Invoke(_buffer, count);
                }
            }
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        if (!_stop) Stopped?.Invoke(failure);
    }

    private bool IsAlive()
    {
        try
        {
            using Process p = Process.GetProcessById(_pid);
            return !p.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public void Stop() => StopAndJoin();

    /// <summary>Ends the capture thread. Returns false if it is still running after a second (it is blocked inside Windows).</summary>
    private bool StopAndJoin()
    {
        _stop = true;
        try { _event?.Set(); } catch (ObjectDisposedException) { }
        Thread? t = _thread;
        bool ended = t is null || t == Thread.CurrentThread || t.Join(1000);
        if (ended) _thread = null;
        try { _client?.Stop(); } catch (Exception ex) when (ex is COMException or InvalidComObjectException) { }
        return ended;
    }

    public void Dispose()
    {
        bool ended = StopAndJoin();
        if (ended)
        {
            Release();
            return;
        }

        // The thread is still inside a Windows call: releasing the objects under it could crash Drift. Wait for it off to the side and release then.
        Thread? t = _thread;
        _ = Task.Run(() =>
        {
            try { t?.Join(TimeSpan.FromSeconds(30)); } catch (ThreadStateException) { }
            Release();
        });
    }

    private void Release()
    {
        // Releasing the COM objects gives the audio session back to Windows: nothing keeps listening to the application after this.
        IAudioCaptureClient? reader = Interlocked.Exchange(ref _reader, null);
        IAudioClient? client = Interlocked.Exchange(ref _client, null);
        AutoResetEvent? signal = Interlocked.Exchange(ref _event, null);
        if (reader is not null) { try { Marshal.FinalReleaseComObject(reader); } catch (ArgumentException) { } }
        if (client is not null) { try { Marshal.FinalReleaseComObject(client); } catch (ArgumentException) { } }
        signal?.Dispose();
    }
}
