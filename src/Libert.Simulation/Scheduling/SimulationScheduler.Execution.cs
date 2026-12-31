using System.Collections.Immutable;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Systems;

namespace Libert.Simulation.Scheduling;

// One step: who runs, in which order, and when each periodic system runs next.
public sealed partial class SimulationScheduler
{
    public IReadOnlyList<SystemExecutionRecord> Execute(in SimulationStepContext context)
    {
        if (!_initialized || _stopRequested)
            throw new InvalidOperationException("The scheduler must be initialized and not stopped.");
        if (context.SessionId.IsEmpty)
            throw new ArgumentException("A non-empty session ID is required.", nameof(context));
        if (context.TickIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(context),
                "The simulation tick index cannot be negative.");
        if (context.Instant.Ticks < 0)
            throw new ArgumentOutOfRangeException(nameof(context),
                "The simulation instant cannot be negative.");
        if (context.Delta.IsNegative)
            throw new ArgumentOutOfRangeException(nameof(context),
                "The simulation delta cannot be negative.");
        if (context.Instant.Ticks < _lastTickEnd.Ticks)
            throw new ArgumentOutOfRangeException(nameof(context),
                "A tick cannot start before the end of the previous one.");

        _lastTickEnd = context.Instant + context.Delta;
        _executionStarted = true;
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
