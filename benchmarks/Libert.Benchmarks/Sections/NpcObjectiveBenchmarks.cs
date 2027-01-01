using System.Diagnostics;
using Libert.AI;
using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;
using Libert.Simulation.Systems;
using Libert.World;
using static Libert.Benchmarks.Program;

namespace Libert.Benchmarks;

/// <summary>Measures the host objective path without turning timings into tests.</summary>
internal static class NpcObjectiveBenchmarks
{
    public static void Run()
    {
        Console.WriteLine("ai.npc_objectives (one Execute, N projected NPCs)");
        foreach (var count in new[] { 100, 1_000, 10_000 })
        {
            var (system, context) = Build(count);
            Measure(count, system, context, count == 10_000 ? 7 : 15);
        }
        Console.WriteLine();
        RelationBonusBenchmark();
    }

    private static void Measure(
        int count, NpcObjectiveSystem system, SimulationStepContext context, int iterations)
    {
        for (var warmup = 0; warmup < 10; warmup++)
            Execute(system, context);

        var times = new double[iterations];
        var allocations = new long[iterations];
        for (var iteration = 0; iteration < iterations; iteration++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var watch = Stopwatch.StartNew();
            Execute(system, context);
            watch.Stop();
            allocations[iteration] = GC.GetAllocatedBytesForCurrentThread() - before;
            times[iteration] = watch.Elapsed.TotalMilliseconds * 1000d;
        }
        Array.Sort(times);
        Array.Sort(allocations);
        Console.WriteLine(
            $"  Execute N={count,6}  {times[times.Length / 2],10:F2} µs  "
            + $"{allocations[allocations.Length / 2] / 1024d,10:F2} Kio/tick");
    }

    private static void Execute(NpcObjectiveSystem system, SimulationStepContext context)
    {
        var result = system.Execute(context);
        if (result.Status != SystemExecutionStatus.Completed)
            throw new InvalidOperationException(result.Error?.Message ?? "objective failed");
    }

    private static void RelationBonusBenchmark()
    {
        Console.WriteLine("ai.npc_relation_bonus (repeated unique-target resolution)");
        var targetDefinition = ContentId.Parse("npc.relation_target");
        var fillerDefinition = ContentId.Parse("npc.relation_filler");
        foreach (var count in new[] { 100, 1_000, 10_000 })
        {
            var store = new EntityStore();
            var target = store.Create(targetDefinition).Value;
            var npc = store.Create().Value;
            _ = store.Set(npc, new SocialRelations(
            [
                new RelationLink(target, RelationKind.Friend, 80),
            ]));
            for (var index = 0; index < count; index++)
                _ = store.Create(fillerDefinition).Value;

            var habit = new NpcHabit(
                ContentId.Parse("npc.habit.relation"), NpcObjectiveKind.Wander,
                60, null, 0, 0, RelationTarget: targetDefinition,
                RelationKind: RelationKind.Friend, RelationWeight: 100);
            var median = MedianOf(10, 2, () =>
                _sink += NpcRelationBonus.Calculate(store, npc, habit));
            Report($"  Calculate N={count + 2,6}", median, 1);
        }
        Console.WriteLine();
    }

    private static (NpcObjectiveSystem System, SimulationStepContext Context) Build(int count)
    {
        var store = new EntityStore();
        var focus = store.Create().Value;
        _ = store.Set(focus, new Location(new WorldPosition(0, 0)));
        for (var index = 0; index < count; index++)
        {
            var id = store.Create().Value;
            _ = store.Set(id, new Location(new WorldPosition(index % 10, index % 10)));
            _ = store.Set(id, new Needs(70, 30));
            _ = store.Set(id, NpcObjectiveRuntimeState.Create(NpcSimulationLevel.Detailed));
        }
        var system = new NpcObjectiveSystem(
            store, new NeedsSystem(store), focus: focus, radiusCells: 12,
            levelProvider: NpcSimulationLevelPolicy.Select);
        var context = new SimulationStepContext(
            SessionId.New(), 0, new SimulationInstant(0),
            new SimulationDuration(166_667));
        return (system, context);
    }
}
