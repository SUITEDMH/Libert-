using System.Collections.Immutable;
using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Simulation.Randomness;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;

namespace Libert.Simulation.Sessions;

/// <summary>
/// State of a session between two completed ticks. It is immutable and shares nothing
/// with the session, which goes on while the capture is being written. Together with
/// the scheduling and state of its systems, it is enough to restore a session in a
/// new context; the payload format owned by the host decides how it is stored.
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
    decimal PendingFractionalTicks)
{
    /// <summary>
    /// Scheduling and state of every system whose initialization was attempted, in
    /// execution order. Empty for a session that was never initialized.
    /// </summary>
    public ImmutableArray<SystemStateCapture> Systems { get; init; }
        = ImmutableArray<SystemStateCapture>.Empty;

    /// <summary>
    /// Seed and stream states of the session, or null when the session was created
    /// without randomness.
    /// </summary>
    public RandomnessCapture? Randomness { get; init; }

    /// <summary>
    /// Versions of the content definitions used by this capture, or null for a
    /// legacy payload that predates this field. Keys are stable content ids and
    /// values are positive definition versions.
    /// </summary>
    public ImmutableDictionary<ContentId, int>? ContentVersions { get; init; }
}
