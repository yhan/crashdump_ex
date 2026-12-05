using System.Runtime.InteropServices;
using System.Threading.Channels;
using Telemetry.Host.Interop;

namespace Telemetry.Host.Pipeline;

public sealed record AlertEvent(int SensorId, double Value, string Message, DateTime TimestampUtc);

/// <summary>Buffers alerts and forwards them to downstream consumers.</summary>
public sealed class AlertSink
{
    private static int s_nextGeneration;

    private readonly Channel<AlertEvent> _channel = Channel.CreateBounded<AlertEvent>(
        new BoundedChannelOptions(10_000) { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly Task _pump;
    private long _forwarded;

    public int Generation { get; } = Interlocked.Increment(ref s_nextGeneration);
    public long Forwarded => Interlocked.Read(ref _forwarded);

    public AlertSink()
    {
        _pump = Task.Run(PumpAsync);
    }

    public async void Publish(AlertEvent alert)
    {
        await _channel.Writer.WriteAsync(alert);
    }

    public Task CloseAsync()
    {
        _channel.Writer.TryComplete();
        return _pump;
    }

    private async Task PumpAsync()
    {
        await foreach (AlertEvent _ in _channel.Reader.ReadAllAsync())
        {
            Interlocked.Increment(ref _forwarded);
        }
    }
}

/// <summary>Receives alerts from the native dispatcher and routes them to stats and the sink.</summary>
public sealed class AlertRouter(StatsAggregator stats, AlertSink sink, AlertHistory history)
{
    private NativeMethods.AlertCallback? _callback;

    public void Attach(SignalSession session)
    {
        _callback ??= OnNativeAlert;
        session.SetAlertCallback(_callback);
    }

    internal void OnNativeAlert(int sensorId, double value, IntPtr message, IntPtr user)
    {
        string text = Marshal.PtrToStringAnsi(message) ?? "";
        var alert = new AlertEvent(sensorId, value, text, DateTime.UtcNow);
        stats.RecordAlert(sensorId, value);
        history.Add(alert);
        sink.Publish(alert);
    }
}

/// <summary>v1 plugin API: plugins call this to receive alerts directly.</summary>
internal static class LegacyAlertHook
{
    public static void Install(SignalSession session, AlertRouter router)
    {
        session.SetAlertCallback((id, value, msg, user) => router.OnNativeAlert(id, value, msg, user));
    }
}

/// <summary>Recent alerts, kept for the maintenance report.</summary>
public sealed class AlertHistory
{
    private readonly List<AlertEvent> _items = new();

    public int Count
    {
        get { lock (_items) return _items.Count; }
    }

    public void Add(AlertEvent alert)
    {
        lock (_items)
        {
            _items.Add(alert);
        }
    }

    /// <summary>Drops alerts older than <paramref name="maxAge"/>.</summary>
    public int Compact(TimeSpan maxAge)
    {
        DateTime cutoff = DateTime.UtcNow - maxAge;
        int removed = 0;
        lock (_items)
        {
            foreach (AlertEvent alert in _items)
            {
                if (alert.TimestampUtc < cutoff)
                {
                    _items.Remove(alert);
                    removed++;
                }
            }
        }
        return removed;
    }
}
