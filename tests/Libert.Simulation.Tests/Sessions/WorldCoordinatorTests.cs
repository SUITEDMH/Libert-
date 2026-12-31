using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Tests.Scheduling;
using Libert.Simulation.Time;

namespace Libert.Simulation.Tests.Sessions;

public sealed class WorldCoordinatorTests
{
    [Fact]
    public async Task RegisterAsync_PreparesAFreshWorldInStandby()
    {
        var coordinator = new WorldCoordinator();
        var (session, system, _) = NewWorld();

        Assert.Equal(SessionState.Created, session.State);
        Assert.True((await coordinator.RegisterAsync(session)).IsSuccess);

        Assert.Equal(SessionState.Paused, session.State);
        Assert.Equal(1, system.InitializeCount);
        Assert.Empty(system.Contexts);
        Assert.Null(coordinator.ActiveWorldId);
        Assert.Equal(session.Id, Assert.Single(coordinator.WorldIds));
    }

    [Fact]
    public async Task Update_AdvancesOnlyTheActiveWorldAndSwitchKeepsStandbyTime()
    {
        var coordinator = new WorldCoordinator();
        var (first, firstSystem, _) = NewWorld();
        var (second, secondSystem, _) = NewWorld();
        Assert.True((await coordinator.RegisterAsync(first)).IsSuccess);
        Assert.True((await coordinator.RegisterAsync(second)).IsSuccess);
        Assert.True((await coordinator.ActivateAsync(first.Id)).IsSuccess);

        var update = coordinator.Update(TimeSpan.FromSeconds(2));

        Assert.True(update.IsSuccess, update.Error?.Message);
        Assert.Equal(2, firstSystem.Contexts.Count);
        Assert.Empty(secondSystem.Contexts);
        Assert.Equal(SessionState.Running, first.State);
        Assert.Equal(SessionState.Paused, second.State);
        var firstInstant = first.Clock.CurrentInstant;
        var firstPending = first.Clock.PendingDuration;

        Assert.True((await coordinator.ActivateAsync(second.Id)).IsSuccess);
        Assert.Equal(SessionState.Paused, first.State);
        Assert.Equal(SessionState.Running, second.State);
        Assert.True(coordinator.Update(TimeSpan.FromSeconds(1)).IsSuccess);

        Assert.Equal(2, firstSystem.Contexts.Count);
        Assert.Equal(firstInstant, first.Clock.CurrentInstant);
        Assert.Equal(firstPending, first.Clock.PendingDuration);
        Assert.Single(secondSystem.Contexts);
        Assert.Equal(1, firstSystem.InitializeCount);
        Assert.Equal(1, secondSystem.InitializeCount);
    }

    [Fact]
    public async Task SaveAsync_WritesOnlyTheRequestedWorldThroughItsOwnWriter()
    {
        var coordinator = new WorldCoordinator();
        var (first, _, firstWriter) = NewWorld();
        var (second, _, secondWriter) = NewWorld();
        Assert.True((await coordinator.RegisterAsync(first)).IsSuccess);
        Assert.True((await coordinator.RegisterAsync(second)).IsSuccess);
        Assert.True((await coordinator.ActivateAsync(first.Id)).IsSuccess);

        var standbySave = await coordinator.SaveAsync(second.Id);

        Assert.True(standbySave.IsSuccess, standbySave.Error?.Message);
        var standbyCapture = Assert.Single(secondWriter.Received);
        Assert.Equal(second.Id, standbyCapture.SessionId);
        Assert.Empty(firstWriter.Received);
        Assert.Equal(SessionState.Running, first.State);
        Assert.Equal(SessionState.Paused, second.State);

        var activeSave = await coordinator.SaveActiveAsync();

        Assert.True(activeSave.IsSuccess, activeSave.Error?.Message);
        Assert.Equal(first.Id, Assert.Single(firstWriter.Received).SessionId);
        Assert.Single(secondWriter.Received);
    }

