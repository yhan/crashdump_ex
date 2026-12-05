namespace Telemetry.Host.Domain;

public enum SignalKind
{
    Sine,
    Noise,
}

public sealed record SensorInfo(int Id, string DisplayName, string Location);

public sealed class SensorRegistry
{
    private readonly Dictionary<int, SensorInfo> _byId = new();

    public int Count => _byId.Count;

    public void Register(SensorInfo info) => _byId[info.Id] = info;

    public SensorInfo Get(int id) => _byId.GetValueOrDefault(id)!;

    public static SensorRegistry CreateDefault(int count)
    {
        string[] rooms = ["boiler", "pump-a", "pump-b", "chiller", "ahu-1", "ahu-2", "vfd-3", "roof"];
        var registry = new SensorRegistry();
        for (int i = 0; i < count; i++)
        {
            registry.Register(new SensorInfo(i, $"sensor-{i:D2}", rooms[i % rooms.Length]));
        }
        return registry;
    }
}

/// <summary>Generates synthetic samples for one sensor.</summary>
public sealed class SignalGenerator(int sensorId, SignalKind kind, double amplitude, int seed)
{
    private readonly Random _rng = new(seed);
    private readonly double _period = 150 + sensorId * 17;
    private readonly double _gain = 1 + sensorId * 0.03; // higher channels sit closer to their limits
    private long _t;

    public double Next()
    {
        long t = _t++;
        return kind switch
        {
            SignalKind.Sine => amplitude * _gain * Math.Sin(2 * Math.PI * t / _period)
                               + (_rng.NextDouble() - 0.5)
                               + (_rng.NextDouble() < 0.0005 ? 10 * amplitude : 0), // rare spike
            SignalKind.Noise => (_rng.NextDouble() * 2 - 1) * amplitude,
            _ => 0,
        };
    }
}
