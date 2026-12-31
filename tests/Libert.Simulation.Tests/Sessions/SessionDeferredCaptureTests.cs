using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Simulation.Entities;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;

namespace Libert.Simulation.Tests.Sessions;

/// <summary>Captures whose encoding runs off the session lock (SES-022).</summary>
public sealed class SessionDeferredCaptureTests
{
    [Fact]
    public async Task DeferredEncode_RunsOffTheLockWhileTheGameKeepsPlaying()
    {
        var system = new BlockingDeferredSystem();
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(system).IsSuccess);
        var writer = new FakeCaptureWriter();
        var coordinator = new SessionCoordinator(SessionId.New(), scheduler,
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(writer, automaticInterval: null));
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);

        var save = coordinator.SaveAsync().AsTask();
        Assert.True(await system.EncodeStarted.WaitAsync(SavingSession.Patience),
            "The background encode never started.");

        // The encode is blocked: the game must still be able to tick, which it
        // can only do if the encode does not hold the session lock.
        var play = Task.Run(() => coordinator.Update(TimeSpan.FromSeconds(2)));
        Assert.True((await play.WaitAsync(SavingSession.Patience)).IsSuccess,
            "The session lock was held by the background encode.");

        system.AllowEncode.Set();
        Assert.True((await save.WaitAsync(SavingSession.Patience)).IsSuccess);

        Assert.True(system.ExecutedAtEncode > system.ExecutedAtCapture,
            "At least one tick must have run between the capture and its encoding.");
        Assert.Single(writer.Received);
        Assert.Equal(SessionState.Running, coordinator.State);
    }

    [Fact]
    public async Task SaveWithAComponentThatHasNoCodec_IsRefusedAndChangesNothing()
    {
        var store = new EntityStore();
        var entitySystem = new EntityStoreSystem(store, new ComponentCodecRegistry());
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(entitySystem).IsSuccess);
        var writer = new FakeCaptureWriter();
        var coordinator = new SessionCoordinator(SessionId.New(), scheduler,
            saveOptions: new SessionSaveOptions(writer, automaticInterval: null));
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);
        var id = store.Create().Value;
        Assert.True(store.Add(id, new OrphanComponent(1)).IsSuccess);

        var save = await coordinator.SaveAsync();

        // The refusal surfaces where every other capture problem does, even
        // though it now happens during the background encode.
        Assert.True(save.IsFailure);
        Assert.Equal("scheduler.capture_state_failed", save.Error?.Code);
        Assert.Empty(writer.Received);
        Assert.NotNull(coordinator.LastSave);
        Assert.False(coordinator.LastSave!.IsSuccess);
        Assert.Equal("scheduler.capture_state_failed", coordinator.LastSave.Failure?.Code);
        Assert.Equal(SessionState.Running, coordinator.State);
        Assert.Null(coordinator.FailureReason);
    }

    [Fact]
    public void MaterializeAll_RefusesMalformedPendingCollections()
    {
        var nullEntry = PendingSystemStateCapture.MaterializeAll(
            new PendingSystemStateCapture[] { null! });
        var defaultList = PendingSystemStateCapture.MaterializeAll(
            default(ImmutableArray<PendingSystemStateCapture>));

        Assert.True(nullEntry.IsFailure);
        Assert.Equal("scheduler.capture_state_invalid", nullEntry.Error?.Code);
        Assert.True(defaultList.IsFailure);
        Assert.Equal("scheduler.capture_state_invalid", defaultList.Error?.Code);
    }

    private sealed record OrphanComponent(int Value) : IEntityComponent;

    /// <summary>
    /// Deferred system whose encode blocks until the test releases it, so the
    /// test can prove the session keeps ticking meanwhile.
    /// </summary>
    private sealed class BlockingDeferredSystem
        : ISimulationSystem, IDeferredStatefulSimulationSystem
    {
        private int _executed;

        public SystemDescriptor Descriptor { get; } = new(
            ContentId.Parse("test.blocking"), contractVersion: 1,
            SimulationPhase.ScheduledSystems, SystemPriority.Normal, interval: default);

        public int ExecutedAtCapture { get; private set; }
        public int ExecutedAtEncode { get; private set; }
        public SemaphoreSlim EncodeStarted { get; } = new(0);
        public ManualResetEventSlim AllowEncode { get; } = new();

        public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(Result.Success());

        public SystemExecutionResult Execute(in SimulationStepContext context)
        {
            _executed++;
            return SystemExecutionResult.Completed();
        }

        public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(Result.Success());

        public object? CaptureRawState()
        {
            ExecutedAtCapture = _executed;
            return _executed;
        }

        public string EncodeState(object raw)
        {
            EncodeStarted.Release();
            Assert.True(AllowEncode.Wait(SavingSession.Patience),
                "The test never released the encode.");
            ExecutedAtEncode = _executed;
            return $"{{\"executed\":{raw}}}";
        }

        public string? CaptureState() => EncodeState(CaptureRawState()!);

        public Result RestoreState(string? state) => Result.Success();
    }
}
