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

internal static class StoreBenchmarks
{
    public static void Run()
    {
    Console.WriteLine("EntityStore (per operation, population N)");
    foreach (var count in new[] { 100, 1_000, 10_000 })
    {
        var store = BuildStore(count, out var ids);

        Report($"  Get<BenchComponent>        N={count,6}",
            MedianOf(50, 5, () =>
            {
                foreach (var id in ids)
                    _ = store.Get<BenchComponent>(id);
            }), ids.Count);

        Report($"  Set                        N={count,6}",
            MedianOf(50, 5, () =>
            {
                for (var index = 0; index < ids.Count; index++)
                    _ = store.Set(ids[index], new BenchComponent(index));
            }), ids.Count);

        Report($"  Contains                   N={count,6}",
            MedianOf(50, 5, () =>
            {
                foreach (var id in ids)
                    _ = store.Contains(id);
            }), ids.Count);

        Report($"  With<BenchComponent> full  N={count,6}",
            MedianOf(30, 5, () =>
            {
                _ = store.With<BenchComponent>();
            }), ids.Count);
    }

    // The known O(n) debt: every Remove scans the creation order.
    foreach (var count in new[] { 100, 1_000, 10_000 })
    {
        var store = BuildStore(count, out _);
        const int batch = 100;
        Report($"  Create+Add+Remove cycle    N={count,6}",
            MedianOf(10, 2, () =>
            {
                var created = new List<EntityId>(batch);
                for (var index = 0; index < batch; index++)
                {
                    var id = store.Create().Value;
                    _ = store.Add(id, new BenchComponent(index));
                    created.Add(id);
                }

                foreach (var id in created)
                    _ = store.Remove(id);
            }), batch);
    }

    Console.WriteLine();
    }
}
