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

namespace Libert.Benchmarks;

/// <summary>
/// Hand-rolled measurements that feed ARCH-007. Nothing here asserts:
/// the test suite stays free of timing thresholds, and these numbers are
/// recorded in the architecture document, to be re-measured when the code
/// they describe changes. Run with:
/// <c>dotnet run --project benchmarks/Libert.Benchmarks -c Release</c>.
/// </summary>
internal static class Program
{
    public static void Main()
    {
        Console.WriteLine(
            "Libert- benchmarks — median of the iterations, microseconds");
        Console.WriteLine();

        StoreBenchmarks();
        CaptureBenchmarks();
        SchedulerBenchmarks();
        ZonesBenchmarks();
        LocomotionBenchmarks();
        ViewBenchmarks();
    }

    private static void StoreBenchmarks()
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

    private static void CaptureBenchmarks()
    {
        Console.WriteLine("EntityStoreSystem capture/restore (whole store)");
        foreach (var count in new[] { 100, 1_000, 10_000 })
        {
            var store = BuildStore(count, out _);
            var system = new EntityStoreSystem(store, NewRegistry());
            string? captured = null;
            object? raw = null;

            // SES-022: the raw copy is what runs while the session lock is
            // held; the encoding runs later, off the lock.
            Report($"  CaptureRawState (in lock)  N={count,6}",
                MedianOf(10, 2, () => raw = system.CaptureRawState()),
                1);
            if (raw is null)
                throw new InvalidOperationException("Raw capture produced nothing.");

            Report($"  CaptureState (total)       N={count,6}",
                MedianOf(10, 2, () => captured = system.CaptureState()),
                1);
            if (captured is null)
                throw new InvalidOperationException("Capture produced nothing.");

            var size = System.Text.Encoding.UTF8.GetByteCount(captured);
            Console.WriteLine(
                $"    capture size N={count,6}: {size} bytes");

            Report($"  EncodeState (off lock)     N={count,6}",
                MedianOf(10, 2, () => captured = system.EncodeState(raw!)),
                1);

            Report($"  RestoreState               N={count,6}",
                MedianOfRestore(captured), 1);
        }

        Console.WriteLine();
    }

    private static void SchedulerBenchmarks()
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

    private static void ZonesBenchmarks()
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

    /// <summary>
    /// What the host does between two frames, engine side (ARCH-007 §3.3):
    /// deciding who stays on screen, and rebuilding the status lines. Both
    /// shapes are measured side by side, so the numbers say what the change
    /// bought instead of assuming it.
    /// </summary>
    private static void ViewBenchmarks()
    {
        Console.WriteLine("Vue (travail hote par image, N PNJ, par PNJ)");
        foreach (var count in new[] { 100, 1_000, 10_000 })
        {
            var store = BuildCrowd(count, out var focus, out var campBounds,
                out var ids);
            AssertReadable(store, focus);
            var focusPoint = Interest.FocusPoint(store, focus)!.Value;

            Report($"  filtre, foyer relu par PNJ N={count,6}",
                MedianOf(50, 5, () =>
                {
                    var visible = 0;
                    foreach (var id in ids)
                    {
                        var location = store.Get<Location>(id);
                        if (location.IsFailure)
                            continue;
                        if (!Interest.IsNear(store, focus,
                                location.Value.Position, 12))
                            continue;
                        visible++;
                    }

                    _sink += visible;
                }), count);

            Report($"  filtre, foyer lu une fois N={count,6}",
                MedianOf(50, 5, () =>
                {
                    var visible = 0;
                    foreach (var id in ids)
                    {
                        var location = store.Get<Location>(id);
                        if (location.IsFailure)
                            continue;
                        if (!Interest.IsNear(focusPoint,
                                location.Value.Position, 12))
                            continue;
                        visible++;
                    }

                    _sink += visible;
                }), count);

            Report($"  salle, Zones.At par PNJ   N={count,6}",
                MedianOf(20, 3, () =>
                {
                    var shown = 0;
                    foreach (var id in ids)
                    {
                        var location = store.Get<Location>(id);
                        if (location.IsFailure)
                            continue;
                        var zone = Zones.At(store, location.Value.Position);
                        if (!zone.IsSuccess || !campBounds.Contains(
                                location.Value.Position))
                            continue;
                        shown++;
                    }

                    _sink += shown;
                }), count);

            Report($"  salle, bornes du camp     N={count,6}",
                MedianOf(50, 5, () =>
                {
                    var shown = 0;
                    foreach (var id in ids)
                    {
                        var location = store.Get<Location>(id);
                        if (location.IsFailure)
                            continue;
                        if (!campBounds.Contains(location.Value.Position))
                            continue;
                        shown++;
                    }

                    _sink += shown;
                }), count);
        }

        var hudStore = BuildCrowd(1_000, out var hudFocus, out _, out _);
        AssertReadable(hudStore, hudFocus);
        Report("  HUD, panneau complet      ",
            MedianOf(200, 20, () => _sink += HudText(hudStore, hudFocus).Length), 1);

        Console.WriteLine();
    }

