using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Simulation.Time;

namespace Libert.Simulation.Sessions;

/// <summary>
/// Coordinates several independent world sessions while allowing only one of
/// them to execute at a time. Each world keeps its own <see cref="SessionCoordinator"/>,
/// clock, systems and save writer; this class only routes host requests.
/// </summary>
/// <remarks>
/// A registered world is a standby world and is paused. Activating another world
/// pauses the current one first. Saving is always explicit and addressed to one
/// world: registering or switching worlds never writes a snapshot implicitly.
/// The host owns the entity store, the Godot scene and the composition of each
/// scheduler; none of those objects is referenced here. A registered session
/// cannot be resumed, updated, initialized, stopped, save-stopped or have its
/// speed changed directly: those operations must go through this coordinator.
/// Explicit saves and pauses remain available because they cannot create a
/// second running world.
/// </remarks>
public sealed partial class WorldCoordinator
{
    private readonly Dictionary<SessionId, SessionCoordinator> _worlds = [];
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _sync = new();
    private SessionId? _activeWorldId;

    // Update is synchronous, like SessionCoordinator.Update. Remembering its
    // thread lets a system reject a recursive lifecycle request instead of
    // deadlocking on the gate held by the update.
    private int _updateThreadId;

    /// <summary>Identifier of the world selected by the host, or null before the first activation.</summary>
    public SessionId? ActiveWorldId
    {
        get
        {
            lock (_sync)
                return _activeWorldId;
        }
    }

    /// <summary>The selected session, or null when no world has been activated.</summary>
    public SessionCoordinator? ActiveWorld
    {
        get
        {
            lock (_sync)
                return _activeWorldId is { } id && _worlds.TryGetValue(id, out var world)
                    ? world
                    : null;
        }
    }

    /// <summary>A snapshot of the registered world identifiers.</summary>
    public IReadOnlyCollection<SessionId> WorldIds
    {
        get
        {
            lock (_sync)
                return _worlds.Keys.ToArray();
        }
    }

    /// <summary>Returns a registered world without exposing the registry itself.</summary>
    public Result<SessionCoordinator> GetWorld(SessionId worldId)
    {
        lock (_sync)
        {
            return _worlds.TryGetValue(worldId, out var world)
                ? Result<SessionCoordinator>.Success(world)
                : Result<SessionCoordinator>.Failure(Unknown(worldId));
        }
    }

    /// <summary>
    /// Feeds elapsed monotonic time to the selected world only. Standby worlds
    /// receive neither ticks nor elapsed time, so their clocks and pending
    /// durations remain exactly where they were left.
    /// </summary>
    public Result<SimulationLoopUpdateResult> Update(TimeSpan elapsed)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(elapsed, TimeSpan.Zero);
        if (IsUpdateOnCurrentThread)
            return Result<SimulationLoopUpdateResult>.Failure(TickInProgress());

        _gate.Wait();
        try
        {
            SessionCoordinator? active;
            lock (_sync)
            {
                _updateThreadId = Environment.CurrentManagedThreadId;
                active = _activeWorldId is { } id && _worlds.TryGetValue(id, out var world)
                    ? world
                    : null;
            }

            try
            {
                return active is null
                    ? Result<SimulationLoopUpdateResult>.Failure(NoActive())
                    : active.UpdateForCoordinator(this, elapsed);
            }
            finally
            {
                lock (_sync)
                    _updateThreadId = 0;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Changes the speed of one registered world through its owner.</summary>
    public Result SetSpeed(SessionId worldId, SimulationSpeed speed)
    {
        var world = GetWorld(worldId);
        return world.IsSuccess
            ? world.Value.SetSpeedForCoordinator(this, speed)
            : Result.Failure(world.Error!);
    }

    /// <summary>Changes the speed of the selected world without changing the selection.</summary>
    public Result SetActiveSpeed(SimulationSpeed speed)
    {
        var active = ActiveWorld;
        return active is null
            ? Result.Failure(NoActive())
            : active.SetSpeedForCoordinator(this, speed);
    }

    /// <summary>Saves one explicit world through that world's own writer.</summary>
    public ValueTask<Result> SaveAsync(
        SessionId worldId,
        SnapshotKind kind = SnapshotKind.Manual,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(kind))
            throw new ArgumentOutOfRangeException(nameof(kind));

        var world = GetWorld(worldId);
        return world.IsSuccess
            ? world.Value.SaveAsync(kind, cancellationToken)
            : ValueTask.FromResult(Result.Failure(world.Error!));
    }

    /// <summary>Saves one explicitly named snapshot through the selected world's writer.</summary>
    public ValueTask<Result> SaveNamedAsync(
        SessionId worldId,
        SnapshotKind kind,
        string saveName,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(kind))
            throw new ArgumentOutOfRangeException(nameof(kind));
        ArgumentNullException.ThrowIfNull(saveName);

        var world = GetWorld(worldId);
        return world.IsSuccess
            ? world.Value.SaveNamedAsync(kind, saveName, cancellationToken)
            : ValueTask.FromResult(Result.Failure(world.Error!));
    }

    /// <summary>Saves the currently selected world, without changing the selection.</summary>
    public ValueTask<Result> SaveActiveAsync(
        SnapshotKind kind = SnapshotKind.Manual,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(kind))
            throw new ArgumentOutOfRangeException(nameof(kind));

        var active = ActiveWorld;
        return active is null
            ? ValueTask.FromResult(Result.Failure(NoActive()))
            : active.SaveAsync(kind, cancellationToken);
    }

    private bool IsUpdateOnCurrentThread
        => _updateThreadId == Environment.CurrentManagedThreadId;

    private static Error Unknown(SessionId worldId)
        => new("world.unknown", $"World session '{worldId}' is not registered.", ErrorSeverity.Error);

    private static Error NoActive()
        => new("world.no_active", "No world session has been activated.", ErrorSeverity.Warning);

    private static Error TickInProgress()
        => new("world.tick_in_progress",
            "A world lifecycle operation cannot run during a world update.",
            ErrorSeverity.Error);
}
