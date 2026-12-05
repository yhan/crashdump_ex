namespace Telemetry.Host.Domain;

/// <summary>A processing profile. Unset values are inherited from <see cref="Inherits"/>.</summary>
public sealed record SensorProfile(
    string Name,
    string? Inherits = null,
    string? FilterSpec = null,
    double? AlertThreshold = null,
    int? WindowSize = null,
    bool? Compression = null,
    SignalKind? Signal = null,
    double? Amplitude = null);

public sealed record ResolvedProfile(
    string Name,
    string FilterSpec,
    double AlertThreshold,
    int WindowSize,
    bool Compression,
    SignalKind Signal,
    double Amplitude)
{
    public static readonly ResolvedProfile Defaults =
        new("defaults", "lowpass(0.2)", 80, 2048, true, SignalKind.Sine, 50);
}

public sealed class ProfileResolver
{
    private readonly Dictionary<string, SensorProfile> _profiles;

    public ProfileResolver(IEnumerable<SensorProfile> profiles)
    {
        _profiles = profiles.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
    }

    public ResolvedProfile Resolve(string name)
    {
        if (!_profiles.TryGetValue(name, out SensorProfile? p))
        {
            throw new KeyNotFoundException($"Unknown profile '{name}'");
        }

        ResolvedProfile parent = p.Inherits is null ? ResolvedProfile.Defaults : Resolve(p.Inherits);

        return parent with
        {
            Name = p.Name,
            FilterSpec = p.FilterSpec ?? parent.FilterSpec,
            AlertThreshold = p.AlertThreshold ?? parent.AlertThreshold,
            WindowSize = p.WindowSize ?? parent.WindowSize,
            Compression = p.Compression ?? parent.Compression,
            Signal = p.Signal ?? parent.Signal,
            Amplitude = p.Amplitude ?? parent.Amplitude,
        };
    }

    /// <summary>The profile set shipped with the product.</summary>
    public static List<SensorProfile> BuiltIn() =>
    [
        new("base"),
        new("hvac", Inherits: "base", FilterSpec: "chain(highpass(0.995),lowpass(0.2))"),
        new("hvac-sensitive", Inherits: "hvac", AlertThreshold: 60),
        new("pumps", Inherits: "base", FilterSpec: "chain(movavg(4),lowpass(0.3))", WindowSize: 1024),
    ];
}