    /// <summary>
    /// One tile map with a camp inside it and N wanderers spread over the
    /// whole plain, plus the player standing in the camp: the shape the host
    /// really walks, not a copy of the code under test.
    /// </summary>
    private static EntityStore BuildCrowd(
        int count, out EntityId focus, out ZoneBounds campBounds,
        out EntityId[] ids)
    {
        var store = new EntityStore();
        var plain = Zones.Create(store, "plaine",
            new ZoneBounds(0, 0, 1_000, 1_000)).Value;
        campBounds = new ZoneBounds(10, 10, 40, 40);
        _ = Zones.Create(store, "camp", campBounds, plain);

        focus = store.Create().Value;
        _ = store.Set(focus, new Location(new WorldPosition(25, 25)));

        ids = new EntityId[count];
        for (var index = 0; index < count; index++)
        {
            var position = new WorldPosition(index % 997, index * 7 % 997);
            var id = store.Create().Value;
            _ = store.Set(id, new Location(position));
            _ = store.Set(id, new Walker(
                new WorldPosition(0, 0), SpeedPerSecond: 1, CarryUnitTicks: 0));
            ids[index] = id;
        }

        return store;
    }

    private static void AssertReadable(EntityStore store, EntityId focus)
    {
        if (store.Get<Location>(focus).IsFailure)
            throw new InvalidOperationException("focus illisible");
    }

    /// <summary>Roughly what <c>BuildStatusText</c> costs: the position line
    /// (a zone lookup) and a handful of interpolations.</summary>
    private static string HudText(EntityStore store, EntityId focus)
    {
        var location = store.Get<Location>(focus);
        if (location.IsFailure)
            return "Position inconnue";

        var zone = Zones.At(store, location.Value.Position);
        var needs = store.Get<Needs>(focus);
        return "Libert - hôte Godot\n"
            + $"Tick : 42\n"
            + $"Horloge : {1_234_567} ticks (vitesse 1×)\n"
            + (needs.IsSuccess
                ? $"Habitant - faim {needs.Value.Hunger}/100, énergie {needs.Value.Energy}/100"
                : "Lecture des besoins impossible")
            + "\n"
            + $"Position : ({location.Value.Position.X}, {location.Value.Position.Y})"
            + (zone.IsSuccess ? $" - zone {zone.Value}" : string.Empty)
            + "\nJoueur : BOUBA - tenue tunique"
            + "\nPNJ en errance : 1000 (visibles : 3)"
            + "\nMétier : cueilleur - Réserve : 12"
            + "\nSaison : pluies - Météo : clair"
            + "\nDéplacement : ZQSD / WASD / flèches - P : changer la tenue";
    }

    private static void LocomotionBenchmarks()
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

    /// <summary>
    /// One zone and N walkers on the diagonal toward the far corner, built
    /// outside the timing. Repeated runs walk them in, redraw their targets
    /// and keep them moving, so the measured work stays representative.
    /// </summary>
    private static WanderSystem BuildWalkers(
        int count, out WanderSystem system, out SimulationStepContext context)
    {
        var store = new EntityStore();
        _ = Zones.Create(store, "plain",
            new ZoneBounds(0, 0, 10_000, 10_000)).Value;
        var randomness = new SimulationRandomness(42);
        randomness.StartSession();
        for (var index = 0; index < count; index++)
        {
            var position = new WorldPosition(
                index % 9_973, (index * 7) % 9_973);
            var id = store.Create().Value;
            _ = store.Set(id, new Location(position));
            _ = store.Set(id, new Walker(
                new WorldPosition(10_000 - position.X,
                    10_000 - position.Y),
                SpeedPerSecond: 10, CarryUnitTicks: 0));
        }

        context = new SimulationStepContext(SessionId.New(), 0,
            new SimulationInstant(0),
            new SimulationDuration(TimeSpan.TicksPerSecond));
        system = new WanderSystem(store, randomness);
        return system;
    }

    private static EntityStore BuildStore(int count, out List<EntityId> ids)
    {
        var store = new EntityStore();
        ids = new List<EntityId>(count);
        for (var index = 0; index < count; index++)
        {
            var id = store.Create().Value;
            _ = store.Add(id, new BenchComponent(index));
            ids.Add(id);
        }

        return store;
    }

