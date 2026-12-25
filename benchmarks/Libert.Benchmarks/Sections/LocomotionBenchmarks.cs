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

internal static class LocomotionBenchmarks
{
    public static void Run()
    {
    Console.WriteLine("ai.wander (one Execute across N walkers, per walker)");
    foreach (var count in new[] { 100, 1_000, 10_000 })
    {
        var store = BuildWalkers(count, out var system, out var context);

        Report($"  Execute                    N={count,6}",
            MedianOf(30, 5, () =>
            {
                var result = system.Execute(context);
                if (result.Status != SystemExecutionStatus.Completed)
                    throw new InvalidOperationException(
                        $"walk failed: {result.Error?.Code}");
            }), count);
    }

    Console.WriteLine();
    }
}
