using Telemetry.Host.Domain;
using Telemetry.Host.Pipeline;

namespace Telemetry.Host;

/// <summary>
/// A scenario is just a particular configuration of the product: a set of profiles,
/// the active profile and pipeline options. The bugs live in the product code; the
/// scenario only creates the conditions that expose them.
/// </summary>
public sealed record Scenario(string Name, string Kind, string Description, Func<ScenarioSetup> Setup);

public sealed record ScenarioSetup(List<SensorProfile> Profiles, string ActiveProfile, PipelineOptions Options, int RegisteredSensors = 8);

public static class Scenarios
{
    public static readonly IReadOnlyList<Scenario> All =
    [
        new("ok", "baseline", "Healthy run. Use it to learn the normal shape of threads, stacks and heaps.",
            () => Default()),

        // ---------------------------------------------------------------- crashes
        new("native-av", "crash", "Site switches to a new filter chain from the field team.",
            () => With(Default(), p => p.Add(new("field-notch", Inherits: "hvac", FilterSpec: "chain(highpass(0.995),notch(50),lowpass(0.2))")), "field-notch")),

        new("cpp-exception", "crash", "Profile with an aggressive smoothing constant.",
            () => With(Default(), p => p.Add(new("ultra-smooth", Inherits: "base", FilterSpec: "lowpass(1e-400)")), "ultra-smooth")),

        new("native-stackoverflow", "crash", "Generated filter cascade from the auto-tuning tool.",
            () => With(Default(), p => p.Add(new("auto-tuned", Inherits: "base", FilterSpec: GeneratedCascade(100_000))), "auto-tuned")),

        new("managed-nre", "crash", "Four extra sensors are hot-plugged before their metadata is provisioned.",
            () => Default(o => { o.UnregisteredSensors = 4; }, threshold: 55)),

        new("managed-stackoverflow", "crash", "Operator edits two profiles so that each inherits from the other.",
            () => With(Default(), p =>
            {
                p.Add(new("site-a", Inherits: "site-b", AlertThreshold: 70));
                p.Add(new("site-b", Inherits: "site-a", WindowSize: 512));
            }, "site-a")),

        new("async-void", "crash", "Alert sink is rotated at runtime (log rotation).",
            () => Default(o => { o.RotateSinkAt = TimeSpan.FromSeconds(2); }, threshold: 55)),

        new("callback-gc", "crash/interop", "A v1 plugin registers for alerts while a memory-hungry component runs.",
            () => Default(o => { o.UseLegacyAlertHook = true; o.GcPressure = true; }, threshold: 55)),

        new("struct-mismatch", "crash/interop", "Backlog from old gateways is imported into the live session.",
            () => Default(o => { o.ImportLegacyBacklogAt = TimeSpan.FromSeconds(2); })),

        new("heap-corruption", "crash/memory", "Vibration sensors (wide-band noise) with window compression.",
            () => With(Default(), p => p.Add(new("vibration", Inherits: "base", Signal: SignalKind.Noise, Amplitude: 1_000_000, AlertThreshold: 2_000_000)), "vibration")),

        new("use-after-free", "crash/memory", "Profile hot-swap while the pipeline is running.",
            () => Default(o => { o.ReconfigureAt = TimeSpan.FromSeconds(2); o.ReconfigureProfile = "hvac-sensitive"; })),

        // ---------------------------------------------------------------- hangs
        new("deadlock", "hang", "Reporter switched to consistent snapshots with a fast report interval.",
            () => Default(o => { o.ConsistentSnapshots = true; o.ReportInterval = TimeSpan.FromMilliseconds(20); }, threshold: 45)),

        new("high-cpu", "hang/cpu", "Scheduled alert-history maintenance kicks in at t=3s.",
            () => Default(o => { o.MaintenanceAt = TimeSpan.FromSeconds(3); }, threshold: 45)),

        // ---------------------------------------------------------------- leaks
        new("memory-leak", "leak", "Batch tracing enabled and upload size limit tightened. Runs until Ctrl+C.",
            () => Default(o =>
            {
                o.TraceBatches = true;
                o.MaxUploadBytes = 512;
                o.Duration = Timeout.InfiniteTimeSpan;
            })),
    ];

    public static Scenario? Find(string name) =>
        All.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static ScenarioSetup Default(Action<PipelineOptions>? configure = null, double? threshold = null)
    {
        var options = new PipelineOptions();
        configure?.Invoke(options);
        var profiles = ProfileResolver.BuiltIn();
        string active = "base";
        if (threshold is { } t)
        {
            profiles.Add(new SensorProfile("tuned", Inherits: "base", AlertThreshold: t));
            active = "tuned";
        }
        return new ScenarioSetup(profiles, active, options);
    }

    private static ScenarioSetup With(ScenarioSetup setup, Action<List<SensorProfile>> edit, string active)
    {
        edit(setup.Profiles);
        return setup with { ActiveProfile = active };
    }

    private static string GeneratedCascade(int depth) =>
        string.Concat(Enumerable.Repeat("chain(", depth)) + "lowpass(0.2)" + new string(')', depth);
}
