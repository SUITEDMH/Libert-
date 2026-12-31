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
public sealed partial class SimulationScheduler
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
    private bool _executionStarted;
    private bool _restored;
    private bool _stopRequested;

    public IReadOnlyDictionary<ContentId, SystemLifecycleState> States => _stateSnapshot;

    /// <summary>
    /// First failure of each system that no longer runs, including the systems
    /// disabled because they need one of the others. Readable from any thread.
    /// </summary>
    public IReadOnlyDictionary<ContentId, Error> Failures => _failures;
}

/// <summary>Outcome of one system's attempted execution during a simulation step.</summary>
public sealed record SystemExecutionRecord(
    ContentId SystemId,
    SystemExecutionResult Result);
