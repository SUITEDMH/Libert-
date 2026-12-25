using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Systems;

namespace Libert.Robustness.Tests;

/// <summary>
/// Third robustness wave, capture angle: saving is the only place where every
/// module agrees on a shape. These tests pin the two directions of that
/// agreement, the refusals that keep a save from being written half blind,
/// and the promise that a restored system keeps its pace instead of being
/// handed the whole pending time at once.
/// </summary>
public sealed class SchedulerRestoreContractTests
{
    private static readonly SimulationDuration Step =
        new(TimeSpan.TicksPerSecond);

    private static SimulationStepContext Context(long tick)
        => new(SessionId.New(), tick,
            new SimulationInstant(tick * Step.Ticks), Step);

    private static async Task<SimulationScheduler> StartedAsync(
        params ISimulationSystem[] systems)
    {
        var scheduler = new SimulationScheduler();
        foreach (var system in systems)
            Assert.True(scheduler.Register(system).IsSuccess,
                $"registration refusée : {system.Descriptor.Id}");

        var result = await scheduler.InitializeAsync();
        Assert.True(result.IsSuccess, $"initialisation refusée : {result.Error?.Code}");
        return scheduler;
    }

    [Fact]
    public async Task ARestoredSystem_KeepsItsPaceAndItsAccumulatedTime()
    {
        // Saved after one run of a system due every three ticks. Restored one
        // tick later, the system must not fire early, and when it finally
        // fires it must receive the three ticks of work it was owed, not one.
        var sourceProbe = new StatefulProbe("test.paced",
            interval: new SimulationDuration(3 * Step.Ticks));
        var source = await StartedAsync(sourceProbe);
        source.Execute(Context(0));

        var captured = source.CaptureSystemStates();
        Assert.True(captured.IsSuccess, $"{captured.Error?.Code}");
        var entry = Assert.Single(captured.Value);
        Assert.Equal(new SimulationInstant(3 * Step.Ticks), entry.NextDue!.Value);
        Assert.Equal(new SimulationInstant(Step.Ticks), entry.HandledUntil!.Value);

        var targetProbe = new StatefulProbe("test.paced",
            interval: new SimulationDuration(3 * Step.Ticks));
        var target = await StartedAsync(targetProbe);

        var restore = target.RestoreSystemStates(
            captured.Value, new SimulationInstant(Step.Ticks));
        Assert.True(restore.IsSuccess, $"{restore.Error?.Code}");

        target.Execute(Context(1));
        Assert.Empty(targetProbe.Contexts);

        target.Execute(Context(3));
        var run = Assert.Single(targetProbe.Contexts);
        Assert.Equal(3 * Step.Ticks, run.Delta.Ticks);
    }

    [Fact]
    public async Task RestoringTwice_IsRefused()
    {
        // One capture, one restore: a second application would resurrect a
        // state that the first tick already moved on from.
        var probe = new StatefulProbe("test.stateful");
        var source = await StartedAsync(new StatefulProbe("test.stateful"));
        var captured = source.CaptureSystemStates();
        Assert.True(captured.IsSuccess, $"{captured.Error?.Code}");

        var target = await StartedAsync(probe);
        Assert.True(target.RestoreSystemStates(captured.Value, SimulationInstant.Zero).IsSuccess);

        var second = target.RestoreSystemStates(captured.Value, SimulationInstant.Zero);

        Assert.True(second.IsFailure);
        Assert.Equal("scheduler.already_restored", second.Error!.Code);
    }

    [Fact]
    public async Task ACaptureHoldingTheSameSystemTwice_IsRefused()
    {
        var source = await StartedAsync(new StatefulProbe("test.stateful"));
        var captured = source.CaptureSystemStates();
        Assert.True(captured.IsSuccess, $"{captured.Error?.Code}");
        var entry = Assert.Single(captured.Value);

        var target = await StartedAsync(new StatefulProbe("test.stateful"));
        var duplicate = target.RestoreSystemStates(
            new[] { entry, entry }, SimulationInstant.Zero);

        Assert.True(duplicate.IsFailure);
        Assert.Equal("scheduler.restore_duplicate_system", duplicate.Error!.Code);
    }

