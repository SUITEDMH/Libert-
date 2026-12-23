using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Simulation.Time;

namespace Libert.Simulation.Sessions;

/// <summary>
/// State of a session between two completed ticks. It is immutable and shares nothing
/// with the session, which goes on while the capture is being written.
/// It does not contain the state of the systems yet, so no game can be restored from it.
/// </summary>
/// <param name="LastCompletedTickIndex">Null before the first tick.</param>
/// <param name="PendingDuration">Simulated time received but not simulated yet.</param>
/// <param name="PendingFractionalTicks">Part of that time smaller than its unit.</param>
public sealed record SessionCapture(
    SessionId SessionId,
    SnapshotKind Kind,
    SessionState State,
    SimulationInstant Instant,
    long? LastCompletedTickIndex,
    SimulationDuration Step,
    SimulationSpeed Speed,
    SimulationDuration PendingDuration,
    decimal PendingFractionalTicks);
