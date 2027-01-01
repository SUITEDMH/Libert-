using Libert.AI;
using Libert.Characters;
using Libert.Composition;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Simulation.Entities;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Time;
using Libert.World;

namespace Libert.Composition.Tests;

public sealed class NpcCanonicalPersistenceTests
{
    [Fact]
    public async Task CanonicalState_RoundTripsThroughJsonAndResumesWithoutDivergence()
    {
        var writer = new RecordingWriter();
        var (source, sourceStore) = BuildSession(SessionId.New(), writer);
        Assert.True((await source.InitializeAsync()).IsSuccess);
        var id = sourceStore.Create().Value;
        Assert.True(sourceStore.Set(id, new Needs(20, 80)).IsSuccess);
        Assert.True(sourceStore.Set(id, new Location(new WorldPosition(0, 0))).IsSuccess);
        Assert.True(sourceStore.Set(id,
            NpcObjectiveRuntimeState.Create(NpcSimulationLevel.Detailed)).IsSuccess);
        Assert.True(sourceStore.Set(id, NpcCanonicalSimulation.Create()).IsSuccess);
        Assert.True(sourceStore.Set(id, NpcMemory.Empty).IsSuccess);
        Assert.True(sourceStore.Set(id, CareerProgress.Empty).IsSuccess);
        Assert.True(sourceStore.Set(id, SkillSet.Empty).IsSuccess);

        Assert.True(source.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        var savedNeeds = sourceStore.Get<Needs>(id).Value;
        var savedRuntime = sourceStore.Get<NpcObjectiveRuntimeState>(id).Value;
        var savedMemory = sourceStore.Get<NpcMemory>(id).Value;
        var savedClock = sourceStore.Get<NpcCanonicalSimulation>(id).Value;
        Assert.True((await source.SaveAsync()).IsSuccess);

        var json = SessionCapturePayload.ToJson(writer.Last!);
        var read = SessionCapturePayload.FromJson(json);
        Assert.True(read.IsSuccess, read.Error?.Message);
        Assert.Equal(SessionCapture.CurrentNpcSimulationVersion,
            read.Value.NpcSimulationVersion);

        // Advance the source by the same duration that the restored session will
        // receive; both runs must produce the same canonical components.
        Assert.True(source.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        var expectedNeeds = sourceStore.Get<Needs>(id).Value;
        var expectedRuntime = sourceStore.Get<NpcObjectiveRuntimeState>(id).Value;
        var expectedMemory = sourceStore.Get<NpcMemory>(id).Value;
        var expectedClock = sourceStore.Get<NpcCanonicalSimulation>(id).Value;

        var (restored, restoredStore) = BuildSession(read.Value.SessionId, new RecordingWriter());
        Assert.True((await restored.InitializeRestoredAsync(read.Value)).IsSuccess);
        Assert.Equal(savedNeeds, restoredStore.Get<Needs>(id).Value);
        Assert.Equal(savedRuntime, restoredStore.Get<NpcObjectiveRuntimeState>(id).Value);
        Assert.Equal(savedMemory.Entries.ToArray(),
            restoredStore.Get<NpcMemory>(id).Value.Entries.ToArray());
        Assert.Equal(savedClock, restoredStore.Get<NpcCanonicalSimulation>(id).Value);
        Assert.True(restoredStore.Get<CareerProgress>(id).IsSuccess);
        Assert.True(restoredStore.Get<SkillSet>(id).IsSuccess);

        Assert.True(restored.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        Assert.Equal(expectedNeeds, restoredStore.Get<Needs>(id).Value);
        Assert.Equal(expectedRuntime, restoredStore.Get<NpcObjectiveRuntimeState>(id).Value);
        Assert.Equal(expectedMemory.Entries.ToArray(),
            restoredStore.Get<NpcMemory>(id).Value.Entries.ToArray());
        Assert.Equal(expectedClock, restoredStore.Get<NpcCanonicalSimulation>(id).Value);

        Assert.True((await restored.StopAsync()).IsSuccess);
        Assert.True((await source.StopAsync()).IsSuccess);
    }

    private static (SessionCoordinator Session, EntityStore Store) BuildSession(
        SessionId id, RecordingWriter writer)
    {
        var store = new EntityStore();
        var needs = new NeedsSystem(store);
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(
            new EntityStoreSystem(store, SessionCodecs.Build())).IsSuccess);
        Assert.True(scheduler.Register(needs).IsSuccess);
        Assert.True(scheduler.Register(new NpcObjectiveSystem(store, needs)).IsSuccess);
        var session = new SessionCoordinator(
            id, scheduler, timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(writer, automaticInterval: null));
        return (session, store);
    }

    private sealed class RecordingWriter : ISessionCaptureWriter
    {
        public SessionCapture? Last { get; private set; }

        public ValueTask<Result> WriteAsync(
            SessionCapture capture, CancellationToken cancellationToken)
        {
            Last = capture;
            return ValueTask.FromResult(Result.Success());
        }
    }

    private sealed class FrozenTimeSource : IMonotonicTimeSource
    {
        public long GetTimestamp() => 0;
        public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
            => TimeSpan.FromTicks(endingTimestamp - startingTimestamp);
    }
}
