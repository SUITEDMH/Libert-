using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Simulation.Randomness;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;

namespace Libert.Simulation.Sessions;

/// <summary>
/// Coordinates the lifecycle, time progression and saves of one simulation session.
/// Tick execution remains synchronous; lifecycle operations are serialized and
/// never recreate systems when a session is resumed.
/// </summary>
public sealed partial class SessionCoordinator
{
    private readonly SimulationScheduler _scheduler;
    private readonly SimulationLoop _loop;
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private readonly object _sync = new();
    private readonly SessionSaveQueue? _saveQueue;
    private const int MaxSpeedChangeTraceEntries = 400;
    private readonly List<SessionSpeedChange> _speedChangeTrace = [];
    private readonly TimeSpan? _automaticSaveInterval;
    private readonly SimulationRandomness? _randomness;

    // A registered world is owned by exactly one WorldCoordinator. The reference
    // is volatile so a direct caller can be refused without waiting for a tick.
    private volatile WorldCoordinator? _worldCoordinator;

    // Saves asked by the systems of the current tick, to start once it has ended.
    private readonly List<Action> _savesAfterTick = [];

    private Task _automaticSave = Task.CompletedTask;
    private TimeSpan _untilAutomaticSave;
    private long? _automaticSaveTickIndex;

    // Written under _sync, which is held for a whole tick. Volatile lets other
    // threads read them without waiting for that tick to end.
    private volatile SessionState _state = SessionState.Created;
    private volatile Error? _failureReason;
    private bool _restoredFromCapture;
    private int? _restoredNpcSimulationVersion;

    public SessionId Id { get; }

    /// <summary>Clock of the session, to be read between two updates.</summary>
    public SimulationClock Clock { get; }

    /// <summary>
    /// Bounded structured trace of accepted speed changes, oldest first.
    /// Reading it returns a snapshot and never exposes the mutable list.
    /// </summary>
    public IReadOnlyList<SessionSpeedChange> SpeedChangeTrace
    {
        get
        {
            lock (_sync)
                return _speedChangeTrace.ToArray();
        }
    }

    /// <summary>
    /// Index of the last completed tick, or null before the first one. To be read
    /// between two updates.
    /// </summary>
    public long? LastCompletedTickIndex => _loop.LastCompletedTickIndex;

    /// <summary>Current state. Reading it never waits, even during a tick.</summary>
    public SessionState State => _state;

    /// <summary>First cause of the Faulted state, kept if the stop fails afterwards.</summary>
    public Error? FailureReason => _failureReason;

    /// <summary>
    /// First failure of each system that no longer runs. The failure of a secondary
    /// system leaves the session running, so it is only visible here.
    /// </summary>
    public IReadOnlyDictionary<ContentId, Error> SystemFailures => _scheduler.Failures;

    /// <summary>
    /// Outcome of the last finished save, of any kind. The failure of an automatic save
    /// is only visible here. Reading it never waits.
    /// </summary>
    public SessionSaveReport? LastSave => _saveQueue?.LastReport;

    /// <param name="saveOptions">Null if the session cannot be saved.</param>
    /// <param name="randomness">
    /// Null if the session needs no random stream. The host creates it and shares
    /// it with the systems that draw numbers from it.
    /// </param>
    public SessionCoordinator(
        SessionId id,
        SimulationScheduler scheduler,
        SimulationClock? clock = null,
        SimulationLoopOptions? loopOptions = null,
        IMonotonicTimeSource? timeSource = null,
        SessionSaveOptions? saveOptions = null,
        SimulationRandomness? randomness = null)
    {
        if (id.IsEmpty)
            throw new ArgumentException("A non-empty session ID is required.", nameof(id));

        Id = id;
        _scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
        Clock = clock ?? new SimulationClock();
        timeSource ??= new StopwatchTimeSource();
        _loop = new SimulationLoop(id, Clock, loopOptions, timeSource);
        _randomness = randomness;

        if (saveOptions is null)
            return;

        _saveQueue = new SessionSaveQueue(saveOptions.Writer, timeSource);
        _automaticSaveInterval = saveOptions.AutomaticInterval;
        _untilAutomaticSave = saveOptions.AutomaticInterval ?? TimeSpan.Zero;
    }

    /// <summary>
    /// True when the caller is a system of the tick in progress: only the thread
    /// that runs a tick can call this class while owning _sync.
    /// </summary>
    private bool IsCalledDuringTick => Monitor.IsEntered(_sync);

    private void Fault(Error error)
    {
        lock (_sync)
        {
            _failureReason = error;
            if (_state != SessionState.Faulted)
                TransitionUnsafe(SessionState.Faulted);
        }
    }

    private Result InvalidState(string message)
        => Result.Failure(new Error("session.invalid_state", message, ErrorSeverity.Warning));

    /// <summary>Claims the lifecycle of a world before it is registered.</summary>
    internal Result AttachToWorldCoordinator(WorldCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        lock (_sync)
        {
            if (_worldCoordinator is not null)
                return Result.Failure(new Error(
                    "world.already_registered",
                    $"World session '{Id}' is already registered with a world coordinator.",
                    ErrorSeverity.Error));

            _worldCoordinator = coordinator;
            return Result.Success();
        }
    }

    /// <summary>Releases ownership only when the stopping coordinator still owns it.</summary>
    internal void DetachFromWorldCoordinator(WorldCoordinator coordinator)
    {
        lock (_sync)
        {
            if (ReferenceEquals(_worldCoordinator, coordinator))
                _worldCoordinator = null;
        }
    }

    // The caller supplies the coordinator for host-mediated operations, or null
    // for the standalone public API. The check is repeated under _sync by each
    // operation so registration cannot race with a direct lifecycle request.
    private Error? OwnershipError(WorldCoordinator? coordinator)
    {
        var owner = _worldCoordinator;
        if (coordinator is null)
            return owner is null ? null : CoordinatorOwned();

        return ReferenceEquals(owner, coordinator) ? null : CoordinatorOwned();
    }

    private static Error CoordinatorOwned()
        => new("session.coordinator_owned",
            "The lifecycle of a registered world is owned by its world coordinator.",
            ErrorSeverity.Error);

    private void TransitionUnsafe(SessionState next)
        => _state = SessionLifecycle.Transition(_state, next);
}
