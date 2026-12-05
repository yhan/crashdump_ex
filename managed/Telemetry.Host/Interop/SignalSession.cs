using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Telemetry.Host.Interop;

public sealed record SessionSettings(int SensorCount, int WindowSize, double AlertThreshold, bool Compression, string FilterSpec);

/// <summary>Managed wrapper around a native sc_session.</summary>
public sealed class SignalSession : IDisposable
{
    private static int s_nextId;

    private readonly IntPtr _handle;
    private bool _disposed;

    public int Id { get; }
    public int SensorCount { get; }
    public SessionSettings Settings { get; }

    private SignalSession(IntPtr handle, SessionSettings settings)
    {
        _handle = handle;
        Settings = settings;
        SensorCount = settings.SensorCount;
        Id = Interlocked.Increment(ref s_nextId);
    }

    public static SignalSession Create(SessionSettings settings)
    {
        IntPtr spec = Marshal.StringToHGlobalAnsi(settings.FilterSpec);
        try
        {
            var cfg = new ScSessionConfig
            {
                SensorCount = settings.SensorCount,
                WindowSize = settings.WindowSize,
                AlertThreshold = settings.AlertThreshold,
                EnableCompression = settings.Compression ? (byte)1 : (byte)0,
                FilterSpec = spec,
            };
            Check(NativeMethods.sc_create_session(in cfg, out IntPtr handle));
            return new SignalSession(handle, settings);
        }
        finally
        {
            Marshal.FreeHGlobal(spec);
        }
    }

    public unsafe void Push(ReadOnlySpan<ScReading> readings)
    {
        fixed (ScReading* p = readings)
        {
            Check(NativeMethods.sc_push_readings(_handle, p, readings.Length));
        }
    }

    internal unsafe void PushRaw(ScReading* readings, int count)
    {
        Check(NativeMethods.sc_push_readings(_handle, readings, count));
    }

    public ScBatchStats ProcessBatch()
    {
        Check(NativeMethods.sc_process_batch(_handle, out ScBatchStats stats));
        return stats;
    }

    public bool TryCompressWindow(int sensorId, out IntPtr buffer, out int length)
    {
        return NativeMethods.sc_compress_window(_handle, sensorId, out buffer, out length) == ScStatus.Ok;
    }

    public static void FreeBuffer(IntPtr buffer) => NativeMethods.sc_free_buffer(buffer);

    internal void SetAlertCallback(NativeMethods.AlertCallback? callback)
    {
        Check(NativeMethods.sc_set_alert_callback(_handle, callback, IntPtr.Zero));
    }

    public void StartDispatcher() => Check(NativeMethods.sc_start_dispatcher(_handle));

    public void FlushAlerts() => Check(NativeMethods.sc_flush_alerts(_handle));

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        NativeMethods.sc_destroy_session(_handle);
    }

    public override string ToString() => $"SignalSession#{Id} (0x{_handle:X})";

    private static void Check(ScStatus status, [CallerMemberName] string op = "")
    {
        if (status != ScStatus.Ok)
        {
            throw new SignalCoreException(op, (int)status, NativeMethods.LastError());
        }
    }
}
