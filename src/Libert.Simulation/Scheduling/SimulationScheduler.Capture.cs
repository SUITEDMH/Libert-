using System.Collections.Immutable;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Systems;

namespace Libert.Simulation.Scheduling;

// Capture and restore: what it takes to put the systems back where they were,
// deferred states included. Nothing here runs inside a tick.
public sealed partial class SimulationScheduler
{
    public bool IsCritical(ContentId systemId)
        => _systems.TryGetValue(systemId, out var system) && system.Descriptor.IsCritical;
    /// <summary>
    /// Scheduling and state of every system whose initialization was attempted, in
    /// execution order, for a capture between two ticks. A system whose state cannot
    /// be read refuses the capture instead of leaving it half made.
    /// </summary>
    public Result<ImmutableArray<SystemStateCapture>> CaptureSystemStates()
    {
        var pending = CaptureSystemStatesDeferred();
        if (pending.IsFailure)
            return Result<ImmutableArray<SystemStateCapture>>.Failure(pending.Error!);

        return PendingSystemStateCapture.MaterializeAll(pending.Value);
    }
    /// <summary>
    /// First phase of a capture (SES-022): scheduling state for every started
    /// system, state encoded now for a system that encodes immediately, raw
    /// material for a deferred system, whose encoding must run off the session
    /// lock through <see cref="PendingSystemStateCapture.MaterializeAll"/>.
    /// </summary>
    public Result<ImmutableArray<PendingSystemStateCapture>> CaptureSystemStatesDeferred()
    {
        if (!_initialized)
            return Result<ImmutableArray<PendingSystemStateCapture>>.Failure(
                new Error("scheduler.invalid_state",
                    "The scheduler must be initialized to capture system states.",
                    ErrorSeverity.Error));

        var builder = ImmutableArray.CreateBuilder<PendingSystemStateCapture>(_started.Count);
        foreach (var system in _started)
        {
            var id = system.Descriptor.Id;
            var header = new SystemStateCapture(
                id,
                system.Descriptor.ContractVersion,
                State: null,
                _nextDue.TryGetValue(id, out var due) ? due : null,
                _handledUntil.TryGetValue(id, out var handled) ? handled : null)
            {
                // The lifecycle is part of the save: a system that was out of
                // service must not restart alive.
                Lifecycle = _states[id]
            };

            if (system is IDeferredStatefulSimulationSystem deferred)
            {
                object? raw;
                try
                {
                    raw = deferred.CaptureRawState();
                }
                catch (Exception exception)
                {
                    return Result<ImmutableArray<PendingSystemStateCapture>>.Failure(
                        Error.FromException("scheduler.capture_state_failed",
                            $"System '{id}' threw while capturing its state",
                            ErrorSeverity.Error, exception));
                }

                builder.Add(new PendingSystemStateCapture(header, deferred, raw));
                continue;
            }

            if (system is IStatefulSimulationSystem stateful)
            {
                string? state;
                try
                {
                    state = stateful.CaptureState();
                }
                catch (Exception exception)
                {
                    return Result<ImmutableArray<PendingSystemStateCapture>>.Failure(
                        Error.FromException("scheduler.capture_state_failed",
                            $"System '{id}' threw while capturing its state",
                            ErrorSeverity.Error, exception));
                }

                if (state is not null && string.IsNullOrWhiteSpace(state))
                    return Result<ImmutableArray<PendingSystemStateCapture>>.Failure(
                        new Error("scheduler.capture_state_invalid",
                            $"System '{id}' captured an empty state.",
                            ErrorSeverity.Error));

                builder.Add(new PendingSystemStateCapture(
                    header with { State = state }, null, null));
                continue;
            }

            builder.Add(new PendingSystemStateCapture(header, null, null));
        }

        return Result<ImmutableArray<PendingSystemStateCapture>>.Success(builder.MoveToImmutable());
    }
    /// <summary>
    /// Applies a capture previously taken by CaptureSystemStates, for a session being
    /// restored in a new context. Every started system must be present with its current
    /// contract version and no other entry is accepted, so a save made with different
    /// systems or rules is refused instead of half applied. For a legacy capture,
    /// a stateless system explicitly marked AllowMissingFromLegacyCapture may be
    /// absent; it starts with the restored entity state and a fresh schedule. Every
    /// other missing system is refused. Scheduling state is applied first, then the
    /// state of each system in initialization order; a failing RestoreState refuses
    /// the rest. The caller discards the session when this fails: systems already
    /// given their state are not rolled back.
    /// </summary>
    public Result RestoreSystemStates(
        IReadOnlyList<SystemStateCapture> captured,
        SimulationInstant lastTickEnd,
        bool legacyCapture = false)
    {
        if (!_initialized || _stopRequested)
            return Result.Failure(new Error("scheduler.invalid_state",
                "The scheduler must be initialized and not stopped to restore system states.",
                ErrorSeverity.Error));
        if (_restored)
            return Result.Failure(new Error("scheduler.already_restored",
                "System states can only be restored once.", ErrorSeverity.Error));
        if (_executionStarted)
            return Result.Failure(new Error("scheduler.invalid_state",
                "System states can only be restored before the scheduler executes a tick.",
                ErrorSeverity.Error));
        if (lastTickEnd.Ticks < 0)
            return Result.Failure(new Error("scheduler.restore_invalid_capture",
                "The captured tick end cannot be negative.", ErrorSeverity.Error));
        ArgumentNullException.ThrowIfNull(captured);
        if (captured is ImmutableArray<SystemStateCapture> { IsDefault: true })
            return Result.Failure(new Error("scheduler.restore_invalid_capture",
                "The captured system list is not initialized.", ErrorSeverity.Error));

        var capturedById = new Dictionary<ContentId, SystemStateCapture>();
        foreach (var entry in captured)
        {
            if (entry is null)
                return Result.Failure(new Error("scheduler.restore_invalid_capture",
                    "The captured system list contains a null entry.", ErrorSeverity.Error));
            if (!capturedById.TryAdd(entry.SystemId, entry))
                return Result.Failure(new Error("scheduler.restore_duplicate_system",
                    $"System '{entry.SystemId}' appears twice in the capture.",
                    ErrorSeverity.Error));
            if (!ContentId.TryParse(entry.SystemId.Value, out _)
                || entry.ContractVersion <= 0
                || (entry.State is not null && string.IsNullOrWhiteSpace(entry.State))
                || entry.NextDue is { Ticks: < 0 }
                || entry.HandledUntil is { Ticks: < 0 }
                || (entry.HandledUntil is { } handled
                    && handled.Ticks > lastTickEnd.Ticks))
                return Result.Failure(new Error("scheduler.restore_invalid_capture",
                    $"The captured state of '{entry.SystemId}' is invalid.",
                    ErrorSeverity.Error));
            if (entry.Lifecycle is { } lifecycle
                && lifecycle is not (SystemLifecycleState.Active
                    or SystemLifecycleState.Disabled
                    or SystemLifecycleState.Faulted))
                return Result.Failure(new Error("scheduler.restore_invalid_capture",
                    $"System '{entry.SystemId}' was saved in the lifecycle " +
                    $"'{lifecycle}', which a running session cannot be in between two ticks.",
                    ErrorSeverity.Error));
            if (!_systems.ContainsKey(entry.SystemId))
                return Result.Failure(new Error("scheduler.restore_unknown_system",
                    $"The capture contains system '{entry.SystemId}', which is not registered.",
                    ErrorSeverity.Error));
        }

        foreach (var system in _started)
        {
            var id = system.Descriptor.Id;
            if (!capturedById.TryGetValue(id, out var entry))
            {
                if (legacyCapture
                    && system.Descriptor.AllowMissingFromLegacyCapture
                    && system is not IStatefulSimulationSystem)
                    continue;

                return Result.Failure(new Error("scheduler.restore_missing_system",
                    $"System '{id}' is missing from the capture.",
                    ErrorSeverity.Error));
            }
            if (entry.ContractVersion != system.Descriptor.ContractVersion)
                return Result.Failure(new Error("scheduler.restore_version_mismatch",
                    $"System '{id}' was saved with contract version {entry.ContractVersion} " +
                    $"but is at version {system.Descriptor.ContractVersion}.",
                    ErrorSeverity.Error));
            if (entry.State is not null && system is not IStatefulSimulationSystem)
                return Result.Failure(new Error("scheduler.restore_state_unsupported",
                    $"System '{id}' is not stateful and cannot receive a state.",
                    ErrorSeverity.Error));
        }

        _lastTickEnd = lastTickEnd;
        foreach (var system in _started)
        {
            var id = system.Descriptor.Id;
            if (!capturedById.TryGetValue(id, out var entry))
            {
                // A legacy-only system starts with a fresh schedule. Its state,
                // when any, belongs to the restored entity store.
                _nextDue.Remove(id);
                _handledUntil.Remove(id);
                continue;
            }
            if (entry.NextDue is { } due)
                _nextDue[id] = due;
            if (entry.HandledUntil is { } handled)
                _handledUntil[id] = handled;
        }

        foreach (var system in _started)
        {
            if (system is not IStatefulSimulationSystem stateful)
                continue;

            var id = system.Descriptor.Id;
            Result result;
            try
            {
                result = stateful.RestoreState(capturedById[id].State);
            }
            catch (Exception exception)
            {
                return Result.Failure(Error.FromException("scheduler.restore_state_failed",
                    $"System '{id}' threw while restoring its state",
                    ErrorSeverity.Error, exception));
            }

            if (!result.IsSuccess)
            {
                return Result.Failure(result.Error ?? new Error("scheduler.invalid_result",
                    $"System '{id}' returned a result that is neither a success nor a failure.",
                    ErrorSeverity.Error));
            }
        }

        // A system that was out of service when the save was written stays out
        // of service: the player must not find a module alive again after
        // reopening the game, and the tick must not call it.
        foreach (var system in _started)
        {
            var id = system.Descriptor.Id;
            if (!capturedById.TryGetValue(id, out var entry))
                continue;
            if (entry.Lifecycle is not { } lifecycle
                || lifecycle == SystemLifecycleState.Active)
                continue;

            RestoreOutOfService(system, lifecycle);
        }

        _restored = true;
        return Result.Success();
    }
    /// <summary>
    /// Puts a restored system back in the state the save described, keeping the
    /// reason recorded on this run when its initialization already failed here:
    /// that reason is more accurate than the one from the save.
    /// </summary>
    private void RestoreOutOfService(
        ISimulationSystem system, SystemLifecycleState lifecycle)
    {
        var id = system.Descriptor.Id;
        var reason = lifecycle == SystemLifecycleState.Faulted
            ? new Error("scheduler.restored_faulted",
                $"System '{id}' was faulted when the session was saved and stays out of service.",
                system.Descriptor.IsCritical ? ErrorSeverity.Critical : ErrorSeverity.Error)
            : new Error("scheduler.restored_disabled",
                $"System '{id}' was disabled when the session was saved and stays out of service.",
                ErrorSeverity.Error);

        if (_states[id] == SystemLifecycleState.Active)
        {
            PutOutOfService(id, lifecycle, reason);
            return;
        }

        if (!_failures.ContainsKey(id))
            _failures = _failures.Add(id, reason);
    }
}
