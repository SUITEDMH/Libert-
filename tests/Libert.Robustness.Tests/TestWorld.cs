using Libert.AI;
using Libert.Characters;
using Libert.Composition;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Economy;
using Libert.Simulation.Entities;
using Libert.Simulation.Randomness;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;
using Libert.World;

namespace Libert.Robustness.Tests;

/// <summary>
/// Shared harness for the robustness campaign: one store, the full codec
/// set, the standard systems, a frozen time source so ticks never defer,
/// and a recording capture writer so save and restore can be abused.
/// </summary>
internal sealed class TestWorld
{
    private EntityStore _store;
    private SessionCoordinator _session;
    private readonly bool _includeRegrowth;

    public EntityStore Store => _store;
    public SessionCoordinator Session => _session;
    public SimulationScheduler Scheduler { get; }
    public RecordingWriter Writer { get; }

    public TestWorld(
        ulong? seed = null, EntityStore? store = null,
        SessionId? sessionId = null, bool includeRegrowth = false)
    {
        _store = store ?? new EntityStore();
        _includeRegrowth = includeRegrowth;
        Writer = new RecordingWriter();
        Scheduler = new SimulationScheduler();
        var randomness = new SimulationRandomness(seed ?? 1ul);
        RegisterSystems(Scheduler, _store, randomness, _includeRegrowth);
        _session = NewSession(randomness, sessionId ?? SessionId.New());
    }

    public async Task InitializeAsync()
        => Assert.True((await _session.InitializeAsync()).IsSuccess);

    /// <summary>
    /// Swaps in a brand-new session restored from the last capture, with the
    /// matching seed so randomness verification passes. The fuzz keeps
    /// hitting live state through this world after every restore.
    /// </summary>
    public async Task RestoreFromLastCaptureAsync()
    {
        Assert.NotNull(Writer.Last);
        var capture = Writer.Last!;
        var seed = capture.Randomness?.SessionSeed ?? 1ul;

        var freshStore = new EntityStore();
        var freshScheduler = new SimulationScheduler();
        var restoredRandomness = new SimulationRandomness(seed);
        RegisterSystems(freshScheduler, freshStore, restoredRandomness, _includeRegrowth);
        var restored = new SessionCoordinator(capture.SessionId, freshScheduler,
            timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(Writer, automaticInterval: null),
            randomness: restoredRandomness);

        var result = await restored.InitializeRestoredAsync(capture);
        Assert.True(result.IsSuccess,
            $"restore refusée : {result.Error?.Code} - {result.Error?.Message}");

        _store = freshStore;
        _session = restored;
    }

    private SessionCoordinator NewSession(SimulationRandomness randomness, SessionId id)
        => new(id, Scheduler,
            timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(Writer, automaticInterval: null),
            randomness: randomness);

    private static void RegisterSystems(
        SimulationScheduler scheduler, EntityStore store,
        SimulationRandomness randomness, bool includeRegrowth)
    {
        Assert.True(scheduler.Register(
            new EntityStoreSystem(store, FullCodecs())).IsSuccess);
        Assert.True(scheduler.Register(new NeedsSystem(store)).IsSuccess);
        Assert.True(scheduler.Register(new HealthSystem(store)).IsSuccess);
        Assert.True(scheduler.Register(new WanderSystem(store, randomness)).IsSuccess);
        if (includeRegrowth)
            Assert.True(scheduler.Register(new RegrowthSystem(store)).IsSuccess);
    }

    /// <summary>
    /// The very list the host runs with, so the campaign exercises the codecs a
    /// real session has, not a convenient subset.
    /// </summary>
    private static ComponentCodecRegistry FullCodecs() => SessionCodecs.Build();

    internal sealed class RecordingWriter : ISessionCaptureWriter
    {
        public SessionCapture? Last { get; set; }

        public ValueTask<Result> WriteAsync(
            SessionCapture capture, CancellationToken cancellationToken)
        {
            Last = capture;
            return ValueTask.FromResult(Result.Success());
        }
    }

    /// <summary>Frozen monotonic source: the loop's work budget never
    /// defers a tick, so Update drives every tick itself.</summary>
    internal sealed class FrozenTimeSource : IMonotonicTimeSource
    {
        public long GetTimestamp() => 0;

        public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
            => TimeSpan.Zero;
    }
}