    [Fact]
    public async Task ACaptureFromAnotherComposition_IsRefused_AndLeavesTheRestoreAvailable()
    {
        // A save written by a session that ran one more module must be
        // refused, and that refusal must not consume the single restore the
        // scheduler accepts.
        var source = await StartedAsync(new StatefulProbe("test.stateful"));
        var captured = source.CaptureSystemStates();
        Assert.True(captured.IsSuccess, $"{captured.Error?.Code}");
        var entry = Assert.Single(captured.Value);

        var target = await StartedAsync(new StatefulProbe("test.stateful"));

        var unknown = target.RestoreSystemStates(
            new[] { entry with { SystemId = ContentId.Parse("test.ghost") } },
            SimulationInstant.Zero);
        Assert.True(unknown.IsFailure);
        Assert.Equal("scheduler.restore_unknown_system", unknown.Error!.Code);

        var valid = target.RestoreSystemStates(captured.Value, SimulationInstant.Zero);
        Assert.True(valid.IsSuccess,
            $"le refus d'un système inconnu ne doit pas consommer le seul restore : {valid.Error?.Code}");
    }

    [Fact]
    public async Task ACaptureMissingARegisteredSystem_IsRefused()
    {
        // The reverse direction: a system that is composed now but absent
        // from the save would silently start from its initial state.
        var source = await StartedAsync(
            new StatefulProbe("test.first"), new StatefulProbe("test.second"));
        var captured = source.CaptureSystemStates();
        Assert.True(captured.IsSuccess, $"{captured.Error?.Code}");
        Assert.Equal(2, captured.Value.Length);

        var target = await StartedAsync(
            new StatefulProbe("test.first"), new StatefulProbe("test.second"));

        var refused = target.RestoreSystemStates(
            new[] { captured.Value[0] }, SimulationInstant.Zero);

        Assert.True(refused.IsFailure);
        Assert.Equal("scheduler.restore_missing_system", refused.Error!.Code);
    }

    [Fact]
    public async Task ACaptureSavedWithAnotherContractVersion_IsRefused()
    {
        // The contract version is the system's own way of saying that the
        // shape of its state changed: reading it anyway would be guessing.
        var source = await StartedAsync(new StatefulProbe("test.stateful"));
        var captured = source.CaptureSystemStates();
        Assert.True(captured.IsSuccess, $"{captured.Error?.Code}");
        var entry = Assert.Single(captured.Value);

        var target = await StartedAsync(new StatefulProbe("test.stateful", contractVersion: 2));

        var refused = target.RestoreSystemStates(
            new[] { entry }, SimulationInstant.Zero);

        Assert.True(refused.IsFailure);
        Assert.Equal("scheduler.restore_version_mismatch", refused.Error!.Code);
    }

    [Fact]
    public async Task AStateGivenToAStatelessSystem_IsRefused()
    {
        // Handing a state to a system that cannot receive one would make the
        // save look restored while nothing was applied.
        var source = await StartedAsync(new PlainProbe("test.plain"));
        var captured = source.CaptureSystemStates();
        Assert.True(captured.IsSuccess, $"{captured.Error?.Code}");
        var entry = Assert.Single(captured.Value);
        Assert.Null(entry.State);

        var target = await StartedAsync(new PlainProbe("test.plain"));

        var refused = target.RestoreSystemStates(
            new[] { entry with { State = "{\"counter\":1}" } }, SimulationInstant.Zero);

        Assert.True(refused.IsFailure);
        Assert.Equal("scheduler.restore_state_unsupported", refused.Error!.Code);
    }

    [Fact]
    public async Task ANegativeTickEnd_IsRefused()
    {
        // Time cannot be restored backwards: the tick that follows a restore
        // must start at or after the end of the last saved one.
        var source = await StartedAsync(new StatefulProbe("test.stateful"));
        var captured = source.CaptureSystemStates();
        Assert.True(captured.IsSuccess, $"{captured.Error?.Code}");

        var target = await StartedAsync(new StatefulProbe("test.stateful"));

        var refused = target.RestoreSystemStates(
            captured.Value, new SimulationInstant(-1));

        Assert.True(refused.IsFailure);
        Assert.Equal("scheduler.restore_invalid_capture", refused.Error!.Code);
    }

    [Fact]
    public async Task ASystemThrowingWhileCapturing_RefusesTheSave_WithoutThrowing()
    {
        // A module that forgot its codec throws while encoding. The save must
        // be refused as a whole, with a code, instead of escaping the capture
        // and leaving the host with an unhandled exception.
        var throwing = new StatefulProbe("test.throwing",
            capture: () => throw new InvalidOperationException("aucun codec enregistré"));
        var source = await StartedAsync(throwing);

        var captured = source.CaptureSystemStates();

        Assert.True(captured.IsFailure);
        Assert.Equal("scheduler.capture_state_failed", captured.Error!.Code);
    }

