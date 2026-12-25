using System.Collections.Immutable;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Systems;

namespace Libert.Simulation.Scheduling;

/// <summary>
/// Deterministic, sequential scheduler for one simulation session.
/// Systems are ordered by phase, dependency, priority, then stable ID.
/// </summary>
public sealed class SimulationScheduler
{
    private readonly Dictionary<ContentId, ISimulationSystem> _systems = [];
    private readonly Dictionary<ContentId, SystemLifecycleState> _states = [];

    // Immutable snapshots let observers read states without touching the mutable
    // scheduler dictionary while a tick changes system lifecycles.
    private volatile ImmutableDictionary<ContentId, SystemLifecycleState> _stateSnapshot =
        ImmutableDictionary<ContentId, SystemLifecycleState>.Empty;

    // Systems whose initialization was attempted, in execution order. They are the only
    // ones to run and to be stopped.
    private readonly List<ISimulationSystem> _started = [];

    // End of the simulated time already handled by the completed runs of each system.
    private readonly Dictionary<ContentId, SimulationInstant> _handledUntil = [];

    // Planned start of the next run of each periodic system.
    private readonly Dictionary<ContentId, SimulationInstant> _nextDue = [];

    // Replaced and never modified, so that it can be read during a tick.
    private volatile ImmutableDictionary<ContentId, Error> _failures =
        ImmutableDictionary<ContentId, Error>.Empty;

    private SimulationInstant _lastTickEnd;
    private bool _initializationStarted;
    private bool _initialized;
    private bool _restored;
    private bool _stopRequested;

    public IReadOnlyDictionary<ContentId, SystemLifecycleState> States => _stateSnapshot;

    /// <summary>
    /// First failure of each system that no longer runs, including the systems
    /// disabled because they need one of the others. Readable from any thread.
    /// </summary>
    public IReadOnlyDictionary<ContentId, Error> Failures => _failures;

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
    /// systems or rules is refused instead of half applied. Scheduling state is applied
    /// first, then the state of each system in initialization order; a failing
    /// RestoreState refuses the rest. The caller discards the session when this fails:
    /// systems already given their state are not rolled back.
    /// </summary>
    public Result RestoreSystemStates(
        IReadOnlyList<SystemStateCapture> captured,
        SimulationInstant lastTickEnd)
    {
        if (!_initialized || _stopRequested)
            return Result.Failure(new Error("scheduler.invalid_state",
                "The scheduler must be initialized and not stopped to restore system states.",
                ErrorSeverity.Error));
        if (_restored)
            return Result.Failure(new Error("scheduler.already_restored",
                "System states can only be restored once.", ErrorSeverity.Error));
        if (lastTickEnd.Ticks < 0)
            return Result.Failure(new Error("scheduler.restore_invalid_capture",
                "The captured tick end cannot be negative.", ErrorSeverity.Error));

        var capturedById = new Dictionary<ContentId, SystemStateCapture>();
        foreach (var entry in captured)
        {
            if (!capturedById.TryAdd(entry.SystemId, entry))
                return Result.Failure(new Error("scheduler.restore_duplicate_system",
                    $"System '{entry.SystemId}' appears twice in the capture.",
                    ErrorSeverity.Error));
            if (entry.ContractVersion <= 0
                || (entry.State is not null && string.IsNullOrWhiteSpace(entry.State))
                || entry.NextDue is { Ticks: < 0 }
                || entry.HandledUntil is { Ticks: < 0 })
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
                return Result.Failure(new Error("scheduler.restore_missing_system",
                    $"System '{id}' is missing from the capture.",
                    ErrorSeverity.Error));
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
            var entry = capturedById[id];
            if (entry.NextDue is { } due)
                _nextDue[id] = due;
            if (entry.HandledUntil is { } handled)
                _handledUntil[id] = handled;
        }

        foreach (var system in _started)
        {
            if (system is not IStatefulSimulationSystem stateful)
                continue;

            var result = stateful.RestoreState(capturedById[system.Descriptor.Id].State);
            if (result.IsFailure)
                return Result.Failure(result.Error
                    ?? new Error("scheduler.restore_state_failed",
                        $"System '{system.Descriptor.Id}' failed to restore its state.",
                        ErrorSeverity.Error));
        }

        // A system that was out of service when the save was written stays out
        // of service: the player must not find a module alive again after
        // reopening the game, and the tick must not call it.
        foreach (var system in _started)
        {
            var id = system.Descriptor.Id;
            if (capturedById[id].Lifecycle is not { } lifecycle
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

    public Result Register(ISimulationSystem system)
    {
        ArgumentNullException.ThrowIfNull(system);
        if (_initializationStarted || _stopRequested)
            return Result.Failure(new Error("scheduler.registration_closed",
                "Systems can only be registered before initialization.", ErrorSeverity.Error));

        var id = system.Descriptor.Id;
        if (_systems.ContainsKey(id))
            return Result.Failure(new Error("scheduler.duplicate_system",
                $"System '{id}' is already registered.", ErrorSeverity.Error));

        _systems.Add(id, system);
        _states.Add(id, SystemLifecycleState.Registered);
        _stateSnapshot = _stateSnapshot.Add(id, SystemLifecycleState.Registered);
        return Result.Success();
    }

    /// <summary>
    /// Initializes the systems in execution order. Only the failure of a critical system
    /// fails the whole: a secondary one is isolated with the systems that need it.
    /// After a failure or a cancellation, StopAsync releases what was started.
    /// </summary>
    public async ValueTask<Result> InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_initializationStarted || _stopRequested)
            return Result.Failure(new Error("scheduler.invalid_state",
                "The scheduler cannot be initialized in its current state.", ErrorSeverity.Error));

        _initializationStarted = true;
        if (!TryBuildExecutionOrder(out var order, out var error))
            return Result.Failure(error!);

        foreach (var system in order)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var failure = DisableIfDependencyLost(system.Descriptor)
                ?? await StartAsync(system, cancellationToken).ConfigureAwait(false);

            if (failure is not null && system.Descriptor.IsCritical)
                return Result.Failure(failure);
        }

        _initialized = true;
        return Result.Success();
    }

