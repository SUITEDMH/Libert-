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

internal static class ZonesBenchmarks
{
    public static void Run()
    {
    Console.WriteLine("Zones (grid of children inside one root)");
    foreach (var count in new[] { 100, 1_000 })
    {
        var store = BuildZones(count, out _);
        var (columns, cell) = Grid(count);
        var probeColumn = (count / 2) % columns;
        var probeRow = count / 2 / columns;
        var probe = new WorldPosition(
            probeColumn * cell + cell / 2,
            probeRow * cell + cell / 2);

        Report($"  At(point)                  M={count,6}",
            MedianOf(100, 10, () =>
            {
                var located = Zones.At(store, probe);
                if (located.IsFailure)
                    throw new InvalidOperationException(
                        located.Error!.Message);
            }), 1);

        var extraColumn = count % columns;
        var extraRow = count / columns;
        var extraBounds = new ZoneBounds(
            extraColumn * cell, extraRow * cell,
            (extraColumn + 1) * cell - 1, (extraRow + 1) * cell - 1);
        Report($"  Create (overlap check)     M={count,6}",
            MedianOfCreateZones(count, extraBounds), 1);
    }

    Console.WriteLine();
    }
}
