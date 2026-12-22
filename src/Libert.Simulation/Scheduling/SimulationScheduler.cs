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

    // End of the simulated time already handled by the completed runs of each system.
    private readonly Dictionary<ContentId, SimulationInstant> _handledUntil = [];

    // Planned start of the next run of each periodic system.
    private readonly Dictionary<ContentId, SimulationInstant> _nextDue = [];

    private SimulationInstant _lastTickEnd;
    private IReadOnlyList<ISimulationSystem> _executionOrder = Array.Empty<ISimulationSystem>();
    private bool _initializationStarted;
    private bool _initialized;
    private bool _stopped;

    public IReadOnlyDictionary<ContentId, SystemLifecycleState> States => _states;

    public bool IsCritical(ContentId systemId)
        => _systems.TryGetValue(systemId, out var system) && system.Descriptor.IsCritical;

    public Result Register(ISimulationSystem system)
    {
        ArgumentNullException.ThrowIfNull(system);
        if (_initialized || _stopped)
            return Result.Failure(new Error("scheduler.registration_closed",
                "Systems can only be registered before initialization.", ErrorSeverity.Error));

        var id = system.Descriptor.Id;
        if (_systems.ContainsKey(id))
            return Result.Failure(new Error("scheduler.duplicate_system",
                $"System '{id}' is already registered.", ErrorSeverity.Error));

        _systems.Add(id, system);
        _states.Add(id, SystemLifecycleState.Registered);
        return Result.Success();
    }

    public async ValueTask<Result> InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_initializationStarted || _stopped)
            return Result.Failure(new Error("scheduler.invalid_state",
                "The scheduler cannot be initialized in its current state.", ErrorSeverity.Error));

        _initializationStarted = true;
        if (!TryBuildExecutionOrder(out var order, out var error))
            return Result.Failure(error!);

        _executionOrder = order;
        foreach (var system in _executionOrder)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var id = system.Descriptor.Id;
            SetState(id, SystemLifecycleState.Initializing);

            Result result;
            try
            {
                result = await system.InitializeAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                result = Result.Failure(Error.FromException("scheduler.initialization_exception",
                    $"System '{id}' threw during initialization", ErrorSeverity.Error, exception));
            }

            if (!result.IsSuccess)
            {
                SetState(id, SystemLifecycleState.Faulted);
                return Result.Failure(result.Error ?? InvalidResult(id));
            }

            SetState(id, SystemLifecycleState.Active);
        }

        _initialized = true;
        return Result.Success();
    }

    public IReadOnlyList<SystemExecutionRecord> Execute(in SimulationStepContext context)
    {
        if (!_initialized || _stopped)
            throw new InvalidOperationException("The scheduler must be initialized and not stopped.");
        if (context.Instant.Ticks < _lastTickEnd.Ticks)
            throw new ArgumentOutOfRangeException(nameof(context),
                "A tick cannot start before the end of the previous one.");

        _lastTickEnd = context.Instant + context.Delta;
        var records = new List<SystemExecutionRecord>(_executionOrder.Count);
        foreach (var system in _executionOrder)
        {
            var id = system.Descriptor.Id;
            if (_states[id] != SystemLifecycleState.Active)
                continue;

            if (!DependenciesAreActive(system.Descriptor))
            {
                SetState(id, SystemLifecycleState.Disabled);
                records.Add(new SystemExecutionRecord(id, SystemExecutionResult.Skipped()));
                continue;
            }

            if (!IsDue(system.Descriptor, context.Instant))
                continue;

            var result = Run(system, in context);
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
            SetState(id, SystemLifecycleState.Faulted);
        }
        else if (result.Status == SystemExecutionStatus.Completed)
        {
            _handledUntil[id] = _lastTickEnd;
            PlanNextRun(system.Descriptor, tick.Instant);
        }

        return result;
    }

    public async ValueTask<Result> StopAsync(CancellationToken cancellationToken = default)
    {
        if (_stopped)
            return Result.Success();

        var errors = new List<Error>();
        for (var index = _executionOrder.Count - 1; index >= 0; index--)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var system = _executionOrder[index];
            var id = system.Descriptor.Id;
            var state = _states[id];

            if (state is not (SystemLifecycleState.Active or SystemLifecycleState.Disabled
                or SystemLifecycleState.Faulted))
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

            if (!result.IsSuccess)
                errors.Add(result.Error ?? InvalidResult(id));

            SetState(id, result.IsSuccess
                ? SystemLifecycleState.Stopped
                : SystemLifecycleState.Faulted);
        }

        _stopped = true;
        return errors.Count switch
        {
            0 => Result.Success(),
            1 => Result.Failure(errors[0]),
            _ => Result.Failure(Error.Combine("scheduler.stop_failed",
                $"{errors.Count} systems failed to stop", ErrorSeverity.Error, errors))
        };
    }

    private void SetState(ContentId id, SystemLifecycleState next)
        => _states[id] = SystemLifecycle.Transition(_states[id], next);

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

    private bool DependenciesAreActive(SystemDescriptor descriptor)
        => descriptor.Dependencies.All(dependency =>
            _states.TryGetValue(dependency, out var state) && state == SystemLifecycleState.Active);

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