    /// <returns>Null once the system is active, otherwise the reason why it is not.</returns>
    private async ValueTask<Error?> StartAsync(
        ISimulationSystem system, CancellationToken cancellationToken)
    {
        var id = system.Descriptor.Id;
        _started.Add(system);
        SetState(id, SystemLifecycleState.Initializing);

        Result result;
        try
        {
            result = await system.InitializeAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (
            exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            result = Result.Failure(Error.FromException("scheduler.initialization_exception",
                $"System '{id}' threw during initialization", ErrorSeverity.Error, exception));
        }

        if (result.IsSuccess)
        {
            SetState(id, SystemLifecycleState.Active);
            return null;
        }

        var failure = result.Error ?? InvalidResult(id);
        PutOutOfService(id, SystemLifecycleState.Faulted, failure);
        return failure;
    }

    public IReadOnlyList<SystemExecutionRecord> Execute(in SimulationStepContext context)
    {
        if (!_initialized || _stopRequested)
            throw new InvalidOperationException("The scheduler must be initialized and not stopped.");
        if (context.Instant.Ticks < _lastTickEnd.Ticks)
            throw new ArgumentOutOfRangeException(nameof(context),
                "A tick cannot start before the end of the previous one.");

        _lastTickEnd = context.Instant + context.Delta;
        var records = new List<SystemExecutionRecord>(_started.Count);
        foreach (var system in _started)
        {
            var id = system.Descriptor.Id;
            if (_states[id] != SystemLifecycleState.Active)
                continue;

            SystemExecutionResult result;
            if (DisableIfDependencyLost(system.Descriptor) is { } lost)
                result = system.Descriptor.IsCritical
                    ? SystemExecutionResult.Failed(lost)
                    : SystemExecutionResult.Skipped();
            else if (IsDue(system.Descriptor, context.Instant))
                result = Run(system, in context);
            else
                continue;

            records.Add(new SystemExecutionRecord(id, result));
            if (result.Status == SystemExecutionStatus.Failed && system.Descriptor.IsCritical)
                break;
        }

        return records.AsReadOnly();
    }

    private SystemExecutionResult Run(ISimulationSystem system, in SimulationStepContext tick)
    {
        var id = system.Descriptor.Id;
        _handledUntil.TryAdd(id, tick.Instant);
        var context = new SimulationStepContext(
            tick.SessionId, tick.TickIndex, tick.Instant, _lastTickEnd - _handledUntil[id]);

        SystemExecutionResult result;
        try
        {
            result = system.Execute(in context);
        }
        catch (Exception exception)
        {
            result = SystemExecutionResult.Failed(Error.FromException(
                "scheduler.execution_exception",
                $"System '{id}' threw during execution", ErrorSeverity.Error, exception));
        }

        if (result.Status == SystemExecutionStatus.Invalid)
            result = SystemExecutionResult.Failed(InvalidResult(id));

        if (result.Status == SystemExecutionStatus.Failed)
        {
            PutOutOfService(id, SystemLifecycleState.Faulted, result.Error!);
        }
        else if (result.Status == SystemExecutionStatus.Completed)
        {
            _handledUntil[id] = _lastTickEnd;
            PlanNextRun(system.Descriptor, tick.Instant);
        }

        return result;
    }

    /// <summary>
    /// Stops in reverse order every system whose initialization was attempted. It can be
    /// called again after a failure: only the systems that are not stopped yet are retried.
    /// </summary>
    public async ValueTask<Result> StopAsync(CancellationToken cancellationToken = default)
    {
        _stopRequested = true;
        var errors = new List<Error>();
        for (var index = _started.Count - 1; index >= 0; index--)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var system = _started[index];
            var id = system.Descriptor.Id;
            if (_states[id] is SystemLifecycleState.Stopping or SystemLifecycleState.Stopped)
                continue;

            SetState(id, SystemLifecycleState.Stopping);

            Result result;
            try
            {
                result = await system.StopAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                result = Result.Failure(Error.FromException("scheduler.stop_exception",
                    $"System '{id}' threw during shutdown", ErrorSeverity.Error, exception));
            }

            if (result.IsSuccess)
            {
                SetState(id, SystemLifecycleState.Stopped);
                continue;
            }

            errors.Add(result.Error ?? InvalidResult(id));
            PutOutOfService(id, SystemLifecycleState.Faulted, errors[^1]);
        }

        return errors.Count switch
        {
            0 => Result.Success(),
            1 => Result.Failure(errors[0]),
            _ => Result.Failure(Error.Combine("scheduler.stop_failed",
                $"{errors.Count} systems failed to stop", ErrorSeverity.Error, errors))
        };
    }