    [Fact]
    public async Task AStatefulSystemCapturingABlankState_RefusesTheSave()
    {
        // An empty string is not "nothing to keep": keeping it would produce
        // a save that fails only at restore time, in the hands of the player.
        var blank = new StatefulProbe("test.blank", capture: () => string.Empty);
        var source = await StartedAsync(blank);

        var captured = source.CaptureSystemStates();

        Assert.True(captured.IsFailure);
        Assert.Equal("scheduler.capture_state_invalid", captured.Error!.Code);
    }

    [Fact]
    public async Task AFaultedSystemIsNotSavedAsFaulted_SoARestoreBringsItBack()
    {
        // Observed behaviour, pinned so that changing it is a decision and
        // not an accident: the capture keeps what a system holds, not the
        // life it had. A system that was dead before the save is saved, and
        // comes back alive if its initialization succeeds on the next run.
        // The player sees a system recover, and SystemFailures is empty again.
        var flaky = new FlakyProbe("test.flaky") { RefuseInitialization = true };
        var saved = await StartedAsync(flaky);
        Assert.Equal(SystemLifecycleState.Faulted, saved.States[flaky.Descriptor.Id]);

        var captured = saved.CaptureSystemStates();
        Assert.True(captured.IsSuccess, $"{captured.Error?.Code}");
        Assert.Single(captured.Value);

        var restoredProbe = new FlakyProbe("test.flaky");
        var restored = await StartedAsync(restoredProbe);
        var applied = restored.RestoreSystemStates(captured.Value, SimulationInstant.Zero);
        Assert.True(applied.IsSuccess, $"{applied.Error?.Code}");

        Assert.Equal(SystemLifecycleState.Active, restored.States[restoredProbe.Descriptor.Id]);
        Assert.Empty(restored.Failures);

        restored.Execute(Context(0));
        Assert.Single(restoredProbe.Contexts);
    }

    /// <summary>Probe that keeps a state, with hooks to break the capture.</summary>
    private sealed class StatefulProbe : ISimulationSystem, IStatefulSimulationSystem
    {
        private readonly Func<string?>? _capture;

        public StatefulProbe(
            string id,
            int contractVersion = 1,
            SimulationDuration interval = default,
            Func<string?>? capture = null)
        {
            Descriptor = new SystemDescriptor(
                ContentId.Parse(id), contractVersion,
                SimulationPhase.ScheduledSystems, SystemPriority.Normal, interval);
            _capture = capture;
        }

        public SystemDescriptor Descriptor { get; }

        public List<SimulationStepContext> Contexts { get; } = [];

        public string? RestoredState { get; private set; }

        public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(Result.Success());

        public SystemExecutionResult Execute(in SimulationStepContext context)
        {
            Contexts.Add(context);
            return SystemExecutionResult.Completed();
        }

        public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(Result.Success());

        public string? CaptureState()
            => _capture is null ? "{\"counter\":0}" : _capture();

        public Result RestoreState(string? state)
        {
            RestoredState = state;
            return Result.Success();
        }
    }

    /// <summary>Probe that keeps nothing: its captured state must be null.</summary>
    private sealed class PlainProbe(string id) : ISimulationSystem
    {
        public SystemDescriptor Descriptor { get; } = new(
            ContentId.Parse(id), 1, SimulationPhase.ScheduledSystems,
            SystemPriority.Normal, SimulationDuration.Zero);

        public List<SimulationStepContext> Contexts { get; } = [];

        public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(Result.Success());

        public SystemExecutionResult Execute(in SimulationStepContext context)
        {
            Contexts.Add(context);
            return SystemExecutionResult.Completed();
        }

        public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(Result.Success());
    }

    /// <summary>
    /// Probe whose initialization can be made to fail, to stand for a module
    /// that depends on something outside the session (a file, a device).
    /// </summary>
    private sealed class FlakyProbe(string id) : ISimulationSystem
    {
        public bool RefuseInitialization { get; set; }

        public SystemDescriptor Descriptor { get; } = new(
            ContentId.Parse(id), 1, SimulationPhase.ScheduledSystems,
            SystemPriority.Normal, SimulationDuration.Zero);

        public List<SimulationStepContext> Contexts { get; } = [];

        public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(RefuseInitialization
                ? Result.Failure(new Error("test.refused",
                    "démarrage refusé", ErrorSeverity.Error))
                : Result.Success());

        public SystemExecutionResult Execute(in SimulationStepContext context)
        {
            Contexts.Add(context);
            return SystemExecutionResult.Completed();
        }

        public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(Result.Success());
    }
}
