using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Simulation.Sessions;

public sealed partial class WorldCoordinator
{
    /// <summary>
    /// Registers a world in standby. A newly created world is initialized, or
    /// restored from the supplied capture, and then paused before registration.
    /// An already running world is refused: the host must pause it explicitly so
    /// this coordinator never inherits an uncontrolled second running session.
    /// </summary>
    /// <remarks>
    /// The capture, when supplied, belongs to this world's own session. No save
    /// is written by registration, and the world remains paused after a successful
    /// restore until <see cref="ActivateAsync"/> is called.
    /// </remarks>
    public async ValueTask<Result> RegisterAsync(
        SessionCoordinator world,
        SessionCapture? capture = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (IsUpdateOnCurrentThread)
            return Result.Failure(TickInProgress());

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (_sync)
            {
                if (_worlds.ContainsKey(world.Id))
                    return Result.Failure(Duplicate(world.Id));
            }

            if (capture is not null && world.State != SessionState.Created)
                return Result.Failure(InvalidState(
                    "A capture can only initialize a newly created world session."));
            if (world.State == SessionState.Running)
                return Result.Failure(NotPaused(
                    "Pause the world before registering it as a standby session."));
            if (world.State is not (SessionState.Created or SessionState.Paused))
                return Result.Failure(InvalidState(
                    "Only a created or paused world session can be registered."));

            if (world.State == SessionState.Created)
            {
                var initialized = capture is null
                    ? await world.InitializeAsync(cancellationToken).ConfigureAwait(false)
                    : await world.InitializeRestoredAsync(capture, cancellationToken)
                        .ConfigureAwait(false);
                if (initialized.IsFailure)
                    return initialized;

                // Initialization and restoration end Running. Always leave the
                // registered instance paused, even when the caller cancels just
                // after initialization: an unregistered running world would
                // violate the one-active-world invariant.
                var paused = await world.PauseAsync(CancellationToken.None).ConfigureAwait(false);
                if (paused.IsFailure)
                {
                    var stopped = await world.StopAsync(CancellationToken.None).ConfigureAwait(false);
                    return stopped.IsSuccess
                        ? paused
                        : Result.Failure(Error.Combine(
                            "world.standby_cleanup_failed",
                            "The new world could not be paused or cleaned up.",
                            ErrorSeverity.Critical, paused.Error!, stopped.Error!));
                }
            }

            lock (_sync)
            {
                if (!_worlds.TryAdd(world.Id, world))
                    return Result.Failure(Duplicate(world.Id));
            }
            return Result.Success();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Makes one registered world active. The previous world is paused first;
    /// the target is resumed without reinitializing its systems or rewinding its
    /// clock. If activation fails, the previous world is resumed again when this
    /// method paused it.
    /// </summary>
    public async ValueTask<Result> ActivateAsync(
        SessionId worldId,
        CancellationToken cancellationToken = default)
    {
        if (IsUpdateOnCurrentThread)
            return Result.Failure(TickInProgress());

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            SessionCoordinator? current;
            SessionCoordinator target;
            lock (_sync)
            {
                if (!_worlds.TryGetValue(worldId, out target!))
                    return Result.Failure(Unknown(worldId));
                current = _activeWorldId is { } id && _worlds.TryGetValue(id, out var active)
                    ? active
                    : null;
            }

            if (target.State == SessionState.Running)
            {
                return current?.Id == target.Id
                    ? Result.Success()
                    : Result.Failure(NotPaused(
                        "A running world cannot become a standby session."));
            }
            if (target.State is not (SessionState.Created or SessionState.Paused))
                return Result.Failure(InvalidState(
                    "Only a created or paused world session can be activated."));

            var pausedCurrent = false;
            if (current is not null && current.Id != target.Id)
            {
                if (current.State == SessionState.Running)
                {
                    var paused = await current.PauseAsync(cancellationToken).ConfigureAwait(false);
                    if (paused.IsFailure)
                        return paused;
                    pausedCurrent = true;
                }
                else if (current.State != SessionState.Paused)
                {
                    return Result.Failure(InvalidState(
                        "The current world must be running or paused before switching."));
                }
            }

            var activated = target.State == SessionState.Created
                ? await target.InitializeAsync(cancellationToken).ConfigureAwait(false)
                : await target.ResumeAsync(cancellationToken).ConfigureAwait(false);
            if (activated.IsFailure)
            {
                if (pausedCurrent)
                {
                    var rolledBack = await current!.ResumeAsync(CancellationToken.None)
                        .ConfigureAwait(false);
                    if (rolledBack.IsFailure)
                    {
                        return Result.Failure(Error.Combine(
                            "world.activation_rollback_failed",
                            "World activation failed and the previous world could not be resumed.",
                            ErrorSeverity.Critical, activated.Error!, rolledBack.Error!));
                    }
                }
                return activated;
            }

            lock (_sync)
                _activeWorldId = target.Id;
            return Result.Success();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Pauses the selected world without clearing the host's selection.</summary>
    public async ValueTask<Result> PauseActiveAsync(CancellationToken cancellationToken = default)
    {
        if (IsUpdateOnCurrentThread)
            return Result.Failure(TickInProgress());

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            SessionCoordinator? active;
            lock (_sync)
                active = _activeWorldId is { } id && _worlds.TryGetValue(id, out var world)
                    ? world
                    : null;
            return active is null
                ? Result.Failure(NoActive())
                : await active.PauseAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Stops and unregisters one world without saving it. A manual or automatic
    /// save must therefore be requested separately when it is needed. Stopping
    /// the selected world clears the selection; other worlds remain paused.
    /// </summary>
    public async ValueTask<Result> StopAsync(
        SessionId worldId,
        CancellationToken cancellationToken = default)
    {
        if (IsUpdateOnCurrentThread)
            return Result.Failure(TickInProgress());

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            SessionCoordinator world;
            lock (_sync)
            {
                if (!_worlds.TryGetValue(worldId, out world!))
                    return Result.Failure(Unknown(worldId));
            }

            var stopped = await world.StopAsync(cancellationToken).ConfigureAwait(false);
            if (stopped.IsSuccess)
            {
                lock (_sync)
                {
                    _worlds.Remove(worldId);
                    if (_activeWorldId == worldId)
                        _activeWorldId = null;
                }
            }
            return stopped;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static Error Duplicate(SessionId worldId)
        => new("world.duplicate", $"World session '{worldId}' is already registered.",
            ErrorSeverity.Error);

    private static Error NotPaused(string message)
        => new("world.standby_running", message, ErrorSeverity.Error);

    private static Error InvalidState(string message)
        => new("world.invalid_state", message, ErrorSeverity.Error);
}