    [Fact]
    public async Task AFailedStandbySave_DoesNotChangeTheActiveWorldOrPauseIt()
    {
        var coordinator = new WorldCoordinator();
        var (first, _, _) = NewWorld();
        var (second, _, secondWriter) = NewWorld();
        secondWriter.OnWrite = _ => ValueTask.FromResult(Result.Failure(
            new Error("test.disk_full", "Disk full.", ErrorSeverity.Error)));
        Assert.True((await coordinator.RegisterAsync(first)).IsSuccess);
        Assert.True((await coordinator.RegisterAsync(second)).IsSuccess);
        Assert.True((await coordinator.ActivateAsync(first.Id)).IsSuccess);

        var saved = await coordinator.SaveAsync(second.Id);

        Assert.True(saved.IsFailure);
        Assert.Equal("test.disk_full", saved.Error?.Code);
        Assert.Equal(first.Id, coordinator.ActiveWorldId);
        Assert.Equal(SessionState.Running, first.State);
        Assert.Equal(SessionState.Paused, second.State);
    }

    [Fact]
    public async Task ActivateAsync_RefusesUnknownWorldWithoutPausingCurrent()
    {
        var coordinator = new WorldCoordinator();
        var (first, _, _) = NewWorld();
        Assert.True((await coordinator.RegisterAsync(first)).IsSuccess);
        Assert.True((await coordinator.ActivateAsync(first.Id)).IsSuccess);

        var unknown = await coordinator.ActivateAsync(SessionId.New());

        Assert.True(unknown.IsFailure);
        Assert.Equal("world.unknown", unknown.Error?.Code);
        Assert.Equal(first.Id, coordinator.ActiveWorldId);
        Assert.Equal(SessionState.Running, first.State);
    }

    [Fact]
    public async Task RegisteredWorld_RefusesDirectResumeAndUpdate()
    {
        var coordinator = new WorldCoordinator();
        var (first, _, _) = NewWorld();
        var (second, secondSystem, _) = NewWorld();
        Assert.True((await coordinator.RegisterAsync(first)).IsSuccess);
        Assert.True((await coordinator.RegisterAsync(second)).IsSuccess);
        Assert.True((await coordinator.ActivateAsync(first.Id)).IsSuccess);

        var resumed = await second.ResumeAsync();
        var updated = second.Update(TimeSpan.FromSeconds(1));

        Assert.True(resumed.IsFailure);
        Assert.Equal("session.coordinator_owned", resumed.Error?.Code);
        Assert.True(updated.IsFailure);
        Assert.Equal("session.coordinator_owned", updated.Error?.Code);
        Assert.Equal(SessionState.Paused, second.State);
        Assert.Empty(secondSystem.Contexts);
        Assert.Equal(SessionState.Running, first.State);
    }

    [Fact]
    public async Task RegisteredWorld_RoutesSpeedChangesThroughCoordinator()
    {
        var coordinator = new WorldCoordinator();
        var (first, _, _) = NewWorld();
        var (second, _, _) = NewWorld();
        Assert.True((await coordinator.RegisterAsync(first)).IsSuccess);
        Assert.True((await coordinator.RegisterAsync(second)).IsSuccess);
        Assert.True((await coordinator.ActivateAsync(first.Id)).IsSuccess);

        var direct = first.SetSpeed(SimulationSpeed.Fast);

        Assert.True(direct.IsFailure);
        Assert.Equal("session.coordinator_owned", direct.Error?.Code);
        Assert.Equal(SimulationSpeed.Normal, first.Clock.Speed);
        Assert.Empty(first.SpeedChangeTrace);

        var routed = coordinator.SetSpeed(first.Id, SimulationSpeed.Fast);

        Assert.True(routed.IsSuccess, routed.Error?.Message);
        Assert.Equal(SimulationSpeed.Fast, first.Clock.Speed);
        var change = Assert.Single(first.SpeedChangeTrace);
        Assert.Equal(SimulationSpeed.Normal, change.Previous);
        Assert.Equal(SimulationSpeed.Fast, change.Current);

        var standbyDirect = second.SetSpeed(SimulationSpeed.Fast);
        Assert.True(standbyDirect.IsFailure);
        Assert.Equal("session.coordinator_owned", standbyDirect.Error?.Code);
        Assert.Equal(SimulationSpeed.Normal, second.Clock.Speed);

        var active = coordinator.SetActiveSpeed(SimulationSpeed.Quarter);
        Assert.True(active.IsSuccess, active.Error?.Message);
        Assert.Equal(SimulationSpeed.Quarter, first.Clock.Speed);
        Assert.Equal(SimulationSpeed.Normal, second.Clock.Speed);
        Assert.Equal(2, first.SpeedChangeTrace.Count);
        Assert.Empty(second.SpeedChangeTrace);
    }

