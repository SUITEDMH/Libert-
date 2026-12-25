using System.Diagnostics;
using Libert.AI;
using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Entities;
using Libert.Simulation.Randomness;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Systems;
using Libert.World;
using static Libert.Benchmarks.Program;

namespace Libert.Benchmarks;

internal static class SchedulerBenchmarks
{
    public static void Run()
    {
    Console.WriteLine("SimulationScheduler.Execute (one tick, S systems)");
    foreach (var systemCount in new[] { 10, 50 })
    {
        var scheduler = new SimulationScheduler();
        for (var index = 0; index < systemCount; index++)
        {
            var system = new NoOpSystem(
                ContentId.Parse($"bench.system{index}"));
            _ = scheduler.Register(system);
        }

        _ = scheduler.InitializeAsync().AsTask().GetAwaiter().GetResult();

        // The scheduler refuses a tick that starts before the end of the
        // previous one, so the index keeps rising across the runs.
        var tick = 0;
        Report($"  Execute all                S={systemCount,6}",
            MedianOf(200, 20, () =>
            {
                for (var step = 0; step < 200; step++)
                {
                    _ = scheduler.Execute(new SimulationStepContext(
                        SessionId.New(), tick,
                        new SimulationInstant(tick),
                        new SimulationDuration(1)));
                    tick++;
                }
            }), 200);
    }

    Console.WriteLine();
    }
}
