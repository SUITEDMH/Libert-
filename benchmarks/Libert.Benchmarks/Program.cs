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
    public static void Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--session-codecs")
        {
            SessionCodecBenchmarks.Run();
            return;
        }

        Console.WriteLine(
            "Libert- benchmarks : median of the iterations, microseconds");
        Console.WriteLine();

        StoreBenchmarks.Run();
        CaptureBenchmarks.Run();
        SessionCodecBenchmarks.Run();
        TransitionBenchmarks.Run();
        ResourceProjectionBenchmarks.Run();
        SchedulerBenchmarks.Run();
        NpcObjectiveBenchmarks.Run();
        ZonesBenchmarks.Run();
        LocomotionBenchmarks.Run();
        ViewBenchmarks.Run();
        StreamingCalibrationBenchmarks.Run();
    }

    /// <summary>
    /// One tile map with a camp inside it and N wanderers spread over the
    /// whole plain, plus the player standing in the camp: the shape the host
    /// really walks, not a copy of the code under test.
    /// </summary>
    internal static EntityStore BuildCrowd(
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

    internal static void AssertReadable(EntityStore store, EntityId focus)
    {
        if (store.Get<Location>(focus).IsFailure)
            throw new InvalidOperationException("focus illisible");
    }

    /// <summary>Roughly what <c>BuildStatusText</c> costs: the position line
    /// (a zone lookup) and a handful of interpolations.</summary>
    internal static string HudText(EntityStore store, EntityId focus)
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

    /// <summary>
    /// One zone and N walkers on the diagonal toward the far corner, built
    /// outside the timing. Repeated runs walk them in, redraw their targets
    /// and keep them moving, so the measured work stays representative.
    /// </summary>
    internal static WanderSystem BuildWalkers(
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

    internal static EntityStore BuildStore(int count, out List<EntityId> ids)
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
    internal static (int Columns, int Cell) Grid(int count)
    {
        var columns = (int)Math.Ceiling(Math.Sqrt(count + 1));
        return (columns, 1000 / columns);
    }

    internal static EntityStore BuildZones(int count, out EntityId root)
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

    internal static ComponentCodecRegistry NewRegistry()
    {
        var registry = new ComponentCodecRegistry();
        _ = registry.Register(new BenchComponentCodec());
        _ = registry.Register(new CharacterIdentityCodec());
        _ = registry.Register(new VitalAttributesCodec());
        return registry;
    }

    /// <summary>Median microseconds of <paramref name="iterations"/> runs.</summary>
    internal static double MedianOf(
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
    internal static double MedianOfRestore(string captured)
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
    internal static double MedianOfCreateZones(int count, ZoneBounds extraBounds)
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

    internal static void Report(string label, double medianMicros, int operations)
    {
        var perOperation = medianMicros / operations;
        Console.WriteLine(
            $"{label}  {medianMicros,10:F2} µs total  " +
            $"{perOperation,10:F3} µs/op");
    }

    /// <summary>Kept so the measured loops are not optimised away.</summary>
    internal static int _sink;

    internal sealed record BenchComponent(int Value) : IEntityComponent;

    internal sealed class BenchComponentCodec : IComponentCodec<BenchComponent>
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

    internal sealed class NoOpSystem(ContentId id) : ISimulationSystem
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
