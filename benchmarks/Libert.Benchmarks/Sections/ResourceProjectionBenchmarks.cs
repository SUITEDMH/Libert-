using Libert.Composition;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Economy;
using Libert.World;
using static Libert.Benchmarks.Program;

namespace Libert.Benchmarks;

/// <summary>
/// Measures the diagnostic resource-projection reads after the initial atomic
/// projection. Setup and warmup are outside the timed region; no duration is an
/// assertion or a hard budget.
/// </summary>
internal static class ResourceProjectionBenchmarks
{
    public static void Run()
    {
        Console.WriteLine("Projection des ResourceNode (lecture après projection initiale)");
        foreach (var count in new[] { 100, 1_000, 10_000 })
        {
            var iterations = count == 10_000 ? 7 : 5;

            var single = BuildWorld(count);
            Report($"  état unique N={count,6}",
                MedianOf(iterations, 2, () =>
                {
                    var state = single.Streamer.GetResourceNodeProjectionState(single.Node);
                    if (state.IsFailure)
                        throw new InvalidOperationException(state.Error?.Message);
                    _sink += (int)state.Value;
                }), 1);

            var all = BuildWorld(count);
            Report($"  projection complète N={count,6}",
                MedianOf(iterations, 2, () =>
                {
                    var states = all.Streamer.GetResourceNodeProjectionStates();
                    if (states.IsFailure)
                        throw new InvalidOperationException(states.Error?.Message);
                    _sink += states.Value.Count;
                }), 1);
        }
        Console.WriteLine();
    }

    private static (DynamicRegionStreamer Streamer, EntityId Node) BuildWorld(int count)
    {
        var store = new EntityStore();
        var nearZone = AddEntity(store, new Zone(
            "near", new ZoneBounds(0, 0, 10_000, 10_000), null));
        var farZone = AddEntity(store, new Zone(
            "far", new ZoneBounds(20_000, 20_000, 30_000, 30_000), null));
        _ = AddEntity(store, new WorldRegion(
            "near region", new ZoneBounds(0, 0, 10_000, 10_000)) { Zones = [nearZone] });
        _ = AddEntity(store, new WorldRegion(
            "far region", new ZoneBounds(20_000, 20_000, 30_000, 30_000))
            { Zones = [farZone] });
        var player = AddEntity(store, new Location(new WorldPosition(5, 5)));
        var item = ContentId.Parse("bench.item.fruit");
        var firstNode = default(EntityId);

        for (var index = 0; index < count; index++)
        {
            var nearNode = AddEntity(store,
                new Location(new WorldPosition(index % 10_001, index % 10_001)),
                new ResourceNode(item, Quantity: 1, Capacity: 3));
            _ = AddEntity(store,
                new Location(new WorldPosition(
                    20_000 + index % 10_001, 20_000 + index % 10_001)),
                new ResourceNode(item, Quantity: 1, Capacity: 3));
            if (index == 0)
                firstNode = nearNode;
        }

        var streamer = new DynamicRegionStreamer(
            store, SessionCodecs.Build(), focus: player, radiusCells: 12);
        var initial = streamer.Update();
        if (initial.IsFailure)
            throw new InvalidOperationException(initial.Error?.Message);
        return (streamer, firstNode);
    }

    private static EntityId AddEntity(
        EntityStore store, params IEntityComponent[] components)
    {
        var id = store.Create().Value;
        foreach (var component in components)
        {
            var added = store.AddComponent(id, component.GetType(), component);
            if (added.IsFailure)
                throw new InvalidOperationException(added.Error?.Message);
        }
        return id;
    }
}
