using System.Runtime.InteropServices;
using Telemetry.Host.Interop;

namespace Telemetry.Host.Pipeline;

/// <summary>Row format of backlog files exported by firmware &lt; 3.0.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct LegacyReading
{
    public int SensorId;
    public float Value;
    public long TimestampUs;
}

/// <summary>Replays backlog data recorded by older gateways into the live session.</summary>
public sealed class LegacyBacklogImporter(int sensorCount)
{
    public LegacyReading[] LoadBacklog(int rows)
    {
        // Stand-in for reading the backlog file from disk.
        var rng = new Random(42);
        long t0 = DateTimeOffset.UtcNow.AddMinutes(-10).ToUnixTimeMilliseconds() * 1000;
        var backlog = new LegacyReading[rows];
        for (int i = 0; i < rows; i++)
        {
            backlog[i] = new LegacyReading
            {
                SensorId = i % sensorCount,
                Value = (float)(rng.NextDouble() * 20 - 10),
                TimestampUs = t0 + i * 997,
            };
        }
        return backlog;
    }

    public unsafe void Import(SignalSession session, LegacyReading[] backlog)
    {
        // Bulk import: hand the rows straight to native code instead of converting row by row.
        const int chunk = 256;
        fixed (LegacyReading* rows = backlog)
        {
            for (int offset = 0; offset < backlog.Length; offset += chunk)
            {
                int n = Math.Min(chunk, backlog.Length - offset);
                session.PushRaw((ScReading*)(rows + offset), n);
            }
        }
    }
}
