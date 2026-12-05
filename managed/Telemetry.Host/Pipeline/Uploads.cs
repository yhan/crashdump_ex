using System.Runtime.InteropServices;
using Telemetry.Host.Interop;

namespace Telemetry.Host.Pipeline;

/// <summary>Compresses each sensor window in native code and "uploads" the result.</summary>
public sealed class CompressionUploader(PipelineOptions options)
{
    private long _uploaded;
    private long _skipped;
    private long _bytes;

    public long Uploaded => Interlocked.Read(ref _uploaded);
    public long Skipped => Interlocked.Read(ref _skipped);
    public long Bytes => Interlocked.Read(ref _bytes);

    public void UploadWindows(SignalSession session)
    {
        for (int sensorId = 0; sensorId < session.SensorCount; sensorId++)
        {
            if (!session.TryCompressWindow(sensorId, out IntPtr buffer, out int length))
            {
                continue;
            }

            if (length > options.MaxUploadBytes)
            {
                Interlocked.Increment(ref _skipped);
                continue;
            }

            try
            {
                byte[] payload = new byte[length];
                Marshal.Copy(buffer, payload, 0, length);
                Upload(sensorId, payload);
            }
            finally
            {
                SignalSession.FreeBuffer(buffer);
            }
        }
    }

    private void Upload(int sensorId, byte[] payload)
    {
        // Stand-in for a network call.
        _ = Crc32Lite.Compute(payload);
        Interlocked.Increment(ref _uploaded);
        Interlocked.Add(ref _bytes, payload.Length);
    }
}

internal static class Crc32Lite
{
    public static uint Compute(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++)
            {
                crc = (crc >> 1) ^ (0xEDB88320u & (uint)-(int)(crc & 1));
            }
        }
        return ~crc;
    }
}
