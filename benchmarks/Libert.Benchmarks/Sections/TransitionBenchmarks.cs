using Libert.Composition;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.World;
using static Libert.Benchmarks.Program;

namespace Libert.Benchmarks;

/// <summary>
/// Measures the main-thread cost of a complete atomic projection transition.
/// Setup and the initial projection are outside the timed region. The console
/// benchmark reports medians and never turns a duration into a test assertion.
/// </summary>
internal static class TransitionBenchmarks
{
    public static void Run()
    {
        Console.WriteLine("Transition de projection dynamique (une région bascule à l'autre)");
        foreach (var count in new[] { 100, 1_000, 10_000 })
        {
            var near = new WorldPosition(5, 5);
            var far = new WorldPosition(20_005, 20_005);
            var streamer = BuildTransitionWorld(count, near, far);
            var toFar = true;
            var iterations = count == 10_000 ? 5 : 10;

            Report($"  transition atomique N={count,6}/région",
                MedianOf(iterations, 2, () =>
                {
                    var updated = streamer.Update(toFar ? far : near);
                    toFar = !toFar;
                    if (updated.IsFailure || updated.Value.Deferred)
                        throw new InvalidOperationException(
                            updated.Error?.Message ?? "transition inattendue");
                    _sink += updated.Value.LoadedEntities + updated.Value.UnloadedEntities;
                }), 1);
        }
        Console.WriteLine();
    }

    private static DynamicRegionStreamer BuildTransitionWorld(
        int count, WorldPosition near, WorldPosition far)
    {
        var store = new EntityStore();
        var nearZone = AddEntity(store, new Zone(
            "near", new ZoneBounds(0, 0, 10_000, 10_000), null));
        var farZone = AddEntity(store, new Zone(
            "far", new ZoneBounds(20_000, 20_000, 30_000, 30_000), null));
        _ = AddEntity(store, new WorldRegion(
            "near region", new ZoneBounds(0, 0, 10_000, 10_000)) { Zones = [nearZone] });
        _ = AddEntity(store, new WorldRegion(
            "far region", new ZoneBounds(20_000, 20_000, 30_000, 30_000)) { Zones = [farZone] });
        var player = AddEntity(store, new Location(near));

        for (var index = 0; index < count; index++)
        {
            _ = AddEntity(store, new Location(new WorldPosition(
                index % 10_001, index % 10_001)));
            _ = AddEntity(store, new Location(new WorldPosition(
                20_000 + index % 10_001, 20_000 + index % 10_001)));
        }

        var streamer = new DynamicRegionStreamer(
            store, SessionCodecs.Build(), focus: player, radiusCells: 12);
        var initial = streamer.Update();
        if (initial.IsFailure)
            throw new InvalidOperationException(initial.Error?.Message);
        return streamer;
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
