using Libert.Core.Identity;
using Libert.Core.Time;
using Libert.Simulation.Time;

namespace Libert.Simulation.Sessions;

/// <summary>
/// Structured trace of one accepted simulation speed change. The trace is kept
/// by the session coordinator, independently of Godot or any other host.
/// </summary>
public sealed record SessionSpeedChange(
    SessionId SessionId,
    SessionState State,
    SimulationInstant Instant,
    long? LastCompletedTickIndex,
    SimulationSpeed Previous,
    SimulationSpeed Current);
