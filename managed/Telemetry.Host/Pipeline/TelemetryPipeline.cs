using System.Diagnostics;
using Telemetry.Host.Domain;
using Telemetry.Host.Interop;

namespace Telemetry.Host.Pipeline;

/// <summary>
/// Producers generate sensor readings and push them into the native ring buffer.
/// The consumer drains batches through the native filters; the native dispatcher
/// thread calls back into managed code for alerts; the reporter prints status.
/// </summary>
public sealed class TelemetryPipeline
{
    private readonly PipelineOptions _options;
    private readonly ProfileResolver _profiles;
    private readonly ResolvedProfile _profile;
    private readonly SensorRegistry _registry;
    private readonly int _sensorCount;

    private readonly StatsAggregator _stats = new();
    private readonly AlertHistory _history = new();
    private readonly CompressionUploader _uploader;
    private readonly AlertRouter _router;
    private readonly ManualResetEventSlim _maintenanceGate = new(initialState: true);
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<Thread> _threads = new();

    private volatile SignalSession _session = null!;
    private AlertSink _sink;
    private volatile bool _stopping;
    private long _batchSequence;

    public TelemetryPipeline(PipelineOptions options, ProfileResolver profiles, string profileName, SensorRegistry registry)
    {
        _options = options;
        _profiles = profiles;
        _profile = profiles.Resolve(profileName);
        _registry = registry;
        _sensorCount = registry.Count + options.UnregisteredSensors;
        _uploader = new CompressionUploader(options);
        _sink = new AlertSink();
        _router = new AlertRouter(_stats, _sink, _history);
    }

    public int Run()
    {
        Console.WriteLine($"Native core : {NativeMethods.Version()}");
        Console.WriteLine($"Profile     : {_profile.Name}  filter={Shorten(_profile.FilterSpec)}  signal={_profile.Signal}  threshold={_profile.AlertThreshold}");
        Console.WriteLine($"Sensors     : {_sensorCount} ({_registry.Count} registered)");

        _session = OpenSession(_profile);

        for (int i = 0; i < _options.ProducerThreads; i++)
        {
            int index = i;
            StartThread($"producer-{index}", () => ProducerLoop(index));
        }
        StartThread("consumer", ConsumerLoop);
        StartThread("reporter", ReporterLoop);
        if (_options.GcPressure)
        {
            StartThread("gc-pressure", GcPressureLoop);
        }

        RunTimeline();

        _stopping = true;
        foreach (Thread t in _threads)
        {
            t.Join();
        }

        _session.Dispose();
        _sink.CloseAsync().Wait();

        StatsSnapshot final = _stats.Snapshot();
        Console.WriteLine($"Done. batches={final.Batches} readings={final.Readings} alerts={final.Alerts} uploads={_uploader.Uploaded}");
        return 0;
    }

    private SignalSession OpenSession(ResolvedProfile profile)
    {
        var session = SignalSession.Create(new SessionSettings(
            _sensorCount, profile.WindowSize, profile.AlertThreshold, profile.Compression, profile.FilterSpec));

        if (_options.UseLegacyAlertHook)
        {
            LegacyAlertHook.Install(session, _router);
        }
        else
        {
            _router.Attach(session);
        }
        session.StartDispatcher();
        return session;
    }

    // ------------------------------------------------------------------ timeline

    private void RunTimeline()
    {
        var events = new List<(TimeSpan At, string Name, Action Action)>();
        if (_options.ReconfigureAt is { } r) events.Add((r, "reconfigure", Reconfigure));
        if (_options.RotateSinkAt is { } s) events.Add((s, "rotate alert sink", RotateSink));
        if (_options.MaintenanceAt is { } m) events.Add((m, "maintenance", StartMaintenance));
        if (_options.ImportLegacyBacklogAt is { } b) events.Add((b, "import legacy backlog", ImportLegacyBacklog));
        events.Sort((a, b) => a.At.CompareTo(b.At));

        foreach (var (at, name, action) in events)
        {
            SleepUntil(at);
            Console.WriteLine($"[{Elapsed}] >>> {name}");
            action();
        }

        if (_options.Duration == Timeout.InfiniteTimeSpan)
        {
            Thread.Sleep(Timeout.Infinite);
        }
        SleepUntil(_options.Duration);
    }

    private void Reconfigure()
    {
        ResolvedProfile next = _profiles.Resolve(_options.ReconfigureProfile ?? _profile.Name);
        SignalSession old = _session;
        _session = OpenSession(next);
        old.Dispose();
        Console.WriteLine($"[{Elapsed}]     switched {old} -> {_session} (profile {next.Name})");
    }