    private void SetState(ContentId id, SystemLifecycleState next)
    {
        var state = SystemLifecycle.Transition(_states[id], next);
        _states[id] = state;
        _stateSnapshot = _stateSnapshot.SetItem(id, state);
    }

    private void PutOutOfService(ContentId id, SystemLifecycleState state, Error reason)
    {
        SetState(id, state);
        if (!_failures.ContainsKey(id))
            _failures = _failures.Add(id, reason);
    }

    /// <returns>Null if every dependency is active, otherwise why the system was disabled.</returns>
    private Error? DisableIfDependencyLost(SystemDescriptor descriptor)
    {
        foreach (var dependency in descriptor.Dependencies)
        {
            if (_states[dependency] == SystemLifecycleState.Active)
                continue;

            var reason = Error.Combine(
                descriptor.IsCritical ? "scheduler.critical_dependency_lost" : "scheduler.dependency_lost",
                $"System '{descriptor.Id}' cannot run without '{dependency}'",
                descriptor.IsCritical ? ErrorSeverity.Critical : ErrorSeverity.Error,
                _failures[dependency]);
            PutOutOfService(descriptor.Id, SystemLifecycleState.Disabled, reason);
            return reason;
        }

        return null;
    }

    private static Error InvalidResult(ContentId id)
        => new("scheduler.invalid_result",
            $"System '{id}' returned a result that is neither a success nor a failure.",
            ErrorSeverity.Error);

    private bool IsDue(SystemDescriptor descriptor, SimulationInstant instant)
        => descriptor.Interval == SimulationDuration.Zero
            || !_nextDue.TryGetValue(descriptor.Id, out var due)
            || instant.Ticks >= due.Ticks;

    /// <summary>
    /// Plans from the previous plan and not from the actual run, so that a late run does
    /// not shift the next ones. Missed runs are skipped: the next one receives their time.
    /// </summary>
    private void PlanNextRun(SystemDescriptor descriptor, SimulationInstant instant)
    {
        var interval = descriptor.Interval.Ticks;
        if (interval == 0)
            return;

        var planned = _nextDue.GetValueOrDefault(descriptor.Id, instant).Ticks;
        var missed = (instant.Ticks - planned) / interval;
        var next = planned + (missed + 1) * (Int128)interval;
        _nextDue[descriptor.Id] = new SimulationInstant((long)Int128.Min(next, long.MaxValue));
    }

    private bool TryBuildExecutionOrder(
        out IReadOnlyList<ISimulationSystem> order,
        out Error? error)
    {
        order = Array.Empty<ISimulationSystem>();
        error = null;

        foreach (var system in _systems.Values)
        {
            foreach (var dependency in system.Descriptor.Dependencies)
            {
                if (!_systems.TryGetValue(dependency, out var dependencySystem))
                {
                    error = new Error("scheduler.missing_dependency",
                        $"System '{system.Descriptor.Id}' requires missing system '{dependency}'.",
                        ErrorSeverity.Error);
                    return false;
                }

                if (dependencySystem.Descriptor.Phase > system.Descriptor.Phase)
                {
                    error = new Error("scheduler.dependency_phase_order",
                        $"Dependency '{dependency}' must not execute after '{system.Descriptor.Id}'.",
                        ErrorSeverity.Error);
                    return false;
                }
            }
        }

        var remaining = _systems.Values.ToDictionary(
            system => system.Descriptor.Id, system => system);
        var sorted = new List<ISimulationSystem>(remaining.Count);
        var completed = new HashSet<ContentId>();

        while (remaining.Count > 0)
        {
            var next = remaining.Values
                .Where(system => system.Descriptor.Dependencies.All(completed.Contains))
                .OrderBy(system => system.Descriptor.Phase)
                .ThenBy(system => system.Descriptor.Priority)
                .ThenBy(system => system.Descriptor.Id.Value, StringComparer.Ordinal)
                .FirstOrDefault();

            if (next is null)
            {
                error = new Error("scheduler.dependency_cycle",
                    "System dependencies contain a cycle.", ErrorSeverity.Error);
                return false;
            }

            sorted.Add(next);
            completed.Add(next.Descriptor.Id);
            remaining.Remove(next.Descriptor.Id);
        }

        order = sorted.AsReadOnly();
        return true;
    }
}

/// <summary>Outcome of one system's attempted execution during a simulation step.</summary>
public sealed record SystemExecutionRecord(
    ContentId SystemId,
    SystemExecutionResult Result);
