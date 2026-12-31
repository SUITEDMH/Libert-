using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Simulation.Randomness;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;

namespace Libert.Simulation.Sessions;

// One tick: the only path that advances the world, and the only one that holds
// _sync for the whole length of the work.
public sealed partial class SessionCoordinator
{
    /// <summary>
    /// Feeds monotonic elapsed time to the session loop. The host must reset
    /// its elapsed-time baseline across pause/resume so paused wall time is excluded.
    /// Lifecycle changes and saves asked by other threads wait until this update has ended.
    /// An unexpected failure faults the session instead of reaching the host.
    /// </summary>
    public Result<SimulationLoopUpdateResult> Update(TimeSpan elapsed)
        => UpdateCore(elapsed, coordinator: null);

    internal Result<SimulationLoopUpdateResult> UpdateForCoordinator(
        WorldCoordinator coordinator, TimeSpan elapsed)
        => UpdateCore(elapsed, coordinator);

    private Result<SimulationLoopUpdateResult> UpdateCore(
        TimeSpan elapsed, WorldCoordinator? coordinator)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(elapsed, TimeSpan.Zero);
        if (IsCalledDuringTick)
            return Result<SimulationLoopUpdateResult>.Failure(TickInProgress());

        lock (_sync)
        {
            if (OwnershipError(coordinator) is { } ownershipError)
                return Result<SimulationLoopUpdateResult>.Failure(ownershipError);
            if (_state != SessionState.Running)
                return Result<SimulationLoopUpdateResult>.Failure(
                    new Error("session.not_running",
                        "A simulation loop update requires a running session.",
                        ErrorSeverity.Warning));

            Result<SimulationLoopUpdateResult> updateResult;
            try
            {
                updateResult = _loop.Update(elapsed, context =>
                {
                    var tickResult = ExecuteTickUnsafe(in context);
                    return tickResult.IsSuccess
                        ? Result.Success()
                        : Result.Failure(tickResult.Error
                            ?? new Error("session.tick_failed",
                                "The session tick did not complete successfully.",
                                ErrorSeverity.Critical));
                }, canContinue: () => _state == SessionState.Running,
                    onTickCompleted: StartSavesAfterTick);
            }
            catch (Exception exception)
            {
                updateResult = Result<SimulationLoopUpdateResult>.Failure(
                    Error.FromException("session.loop_exception",
                        "The simulation loop failed unexpectedly", ErrorSeverity.Critical, exception));
            }

            // A failed tick has already faulted the session with its own reason.
            if (!updateResult.IsSuccess && _state != SessionState.Faulted)
                Fault(updateResult.Error
                    ?? new Error("session.loop_failed",
                        "The simulation loop did not complete successfully.",
                        ErrorSeverity.Critical));

            // Only a failed tick leaves some: they are refused, as the session is faulted.
            StartSavesAfterTick();

            if (updateResult.IsSuccess)
                StartAutomaticSaveIfDue(elapsed);

            return updateResult;
        }
    }
    /// <summary>
    /// Executes one scheduler step without moving the clock, for tests only.
    /// Hosts use Update, so that time and systems always progress together.
    /// </summary>
    internal Result<IReadOnlyList<SystemExecutionRecord>> ExecuteTick(
        in SimulationStepContext context)
    {
        if (IsCalledDuringTick)
            return Result<IReadOnlyList<SystemExecutionRecord>>.Failure(TickInProgress());

        lock (_sync)
        {
            if (OwnershipError(coordinator: null) is { } ownershipError)
                return Result<IReadOnlyList<SystemExecutionRecord>>.Failure(ownershipError);
            return ExecuteTickUnsafe(in context);
        }
    }
    private Result<IReadOnlyList<SystemExecutionRecord>> ExecuteTickUnsafe(
        in SimulationStepContext context)
    {
        if (_state != SessionState.Running)
            return Result<IReadOnlyList<SystemExecutionRecord>>.Failure(
                new Error("session.not_running",
                    "A simulation tick can only execute while the session is running.",
                    ErrorSeverity.Warning));

        if (context.SessionId != Id)
            return Result<IReadOnlyList<SystemExecutionRecord>>.Failure(
                new Error("session.context_mismatch",
                    "The simulation step context belongs to a different session.",
                    ErrorSeverity.Error));

        IReadOnlyList<SystemExecutionRecord> records;
        try
        {
            records = _scheduler.Execute(in context);
        }
        catch (Exception exception)
        {
            var error = Error.FromException("session.tick_exception",
                "The simulation tick failed unexpectedly", ErrorSeverity.Critical, exception);
            Fault(error);
            return Result<IReadOnlyList<SystemExecutionRecord>>.Failure(error);
        }

        var criticalFailure = records.FirstOrDefault(record =>
            record.Result.Status == SystemExecutionStatus.Failed
            && _scheduler.IsCritical(record.SystemId));

        if (criticalFailure is not null)
        {
            var error = criticalFailure.Result.Error
                ?? new Error("session.critical_system_failed",
                    $"Critical system '{criticalFailure.SystemId}' failed.",
                    ErrorSeverity.Critical);
            Fault(error);
            return Result<IReadOnlyList<SystemExecutionRecord>>.Failure(error);
        }

        // ARCH-005 §6: a system may ask for a pause during a tick, for example
        // on a grave event. The request is honoured here, once the tick has
        // ended and only on its success path, so no later tick starts and the
        // pending time stays. A system that already paused through PauseAsync
        // leaves the state alone: the transition would be refused.
        if (_state == SessionState.Running
            && records.Any(record => record.Result.PauseRequested))
        {
            TransitionUnsafe(SessionState.Paused);
        }

        return Result<IReadOnlyList<SystemExecutionRecord>>.Success(records);
    }
    private static Error TickInProgress()
        => new("session.tick_in_progress",
            "A system cannot stop the session or run another tick during a tick.",
            ErrorSeverity.Error);
}
