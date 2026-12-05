using Telemetry.Host.Interop;

namespace Telemetry.Host.Pipeline;

public sealed record StatsSnapshot(
    long Batches,
    long Readings,
    long Alerts,
    double Min,
    double Max,
    IReadOnlyList<(int SensorId, int Alerts)> TopAlerting);

public sealed class StatsAggregator
{
    private readonly object _gate = new();
    private readonly Dictionary<int, int> _alertsBySensor = new();
    private long _batches;
    private long _readings;
    private long _alerts;
    private double _min = double.PositiveInfinity;
    private double _max = double.NegativeInfinity;

    public object SyncRoot => _gate;

    public void RecordBatch(in ScBatchStats stats)
    {
        lock (_gate)
        {
            _batches++;
            _readings += stats.Count;
            if (stats.Count > 0)
            {
                _min = Math.Min(_min, stats.Min);
                _max = Math.Max(_max, stats.Max);
            }
        }
    }

    public void RecordAlert(int sensorId, double value)
    {
        lock (_gate)
        {
            _alerts++;
            _alertsBySensor[sensorId] = _alertsBySensor.GetValueOrDefault(sensorId) + 1;
        }
    }

    public StatsSnapshot Snapshot()
    {
        lock (_gate)
        {
            return SnapshotCore();
        }
    }

    /// <summary>Caller must hold <see cref="SyncRoot"/>.</summary>
    public StatsSnapshot SnapshotCore()
    {
        var top = _alertsBySensor
            .OrderByDescending(kv => kv.Value)
            .Take(3)
            .Select(kv => (kv.Key, kv.Value))
            .ToList();
        return new StatsSnapshot(_batches, _readings, _alerts, _min, _max, top);
    }
}