    [Fact]
    public async Task RegisteredWorld_DirectPauseRemainsSafeAndCoordinatorCanSwitch()
    {
        var coordinator = new WorldCoordinator();
        var (first, _, _) = NewWorld();
        var (second, _, _) = NewWorld();
        Assert.True((await coordinator.RegisterAsync(first)).IsSuccess);
        Assert.True((await coordinator.RegisterAsync(second)).IsSuccess);
        Assert.True((await coordinator.ActivateAsync(first.Id)).IsSuccess);

        var paused = await first.PauseAsync();

        Assert.True(paused.IsSuccess, paused.Error?.Message);
        Assert.Equal(SessionState.Paused, first.State);
        Assert.Equal(first.Id, coordinator.ActiveWorldId);
        Assert.True((await coordinator.ActivateAsync(second.Id)).IsSuccess);
        Assert.Equal(SessionState.Paused, first.State);
        Assert.Equal(SessionState.Running, second.State);
        Assert.Equal(second.Id, coordinator.ActiveWorldId);
    }

    [Fact]
    public async Task RegisteredWorld_CannotBeRegisteredInTwoCoordinators()
    {
        var firstCoordinator = new WorldCoordinator();
        var secondCoordinator = new WorldCoordinator();
        var (session, _, _) = NewWorld();
        Assert.True((await firstCoordinator.RegisterAsync(session)).IsSuccess);

        var duplicate = await secondCoordinator.RegisterAsync(session);

        Assert.True(duplicate.IsFailure);
        Assert.Equal("world.already_registered", duplicate.Error?.Code);
        Assert.Equal(session.Id, Assert.Single(firstCoordinator.WorldIds));
        Assert.Empty(secondCoordinator.WorldIds);
        Assert.True((await firstCoordinator.StopAsync(session.Id)).IsSuccess);
    }

    [Fact]
    public async Task RegisteredWorld_RefusesDirectStop()
    {
        var coordinator = new WorldCoordinator();
        var (session, _, writer) = NewWorld();
        Assert.True((await coordinator.RegisterAsync(session)).IsSuccess);
        Assert.True((await coordinator.ActivateAsync(session.Id)).IsSuccess);

        var stopped = await session.StopAsync();
        var savedAndStopped = await session.SaveAndStopAsync();

        Assert.True(stopped.IsFailure);
        Assert.Equal("session.coordinator_owned", stopped.Error?.Code);
        Assert.True(savedAndStopped.IsFailure);
        Assert.Equal("session.coordinator_owned", savedAndStopped.Error?.Code);
        Assert.Empty(writer.Received);
        Assert.Equal(SessionState.Running, session.State);
        Assert.Equal(session.Id, coordinator.ActiveWorldId);
        Assert.True((await coordinator.StopAsync(session.Id)).IsSuccess);
    }

    [Fact]
    public async Task RegisterAsync_RefusesDuplicatesAndRunningWorlds()
    {
        var coordinator = new WorldCoordinator();
        var (first, _, _) = NewWorld();
        var (running, _, _) = NewWorld();
        Assert.True((await coordinator.RegisterAsync(first)).IsSuccess);
        Assert.True((await running.InitializeAsync()).IsSuccess);

        var duplicate = await coordinator.RegisterAsync(first);
        var runningResult = await coordinator.RegisterAsync(running);

        Assert.True(duplicate.IsFailure);
        Assert.Equal("world.duplicate", duplicate.Error?.Code);
        Assert.True(runningResult.IsFailure);
        Assert.Equal("world.standby_running", runningResult.Error?.Code);
        Assert.Equal(first.Id, Assert.Single(coordinator.WorldIds));
        Assert.True((await running.StopAsync()).IsSuccess);
    }