    private void RotateSink()
    {
        AlertSink old = _sink;
        _sink = new AlertSink();
        old.CloseAsync().Wait();
        Console.WriteLine($"[{Elapsed}]     sink #{old.Generation} closed after {old.Forwarded} alerts, now using sink #{_sink.Generation}");
    }

    private void StartMaintenance()
    {
        _maintenanceGate.Reset();
        _ = Task.Run(async () =>
        {
            await Task.Delay(200);
            int removed = _history.Compact(TimeSpan.FromSeconds(1));
            Console.WriteLine($"[{Elapsed}]     maintenance removed {removed} alerts");
            _maintenanceGate.Set();
        });
    }

    private void ImportLegacyBacklog()
    {
        var importer = new LegacyBacklogImporter(_sensorCount);
        LegacyReading[] backlog = importer.LoadBacklog(2000);
        importer.Import(_session, backlog);
        Console.WriteLine($"[{Elapsed}]     imported {backlog.Length} legacy rows");
    }

    // ------------------------------------------------------------------ threads

    private void ProducerLoop(int index)
    {
        // Each producer owns a slice of the sensors.
        int[] sensors = Enumerable.Range(0, _sensorCount).Where(id => id % _options.ProducerThreads == index).ToArray();
        var generators = sensors.Select(id => new SignalGenerator(id, _profile.Signal, _profile.Amplitude, seed: id * 7919)).ToArray();
        var buffer = new ScReading[_options.ReadingsPerPush * sensors.Length];

        while (!_stopping)
        {
            long now = _clock.ElapsedTicks * 1_000_000 / Stopwatch.Frequency;
            int n = 0;
            for (int k = 0; k < _options.ReadingsPerPush; k++)
            {
                for (int s = 0; s < sensors.Length; s++)
                {
                    buffer[n++] = new ScReading { SensorId = sensors[s], TimestampUs = now + k, Value = generators[s].Next() };
                }
            }
            _session.Push(buffer.AsSpan(0, n));
            Thread.Sleep(_options.ProducerInterval);
        }
    }

    private void ConsumerLoop()
    {
        SignalSession session = _session;
        TimeSpan nextUpload = _options.UploadInterval;

        while (!_stopping)
        {
            _maintenanceGate.Wait();

            ScBatchStats batch = session.ProcessBatch();
            _stats.RecordBatch(batch);

            long seq = Interlocked.Increment(ref _batchSequence);
            if (_options.TraceBatches)
            {
                _ = new BatchTrace(seq, batch);
            }

            if (_clock.Elapsed >= nextUpload)
            {
                _uploader.UploadWindows(session);
                nextUpload = _clock.Elapsed + _options.UploadInterval;
            }

            Thread.Sleep(_options.BatchInterval);
        }
    }

    private void ReporterLoop()
    {
        while (!_stopping)
        {
            Thread.Sleep(_options.ReportInterval);
            if (_stopping)
            {
                break;
            }

            StatsSnapshot snap;
            if (_options.ConsistentSnapshots)
            {
                lock (_stats.SyncRoot)
                {
                    _session.FlushAlerts();
                    snap = _stats.SnapshotCore();
                }
            }
            else
            {
                _session.FlushAlerts();
                snap = _stats.Snapshot();
            }

            string top = string.Join(", ", snap.TopAlerting.Select(t => $"{_registry.Get(t.SensorId).DisplayName}={t.Alerts}"));
            using Process self = Process.GetCurrentProcess();
            Console.WriteLine(
                $"[{Elapsed}] batches={snap.Batches,5} readings={snap.Readings,8} alerts={snap.Alerts,5} " +
                $"uploads={_uploader.Uploaded}/{_uploader.Skipped} history={_history.Count} " +
                $"ws={self.WorkingSet64 >> 20}MB gc={GC.GetTotalMemory(false) >> 20}MB top=[{top}]");
        }
    }

    private void GcPressureLoop()
    {
        var keep = new List<byte[]>();
        while (!_stopping)
        {
            for (int i = 0; i < 200; i++)
            {
                keep.Add(new byte[16 * 1024]);
            }
            keep.Clear();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Thread.Sleep(50);
        }
    }

    // ------------------------------------------------------------------ helpers

    private void StartThread(string name, ThreadStart body)
    {
        var t = new Thread(body) { Name = name, IsBackground = false };
        _threads.Add(t);
        t.Start();
    }

    private void SleepUntil(TimeSpan at)
    {
        TimeSpan wait = at - _clock.Elapsed;
        if (wait > TimeSpan.Zero)
        {
            Thread.Sleep(wait);
        }
    }

    private string Elapsed => $"{_clock.Elapsed.TotalSeconds,5:F1}s";

    private static string Shorten(string s) => s.Length <= 60 ? s : $"{s[..40]}...({s.Length} chars)";
}
