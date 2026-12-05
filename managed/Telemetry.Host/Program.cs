using Telemetry.Host;
using Telemetry.Host.Domain;
using Telemetry.Host.Pipeline;

if (args.Length == 0 || args[0] is "-h" or "--help" or "--list")
{
    PrintUsage();
    return args.Length == 0 ? 1 : 0;
}

Scenario? scenario = Scenarios.Find(args[0]);
if (scenario is null)
{
    Console.Error.WriteLine($"Unknown scenario '{args[0]}'.");
    PrintUsage();
    return 1;
}

ScenarioSetup setup = scenario.Setup();
for (int i = 1; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--wait":
            Console.WriteLine($"PID {Environment.ProcessId}: attach a debugger now, then press Enter...");
            Console.ReadLine();
            break;
        case "--duration" when i + 1 < args.Length:
            int seconds = int.Parse(args[++i]);
            setup.Options.Duration = seconds <= 0 ? Timeout.InfiniteTimeSpan : TimeSpan.FromSeconds(seconds);
            break;
        default:
            Console.Error.WriteLine($"Ignoring unknown argument '{args[i]}'.");
            break;
    }
}

Console.WriteLine($"Telemetry.Host  PID={Environment.ProcessId}  scenario={scenario.Name}  runtime={Environment.Version}");
Console.WriteLine($"  {scenario.Description}");

var pipeline = new TelemetryPipeline(
    setup.Options,
    new ProfileResolver(setup.Profiles),
    setup.ActiveProfile,
    SensorRegistry.CreateDefault(setup.RegisteredSensors));

return pipeline.Run();

static void PrintUsage()
{
    Console.WriteLine("Usage: Telemetry.Host <scenario> [--wait] [--duration <seconds|0=forever>]");
    Console.WriteLine();
    foreach (Scenario s in Scenarios.All)
    {
        Console.WriteLine($"  {s.Name,-22} {s.Kind,-14} {s.Description}");
    }
}
