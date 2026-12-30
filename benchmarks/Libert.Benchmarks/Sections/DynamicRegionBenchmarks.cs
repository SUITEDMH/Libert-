using System.Diagnostics;
using Libert.Composition;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.World;
using static Libert.Benchmarks.Program;

namespace Libert.Benchmarks;

/// <summary>
/// Measures the synchronous cost of projecting a world around a moving focus.
/// These are measurements, not performance assertions: ADR-0007 keeps timing
/// thresholds out of the test suite.
/// </summary>
internal static class DynamicRegionBenchmarks
{
    private static readonly WorldPosition NearFocus = new(5, 5);
    private static readonly WorldPosition FarFocus = new(1_005, 1_005);

    public static void Run()
    {
        Console.WriteLine("Streaming dynamique (mises a jour de projection)");
        foreach (var count in new[] { 10, 100, 1_000 })
        {
            var streamer = BuildStreamer(count);
            Ensure(streamer.Update());

            Report($"  projection stable N={count,6}",
                MedianOf(30, 5, () =>
                {
                    var updated = streamer.Update(NearFocus);
                    Ensure(updated);
                    _sink += updated.Value.ActiveEntities;
                }), 1);

            Report($"  transition vers lointaine N={count,6}",
                MedianOfTransition(streamer, NearFocus, FarFocus), 1);
            Report($"  transition vers proche N={count,6}",
                MedianOfTransition(streamer, FarFocus, NearFocus), 1);
        }

        Console.WriteLine();
    }

    private static DynamicRegionStreamer BuildStreamer(int entitiesPerRegion)
    {
        var store = new EntityStore();
        var nearZone = Add(store, new Zone(
            "near", new ZoneBounds(0, 0, 100, 100), null));
        var farZone = Add(store, new Zone(
            "far", new ZoneBounds(1_000, 1_000, 1_100, 1_100), null));
        _ = Add(store, new WorldRegion(
            "near region", new ZoneBounds(0, 0, 100, 100))
        {
            Zones = [nearZone]
        });
        _ = Add(store, new WorldRegion(
            "far region", new ZoneBounds(1_000, 1_000, 1_100, 1_100))
        {
            Zones = [farZone]
        });

        var player = Add(store, new Location(NearFocus));
        for (var index = 0; index < entitiesPerRegion; index++)
        {
            _ = Add(store, new Location(new WorldPosition(
                index % 100, (index * 7) % 100)));
            _ = Add(store, new Location(new WorldPosition(
                1_000 + index % 100, 1_000 + (index * 7) % 100)));
        }

        // Entities outside every region remain active and exercise the global
        // part of the projection without making the transition nondeterministic.
        _ = Add(store, new Location(new WorldPosition(5_000, 5_000)));
        return new DynamicRegionStreamer(
            store, SessionCodecs.Build(), focus: player, radiusCells: 12);
    }

    private static EntityId Add(EntityStore store, IEntityComponent component)
    {
        var created = store.Create();
        if (created.IsFailure)
            throw new InvalidOperationException(created.Error?.Message);
        var added = store.AddComponent(
            created.Value, component.GetType(), component);
        if (added.IsFailure)
            throw new InvalidOperationException(added.Error?.Message);
        return created.Value;
    }

    private static double MedianOfTransition(
        DynamicRegionStreamer streamer,
        WorldPosition from,
        WorldPosition to)
    {
        const int iterations = 10;
        const int warmup = 2;
        var samples = new double[iterations];
        for (var run = 0; run < warmup + iterations; run++)
        {
            // Establish the opposite projection outside the measured interval,
            // so every sample is a real load/unload transition.
            Ensure(streamer.Update(from));
            var watch = Stopwatch.StartNew();
            var updated = streamer.Update(to);
            watch.Stop();
            Ensure(updated);
            if (updated.Value.LoadedEntities == 0
                && updated.Value.UnloadedEntities == 0)
                throw new InvalidOperationException(
                    "The measured update did not change the projection.");
            if (run >= warmup)
                samples[run - warmup] = watch.Elapsed.TotalMilliseconds * 1000d;
        }

        Array.Sort(samples);
        return samples[samples.Length / 2];
    }

    private static void Ensure(Result<DynamicRegionUpdate> result)
    {
        if (result.IsFailure)
            throw new InvalidOperationException(result.Error?.Message);
    }
}