    [Fact]
    public async Task RegisterAsync_RestoresACaptureButLeavesTheWorldPaused()
    {
        var sourceWriter = new FakeCaptureWriter();
        var (source, _, _) = NewWorld(writer: sourceWriter);
        Assert.True((await source.InitializeAsync()).IsSuccess);
        Assert.True(source.Update(TimeSpan.FromSeconds(2)).IsSuccess);
        Assert.True((await source.SaveAsync()).IsSuccess);
        var capture = Assert.Single(sourceWriter.Received);
        Assert.True((await source.StopAsync()).IsSuccess);

        var coordinator = new WorldCoordinator();
        var (restored, restoredSystem, _) = NewWorld(capture.SessionId);
        Assert.True((await coordinator.RegisterAsync(restored, capture)).IsSuccess);

        Assert.Equal(SessionState.Paused, restored.State);
        Assert.Equal(capture.Instant, restored.Clock.CurrentInstant);
        Assert.Equal(capture.LastCompletedTickIndex, restored.LastCompletedTickIndex);
        Assert.Empty(restoredSystem.Contexts);
        Assert.Null(coordinator.ActiveWorldId);

        Assert.True((await coordinator.ActivateAsync(restored.Id)).IsSuccess);
        Assert.True(coordinator.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        Assert.Single(restoredSystem.Contexts);
    }

    [Fact]
    public async Task StopAsync_UnregistersWithoutAnImplicitSave()
    {
        var coordinator = new WorldCoordinator();
        var (session, _, writer) = NewWorld();
        Assert.True((await coordinator.RegisterAsync(session)).IsSuccess);
        Assert.True((await coordinator.ActivateAsync(session.Id)).IsSuccess);

        var stopped = await coordinator.StopAsync(session.Id);

        Assert.True(stopped.IsSuccess, stopped.Error?.Message);
        Assert.Equal(SessionState.Stopped, session.State);
        Assert.Empty(writer.Received);
        Assert.Null(coordinator.ActiveWorldId);
        Assert.Empty(coordinator.WorldIds);
        var update = coordinator.Update(TimeSpan.FromSeconds(1));
        Assert.True(update.IsFailure);
        Assert.Equal("world.no_active", update.Error?.Code);
    }

    [Fact]
    public async Task RecursiveUpdateAndLifecycleRequest_AreRefusedWithoutDeadlock()
    {
        var coordinator = new WorldCoordinator();
        SessionCoordinator? other = null;
        Result<SimulationLoopUpdateResult>? nestedUpdate = null;
        Result? nestedActivation = null;
        var (session, _, _) = NewWorld(onExecute: _ =>
        {
            nestedUpdate = coordinator.Update(TimeSpan.Zero);
            if (other is not null)
                nestedActivation = coordinator.ActivateAsync(other.Id).AsTask().GetAwaiter().GetResult();
            return SystemExecutionResult.Completed();
        });
        (other, _, _) = NewWorld();
        Assert.True((await coordinator.RegisterAsync(session)).IsSuccess);
        Assert.True((await coordinator.RegisterAsync(other)).IsSuccess);
        Assert.True((await coordinator.ActivateAsync(session.Id)).IsSuccess);

        var outer = coordinator.Update(TimeSpan.FromSeconds(1));

        Assert.True(outer.IsSuccess, outer.Error?.Message);
        Assert.NotNull(nestedUpdate);
        Assert.True(nestedUpdate.Value.IsFailure);
        Assert.Equal("world.tick_in_progress", nestedUpdate.Value.Error?.Code);
        Assert.NotNull(nestedActivation);
        Assert.True(nestedActivation.Value.IsFailure);
        Assert.Equal("world.tick_in_progress", nestedActivation.Value.Error?.Code);
        Assert.Equal(session.Id, coordinator.ActiveWorldId);
    }

    private static (SessionCoordinator Session, FakeSystem System, FakeCaptureWriter Writer) NewWorld(
        SessionId? id = null,
        FakeCaptureWriter? writer = null,
        Func<SimulationStepContext, SystemExecutionResult>? onExecute = null)
    {
        var system = new FakeSystem("test.world", isCritical: true)
        {
            OnExecute = onExecute ?? (_ => SystemExecutionResult.Completed())
        };
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(system).IsSuccess);
        var captureWriter = writer ?? new FakeCaptureWriter();
        var session = new SessionCoordinator(
            id ?? SessionId.New(), scheduler, timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(captureWriter, automaticInterval: null));
        return (session, system, captureWriter);
    }

    private sealed class FrozenTimeSource : IMonotonicTimeSource
    {
        public long GetTimestamp() => 0;

        public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
            => TimeSpan.FromTicks(endingTimestamp - startingTimestamp);
    }
}
