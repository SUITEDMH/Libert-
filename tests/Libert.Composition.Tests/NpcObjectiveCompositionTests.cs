using System.Collections.Immutable;
using Libert.AI;
using Libert.Composition;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Simulation.Entities;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;
using Libert.World;

namespace Libert.Composition.Tests;

public sealed class NpcObjectiveCompositionTests
{
    private static readonly ContentId ObjectiveSystemId =
        ContentId.Parse("ai.npc_objectives");

    [Fact]
    public async Task ModernCaptureWithoutObjectiveSystem_RestoresWithoutRetrofittingIt()
    {
        var sourceWriter = new RecordingWriter();
        var (source, sourceStore) = BuildSource(sourceWriter);
        Assert.True((await source.InitializeAsync()).IsSuccess);
        var id = sourceStore.Create().Value;
        Assert.True(sourceStore.Set(id, new Needs(70, 100)).IsSuccess);
        Assert.True(sourceStore.Set(id, new Location(new WorldPosition(2, 3))).IsSuccess);
        Assert.True(source.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        Assert.True((await source.SaveAsync()).IsSuccess);
        // The coordinator marks fresh captures. Recreate an old payload explicitly
        // to test the provenance rule rather than relying on the writer default.
        var legacy = sourceWriter.Last! with { NpcSimulationVersion = null };
        Assert.Null(legacy.ContentVersions);
        Assert.Null(legacy.NpcSimulationVersion);
        Assert.DoesNotContain(legacy.Systems, entry => entry.SystemId == ObjectiveSystemId);

        var modern = legacy with
        {
            ContentVersions = ImmutableDictionary<ContentId, int>.Empty.Add(
                ContentId.Parse("test.content"), 1),
            NpcSimulationVersion = null
        };
        Assert.True(NpcObjectiveComposition.ShouldRegisterForCapture(null));
        Assert.True(NpcObjectiveComposition.ShouldRegisterForCapture(legacy));
        Assert.False(NpcObjectiveComposition.ShouldRegisterForCapture(modern));
        Assert.False(NpcObjectiveComposition.ShouldRegisterForCapture(
            modern with { NpcSimulationVersion = SessionCapture.CurrentNpcSimulationVersion }));
        var withObjectives = modern with
        {
            Systems = [.. modern.Systems,
                new SystemStateCapture(ObjectiveSystemId, 1, null, null, null)]
        };
        Assert.True(NpcObjectiveComposition.ShouldRegisterForCapture(withObjectives));

        var restoredStore = new EntityStore();
        var restoredScheduler = new SimulationScheduler();
        Assert.True(restoredScheduler.Register(
            new EntityStoreSystem(restoredStore, SessionCodecs.Build())).IsSuccess);
        var needs = new NeedsSystem(restoredStore);
        Assert.True(restoredScheduler.Register(needs).IsSuccess);
        if (NpcObjectiveComposition.ShouldRegisterForCapture(modern))
            Assert.True(restoredScheduler.Register(
                new NpcObjectiveSystem(restoredStore, needs)).IsSuccess);
        var restored = new SessionCoordinator(
            modern.SessionId, restoredScheduler, timeSource: new FrozenTimeSource());

        var opened = await restored.InitializeRestoredAsync(modern);
        Assert.True(opened.IsSuccess, opened.Error?.Message);
        Assert.True(restoredStore.Get<NpcObjectiveRuntimeState>(id).IsFailure);

        var nextCapture = restored.CaptureNow();
        Assert.True(nextCapture.IsSuccess, nextCapture.Error?.Message);
        Assert.DoesNotContain(nextCapture.Value.Systems,
            entry => entry.SystemId == ObjectiveSystemId);

        Assert.True((await restored.StopAsync()).IsSuccess);
        Assert.True((await source.StopAsync()).IsSuccess);
    }

    private static (SessionCoordinator Session, EntityStore Store) BuildSource(
        RecordingWriter writer)
    {
        var store = new EntityStore();
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(
            new EntityStoreSystem(store, SessionCodecs.Build())).IsSuccess);
        Assert.True(scheduler.Register(new NeedsSystem(store)).IsSuccess);
        var session = new SessionCoordinator(
            SessionId.New(), scheduler, timeSource: new FrozenTimeSource(),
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
