using System.Diagnostics;
using Libert.Composition;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.World;
using static Libert.Benchmarks.Program;

namespace Libert.Benchmarks;

/// <summary>
/// Measures initial projection time and managed allocations on the calling
/// thread. Each scenario uses fresh worlds and warmups outside its timed region.
/// These are indicative snapshots, never duration or memory test thresholds.
/// </summary>
internal static class StreamingCalibrationBenchmarks
{
    public static void Run()
    {
        Console.WriteLine("Calibration du streaming (chargement initial et allocations)");
        foreach (var count in new[] { 100, 1_000, 10_000 })
        {
            MeasureInitialProjection(count);
            MeasureTransitionAllocations(count);
        }
        Console.WriteLine();
    }

    private static void MeasureInitialProjection(int count)
    {
        var near = new WorldPosition(5, 5);
        var far = new WorldPosition(20_005, 20_005);
        var iterations = count == 10_000 ? 5 : 10;
        for (var run = 0; run < 2; run++)
        {
            var warmup = BuildWorld(count, near, far, projectInitially: false);
            EnsureApplied(warmup.Update());
        }

        var durationSamples = new double[iterations];
        var allocationSamples = new double[iterations];
        for (var run = 0; run < iterations; run++)
        {
            var streamer = BuildWorld(count, near, far, projectInitially: false);
            var watch = new Stopwatch();
            var before = GC.GetAllocatedBytesForCurrentThread();
            watch.Start();
            var initial = streamer.Update();
            watch.Stop();
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            EnsureApplied(initial);
            durationSamples[run] = watch.Elapsed.TotalMilliseconds * 1000d;
            allocationSamples[run] = allocated;
            _sink += initial.Value.LoadedEntities + initial.Value.UnloadedEntities;
        }

        Report($"  projection initiale N={count,6}/région",
            Median(durationSamples), 1);
        ReportAllocations(
            $"  allocations projection initiale N={count,6}/région",
            Median(allocationSamples));
    }

    private static void MeasureTransitionAllocations(int count)
    {
        var near = new WorldPosition(5, 5);
        var far = new WorldPosition(20_005, 20_005);
        var streamer = BuildWorld(count, near, far);
        var toFar = true;
        var iterations = count == 10_000 ? 5 : 10;
        for (var run = 0; run < 2; run++)
        {
            var warmup = streamer.Update(toFar ? far : near);
            EnsureApplied(warmup);
            toFar = !toFar;
        }

        var allocationSamples = new double[iterations];
        for (var run = 0; run < iterations; run++)
        {
            var focus = toFar ? far : near;
            toFar = !toFar;
            var before = GC.GetAllocatedBytesForCurrentThread();
            var updated = streamer.Update(focus);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            EnsureApplied(updated);
            _sink += updated.Value.LoadedEntities + updated.Value.UnloadedEntities;
            allocationSamples[run] = allocated;
        }

        ReportAllocations(
            $"  allocations transition N={count,6}/région",
            Median(allocationSamples));
    }

    private static DynamicRegionStreamer BuildWorld(
        int count, WorldPosition near, WorldPosition far,
        bool projectInitially = true)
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
        if (!projectInitially)
            return streamer;
        EnsureApplied(streamer.Update());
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

    private static void EnsureApplied(Result<DynamicRegionUpdate> updated)
    {
        if (updated.IsFailure || updated.Value.Deferred)
            throw new InvalidOperationException(
                updated.Error?.Message ?? "projection inattendue");
    }

    private static double Median(double[] samples)
    {
        Array.Sort(samples);
        return samples[samples.Length / 2];
    }

    private static void ReportAllocations(string label, double medianBytes)
    {
        Console.WriteLine(
            $"{label}  {medianBytes,12:F0} octets/op  " +
            $"{medianBytes / 1024d,10:F2} Kio/op");
    }
}
