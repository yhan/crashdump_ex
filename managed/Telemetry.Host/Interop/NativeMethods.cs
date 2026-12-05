using System.Runtime.InteropServices;

namespace Telemetry.Host.Interop;

internal enum ScStatus
{
    Ok = 0,
    InvalidArg = 1,
    Full = 2,
    Internal = 3,
}

[StructLayout(LayoutKind.Sequential)]
internal struct ScSessionConfig
{
    public int SensorCount;
    public int WindowSize;
    public double AlertThreshold;
    public byte EnableCompression;
    public IntPtr FilterSpec; // const char*
}

[StructLayout(LayoutKind.Sequential)]
public struct ScReading
{
    public int SensorId;
    public int Flags;
    public long TimestampUs;
    public double Value;
}

[StructLayout(LayoutKind.Sequential)]
public struct ScBatchStats
{
    public int Count;
    public double Min;
    public double Max;
    public double Mean;
    public double StdDev;
    public int Alerts;
}

internal static unsafe class NativeMethods
{
    private const string Lib = "SignalCore";

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void AlertCallback(int sensorId, double value, IntPtr message, IntPtr user);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern IntPtr sc_version();

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern int sc_get_last_error(byte* buffer, int bufferLen);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern ScStatus sc_create_session(in ScSessionConfig config, out IntPtr session);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern void sc_destroy_session(IntPtr session);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern ScStatus sc_push_readings(IntPtr session, ScReading* readings, int count);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern ScStatus sc_process_batch(IntPtr session, out ScBatchStats stats);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern ScStatus sc_compress_window(IntPtr session, int sensorId, out IntPtr buffer, out int length);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern void sc_free_buffer(IntPtr buffer);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern ScStatus sc_set_alert_callback(IntPtr session, AlertCallback? callback, IntPtr user);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern ScStatus sc_start_dispatcher(IntPtr session);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern ScStatus sc_flush_alerts(IntPtr session);

    public static string LastError()
    {
        byte* buf = stackalloc byte[512];
        sc_get_last_error(buf, 512);
        return Marshal.PtrToStringAnsi((IntPtr)buf) ?? "";
    }

    public static string Version() => Marshal.PtrToStringAnsi(sc_version()) ?? "?";
}

public sealed class SignalCoreException(string operation, int status, string detail)
    : Exception($"{operation} failed with status {status}: {detail}")
{
    public int Status { get; } = status;
}
