using Telemetry.Host.Interop;

namespace Telemetry.Host.Pipeline;

/// <summary>Process-wide diagnostics bus. Components subscribe to <see cref="Flushing"/> to write out their state.</summary>
public static class DiagnosticsHub
{
    public static event EventHandler? Flushing;

    public static void Flush() => Flushing?.Invoke(null, EventArgs.Empty);
}

/// <summary>Captures the state of one processed batch so it can be dumped on the next diagnostics flush.</summary>
public sealed class BatchTrace
{
    private readonly long _sequence;
    private readonly ScBatchStats _stats;
    private readonly double[] _histogram;
    private bool _written;

    public BatchTrace(long sequence, ScBatchStats stats)
    {
        _sequence = sequence;
        _stats = stats;
        _histogram = new double[4096];
        DiagnosticsHub.Flushing += OnFlushing;
    }

    private void OnFlushing(object? sender, EventArgs e)
    {
        if (_written)
        {
            return;
        }
        _written = true;
        _histogram[0] = _stats.Mean;
        _ = _sequence;
    }
}
