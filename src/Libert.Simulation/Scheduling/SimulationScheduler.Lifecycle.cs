using System.Collections.Immutable;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Systems;

namespace Libert.Simulation.Scheduling;

// Registering systems, starting them, stopping them, and taking out of service
// the ones that failed or lost a dependency.
public sealed partial class SimulationScheduler
{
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
    /// <summary>
    /// Stops in reverse order every system whose initialization was attempted. It can be
    /// called again after a failure: only the systems that are not stopped yet are retried.
    /// </summary>
    public async ValueTask<Result> StopAsync(CancellationToken cancellationToken = default)
    {
        _stopRequested = true;
        var errors = new List<Error>();
        var cancellationRequested = cancellationToken.IsCancellationRequested;
        for (var index = _started.Count - 1; index >= 0; index--)
        {
            var system = _started[index];
            var id = system.Descriptor.Id;
            if (_states[id] is SystemLifecycleState.Stopping or SystemLifecycleState.Stopped)
                continue;

            SetState(id, SystemLifecycleState.Stopping);

            // Once cancellation is observed, cleanup continues with a neutral token
            // so that one cancelled system cannot strand the systems still to stop.
            var stopToken = cancellationRequested ? CancellationToken.None : cancellationToken;
            Result result;
            try
            {
                result = await system.StopAsync(stopToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException exception) when (
                !cancellationRequested && cancellationToken.IsCancellationRequested)
            {
                cancellationRequested = true;
                result = Result.Failure(Error.FromException("scheduler.stop_cancelled",
                    $"Stop of system '{id}' was cancelled.", ErrorSeverity.Error, exception));
            }
            catch (Exception exception)
            {
                result = Result.Failure(Error.FromException("scheduler.stop_exception",
                    $"System '{id}' threw during shutdown", ErrorSeverity.Error, exception));
            }

            if (cancellationToken.IsCancellationRequested)
                cancellationRequested = true;

            if (result.IsSuccess)
            {
                SetState(id, SystemLifecycleState.Stopped);
                continue;
            }

            errors.Add(result.Error ?? InvalidResult(id));
            PutOutOfService(id, SystemLifecycleState.Faulted, errors[^1]);
        }

        if (cancellationToken.IsCancellationRequested)
            cancellationRequested = true;

        if (cancellationRequested &&
            !errors.Any(error => error.Code == "scheduler.stop_cancelled"))
        {
            errors.Add(new Error("scheduler.stop_cancelled",
                "Stop was requested with a cancelled token.", ErrorSeverity.Error));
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
}
