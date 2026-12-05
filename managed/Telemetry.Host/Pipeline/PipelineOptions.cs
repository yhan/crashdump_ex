namespace Telemetry.Host.Pipeline;

public sealed class PipelineOptions
{
    public int ProducerThreads { get; set; } = 4;
    public int ReadingsPerPush { get; set; } = 16;
    public TimeSpan ProducerInterval { get; set; } = TimeSpan.FromMilliseconds(5);
    public TimeSpan BatchInterval { get; set; } = TimeSpan.FromMilliseconds(20);
    public TimeSpan UploadInterval { get; set; } = TimeSpan.FromMilliseconds(250);
    public TimeSpan ReportInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Total run time. <see cref="Timeout.InfiniteTimeSpan"/> runs until Ctrl+C.</summary>
    public TimeSpan Duration { get; set; } = TimeSpan.FromSeconds(8);

    /// <summary>Sensors that report data but have not been registered (yet).</summary>
    public int UnregisteredSensors { get; set; }

    /// <summary>Hold the stats lock while flushing alerts so the report is a consistent snapshot.</summary>
    public bool ConsistentSnapshots { get; set; }

    /// <summary>Use the v1 plugin alert hook instead of the router's own registration.</summary>
    public bool UseLegacyAlertHook { get; set; }

    /// <summary>Keep a diagnostic trace object for every processed batch.</summary>
    public bool TraceBatches { get; set; }

    /// <summary>Compressed windows larger than this are not uploaded.</summary>
    public int MaxUploadBytes { get; set; } = 64 * 1024;

    /// <summary>Simulate a background "memory hungry" component.</summary>
    public bool GcPressure { get; set; }

    // ---- timeline events (null = never) ----
    public TimeSpan? ReconfigureAt { get; set; }
    public string? ReconfigureProfile { get; set; }
    public TimeSpan? RotateSinkAt { get; set; }
    public TimeSpan? MaintenanceAt { get; set; }
    public TimeSpan? ImportLegacyBacklogAt { get; set; }
}
