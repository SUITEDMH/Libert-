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

namespace Libert.AI.Tests;

public sealed class SessionNpcObjectiveRestoreTests
{
    [Fact]
    public async Task SaveAndRestore_KeepsObjectiveTimeAndResumesWithoutDivergence()
    {
        var writer = new RecordingWriter();
        var (source, sourceStore) = BuildSession(writer);
        Assert.True((await source.InitializeAsync()).IsSuccess);
        var id = sourceStore.Create().Value;
        Assert.True(sourceStore.Set(id, new Needs(70, 100)).IsSuccess);
        Assert.True(sourceStore.Set(id, new Location(new WorldPosition(2, 3))).IsSuccess);
        Assert.True(sourceStore.Set(id,
            NpcObjectiveRuntimeState.Create(NpcSimulationLevel.Detailed)).IsSuccess);

        Assert.True(source.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        var savedNeeds = sourceStore.Get<Needs>(id).Value;
        var savedRuntime = sourceStore.Get<NpcObjectiveRuntimeState>(id).Value;
        Assert.NotNull(savedRuntime.Objective);
        Assert.True((await source.SaveAsync()).IsSuccess);
        var capture = writer.Last;
        Assert.NotNull(capture);
        Assert.Contains(capture!.Systems, entry =>
            entry.SystemId == ContentId.Parse("ai.npc_objectives")
            && entry.State is null);
        var entityState = capture.Systems.Single(entry =>
            entry.SystemId == ContentId.Parse("simulation.entities")).State;
        Assert.Contains("ai.npc_objective_runtime", entityState);

        // Keep the source alive and advance it by the same duration that the
        // restored session will receive. Both must land on the same state.
        Assert.True(source.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        var expectedNeeds = sourceStore.Get<Needs>(id).Value;
        var expectedRuntime = sourceStore.Get<NpcObjectiveRuntimeState>(id).Value;

        var (restored, restoredStore) = BuildSession(
            new RecordingWriter(), capture.SessionId);
        var initialized = await restored.InitializeRestoredAsync(capture);
        Assert.True(initialized.IsSuccess, initialized.Error?.Message);
        Assert.Equal(savedNeeds, restoredStore.Get<Needs>(id).Value);
        Assert.Equal(savedRuntime,
            restoredStore.Get<NpcObjectiveRuntimeState>(id).Value);

        Assert.True(restored.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        Assert.Equal(expectedNeeds, restoredStore.Get<Needs>(id).Value);
        Assert.Equal(expectedRuntime,
            restoredStore.Get<NpcObjectiveRuntimeState>(id).Value);

        Assert.True((await source.StopAsync()).IsSuccess);
        Assert.True((await restored.StopAsync()).IsSuccess);
    }

    [Fact]
    public async Task LegacyCaptureWithoutObjectiveSystem_ResumesWithoutRetrofittingObjectives()
    {
        var sourceWriter = new RecordingWriter();
        var (source, sourceStore) = BuildSession(
            sourceWriter, includeObjectives: false);
        Assert.True((await source.InitializeAsync()).IsSuccess);
        var id = sourceStore.Create().Value;
        Assert.True(sourceStore.Set(id, new Needs(70, 100)).IsSuccess);
        Assert.True(sourceStore.Set(id, new Location(new WorldPosition(2, 3))).IsSuccess);
        Assert.True(source.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        Assert.True((await source.SaveAsync()).IsSuccess);
        var legacy = sourceWriter.Last! with { NpcSimulationVersion = null };
        Assert.DoesNotContain(legacy.Systems, entry =>
            entry.SystemId == ContentId.Parse("ai.npc_objectives"));
        Assert.True((await source.StopAsync()).IsSuccess);

        var restoredWriter = new RecordingWriter();
        var (restored, restoredStore) = BuildSession(
            restoredWriter, legacy.SessionId, includeObjectives: true);
        var initialized = await restored.InitializeRestoredAsync(legacy);
        Assert.True(initialized.IsSuccess, initialized.Error?.Message);
        Assert.True(restoredStore.Get<NpcObjectiveRuntimeState>(id).IsFailure);

        Assert.True((await restored.SaveAsync()).IsSuccess);
        Assert.Contains(restoredWriter.Last!.Systems, entry =>
            entry.SystemId == ContentId.Parse("ai.npc_objectives"));
        Assert.True((await restored.StopAsync()).IsSuccess);
    }

    [Fact]
    public async Task FractionalRestore_KeepsTheExactRemainderAndCompletionTick()
    {
        var step = new SimulationDuration(166_667);
        var writer = new RecordingWriter();
        var (source, sourceStore) = BuildSession(
            writer, registerNeeds: false, step: step);
        Assert.True((await source.InitializeAsync()).IsSuccess);
        var id = sourceStore.Create().Value;
        Assert.True(sourceStore.Set(id, new Needs(70, 30)).IsSuccess);
        Assert.True(sourceStore.Set(id, new Location(new WorldPosition(0, 0))).IsSuccess);
        Assert.True(sourceStore.Set(id,
            NpcObjectiveRuntimeState.Create(NpcSimulationLevel.Detailed)).IsSuccess);

        for (var tick = 0; tick < 7; tick++)
            Assert.True(source.Update(TimeSpan.FromTicks(166_667)).IsSuccess);
        var savedRuntime = sourceStore.Get<NpcObjectiveRuntimeState>(id).Value;
        Assert.Equal(140, savedRuntime.EngineRemainder);
        Assert.True((await source.SaveAsync()).IsSuccess);
        var capture = writer.Last!;

        var (restored, restoredStore) = BuildSession(
            new RecordingWriter(), capture.SessionId,
            registerNeeds: false, step: step);
        var initialized = await restored.InitializeRestoredAsync(capture);
        Assert.True(initialized.IsSuccess, initialized.Error?.Message);
        Assert.Equal(savedRuntime,
            restoredStore.Get<NpcObjectiveRuntimeState>(id).Value);

        for (var tick = 0; tick < 53; tick++)
        {
            Assert.True(source.Update(TimeSpan.FromTicks(166_667)).IsSuccess);
            Assert.True(restored.Update(TimeSpan.FromTicks(166_667)).IsSuccess);
        }

        Assert.Equal(new Needs(70, 80), sourceStore.Get<Needs>(id).Value);
        Assert.Equal(sourceStore.Get<Needs>(id).Value,
            restoredStore.Get<Needs>(id).Value);
        Assert.Equal(sourceStore.Get<NpcObjectiveRuntimeState>(id).Value,
            restoredStore.Get<NpcObjectiveRuntimeState>(id).Value);
        Assert.True((await source.StopAsync()).IsSuccess);
        Assert.True((await restored.StopAsync()).IsSuccess);
    }

    private static (SessionCoordinator Session, EntityStore Store) BuildSession(
        RecordingWriter writer, SessionId? sessionId = null,
        bool includeObjectives = true, bool registerNeeds = true,
        SimulationDuration? step = null)
    {
        var store = new EntityStore();
        var codecs = new ComponentCodecRegistry();
        Assert.True(codecs.Register(new NeedsCodec()).IsSuccess);
        Assert.True(codecs.Register(new LocationCodec()).IsSuccess);
        Assert.True(codecs.Register(new NpcObjectiveRuntimeStateCodec()).IsSuccess);

        var needs = new NeedsSystem(store);
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(new EntityStoreSystem(store, codecs)).IsSuccess);
        if (registerNeeds)
            Assert.True(scheduler.Register(needs).IsSuccess);
        if (includeObjectives)
            Assert.True(scheduler.Register(new NpcObjectiveSystem(store, needs)).IsSuccess);
        var session = new SessionCoordinator(
            sessionId ?? SessionId.New(), scheduler,
            clock: new SimulationClock(step),
            timeSource: new FrozenTimeSource(),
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