    /// <summary>
    /// Columns and cell size of the zone grid: sized for count + 1 cells,
    /// so the extra zone always fits a free cell inside the root.
    /// </summary>
    private static (int Columns, int Cell) Grid(int count)
    {
        var columns = (int)Math.Ceiling(Math.Sqrt(count + 1));
        return (columns, 1000 / columns);
    }

    private static EntityStore BuildZones(int count, out EntityId root)
    {
        var store = new EntityStore();
        root = Zones.Create(store, "root",
            new ZoneBounds(0, 0, 1000, 1000)).Value;
        var (columns, cell) = Grid(count);
        for (var index = 0; index < count; index++)
        {
            var column = index % columns;
            var row = index / columns;
            _ = Zones.Create(store, $"zone{index}",
                new ZoneBounds(
                    column * cell, row * cell,
                    (column + 1) * cell - 1, (row + 1) * cell - 1),
                root);
        }

        return store;
    }

    private static ComponentCodecRegistry NewRegistry()
    {
        var registry = new ComponentCodecRegistry();
        _ = registry.Register(new BenchComponentCodec());
        _ = registry.Register(new CharacterIdentityCodec());
        _ = registry.Register(new VitalAttributesCodec());
        return registry;
    }

    /// <summary>Median microseconds of <paramref name="iterations"/> runs.</summary>
    private static double MedianOf(
        int iterations, int warmup, Action action)
    {
        for (var run = 0; run < warmup; run++)
            action();

        var samples = new double[iterations];
        for (var run = 0; run < iterations; run++)
        {
            var watch = Stopwatch.StartNew();
            action();
            watch.Stop();
            samples[run] = watch.Elapsed.TotalMilliseconds * 1000d;
        }

        Array.Sort(samples);
        return samples[samples.Length / 2];
    }

    /// <summary>Restore needs a fresh store every run, built outside the timing.</summary>
    private static double MedianOfRestore(string captured)
    {
        const int iterations = 10;
        var samples = new double[iterations];
        for (var run = 0; run < iterations; run++)
        {
            var store = new EntityStore();
            var system = new EntityStoreSystem(store, NewRegistry());
            var watch = Stopwatch.StartNew();
            _ = system.RestoreState(captured);
            watch.Stop();
            samples[run] = watch.Elapsed.TotalMilliseconds * 1000d;
        }

        Array.Sort(samples);
        return samples[samples.Length / 2];
    }

    /// <summary>One more zone needs a fresh grid every run, built outside the timing.</summary>
    private static double MedianOfCreateZones(int count, ZoneBounds extraBounds)
    {
        const int iterations = 10;
        var samples = new double[iterations];
        for (var run = 0; run < iterations; run++)
        {
            // The root must belong to THIS store: passing another store's
            // root would measure entity.unknown instead of the checks.
            var store = BuildZones(count, out var root);
            var watch = Stopwatch.StartNew();
            var created = Zones.Create(
                store, $"extra{run}", extraBounds, root);
            watch.Stop();
            if (created.IsFailure)
                throw new InvalidOperationException(created.Error!.Message);
            samples[run] = watch.Elapsed.TotalMilliseconds * 1000d;
        }

        Array.Sort(samples);
        return samples[samples.Length / 2];
    }

    private static void Report(string label, double medianMicros, int operations)
    {
        var perOperation = medianMicros / operations;
        Console.WriteLine(
            $"{label}  {medianMicros,10:F2} µs total  " +
            $"{perOperation,10:F3} µs/op");
    }

    /// <summary>Kept so the measured loops are not optimised away.</summary>
    private static int _sink;

    private sealed record BenchComponent(int Value) : IEntityComponent;

    private sealed class BenchComponentCodec : IComponentCodec<BenchComponent>
    {
        public ContentId Key { get; } = ContentId.Parse("bench.component");

        public string Write(BenchComponent component)
            => $"{{\"value\":{component.Value}}}";

        public Result<BenchComponent> Read(string json)
        {
            using var document = System.Text.Json.JsonDocument.Parse(json);
            return Result<BenchComponent>.Success(new BenchComponent(
                document.RootElement.GetProperty("value").GetInt32()));
        }
    }

    private sealed class NoOpSystem(ContentId id) : ISimulationSystem
    {
        public SystemDescriptor Descriptor { get; } = new(
            id,
            contractVersion: 1,
            SimulationPhase.ScheduledSystems,
            SystemPriority.Normal,
            SimulationDuration.Zero);

        public ValueTask<Result> InitializeAsync(
            CancellationToken cancellationToken)
            => ValueTask.FromResult(Result.Success());

        public SystemExecutionResult Execute(in SimulationStepContext context)
            => SystemExecutionResult.Completed();

        public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(Result.Success());
    }
}
