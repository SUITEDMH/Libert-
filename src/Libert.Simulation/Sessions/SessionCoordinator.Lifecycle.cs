using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Simulation.Randomness;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;

namespace Libert.Simulation.Sessions;

// Pausing, resuming, changing speed and stopping. Every transition takes the
// lifecycle gate; none of them runs inside a tick.
public sealed partial class SessionCoordinator
{
    /// <summary>
    /// Pauses the session once the update in progress has ended. A system may also
    /// call it during a tick: that tick still completes, and no other one starts.
    /// </summary>
    public ValueTask<Result> PauseAsync(CancellationToken cancellationToken = default)
        => ChangeStateAsync(SessionState.Running, SessionState.Paused,
            "Only a running session can be paused.", cancellationToken);
    public ValueTask<Result> ResumeAsync(CancellationToken cancellationToken = default)
        => ChangeStateAsync(SessionState.Paused, SessionState.Running,
            "Only a paused session can be resumed.", cancellationToken);
    /// <summary>
    /// Changes the speed applied to the elapsed time received from now on.
    /// Time already accumulated is not recalculated.
    /// </summary>
    public void SetSpeed(SimulationSpeed speed)
    {
        lock (_sync)
            Clock.SetSpeed(speed);
    }
    private async ValueTask<Result> ChangeStateAsync(
        SessionState expected,
        SessionState next,
        string refusal,
        CancellationToken cancellationToken)
    {
        // The gate may be held by a request that waits for the current tick,
        // so a system of that tick must not wait for the gate.
        if (IsCalledDuringTick)
            return ChangeState();

        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return ChangeState();
        }
        finally
        {
            _lifecycleGate.Release();
        }

        Result ChangeState()
        {
            lock (_sync)
            {
                if (_state != expected)
                    return InvalidState(refusal);

                TransitionUnsafe(next);
                return Result.Success();
            }
        }
    }
    /// <summary>
    /// Stops the systems and ends the session for good, without saving it. The saves
    /// already asked are finished first. The host asks for a stop between two updates;
    /// a system cannot, because the rest of its tick would be lost.
    /// </summary>
    public async ValueTask<Result> StopAsync(CancellationToken cancellationToken = default)
    {
        if (IsCalledDuringTick)
            return Result.Failure(TickInProgress());

        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await StopOwningGateAsync().ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }
    private async ValueTask<Result> StopOwningGateAsync()
    {
        lock (_sync)
        {
            if (_state is not (SessionState.Running or SessionState.Paused or SessionState.Faulted))
                return InvalidState("Only a running, paused, or faulted session can be stopped.");

            TransitionUnsafe(SessionState.Stopping);
        }

        // Once shutdown starts, finish cleanup even if the caller cancels its request.
        Result result;
        try
        {
            result = await _scheduler.StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            result = Result.Failure(Error.FromException("session.stop_exception",
                "Session shutdown failed unexpectedly", ErrorSeverity.Critical, exception));
        }

        // The host may close the save database as soon as the session is stopped.
        if (_saveQueue is not null)
            await _saveQueue.LastWrite.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        lock (_sync)
        {
            if (result.IsSuccess)
                TransitionUnsafe(SessionState.Stopped);
            else
            {
                _failureReason ??= result.Error;
                TransitionUnsafe(SessionState.Faulted);
            }
        }

        return result;
    }
}
