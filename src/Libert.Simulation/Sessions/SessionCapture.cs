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
    /// <summary>Current explicit SYS-NPC migration marker for new captures.</summary>
    public const int CurrentNpcSimulationVersion = 1;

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

    /// <summary>
    /// Explicit component-migration marker written by current payload writers.
    /// Null means that the payload predates SYS-NPC and must not be retrofitted.
    /// </summary>
    public int? NpcSimulationVersion { get; init; }

    // The migration marker belongs to the payload envelope, not to simulation
    // state. Keep it out of value equality; an unmarked capture stays unmarked
    // when it is read and written again.
    public bool Equals(SessionCapture? other)
    {
        if (other is null)
            return false;
        if (ReferenceEquals(this, other))
            return true;
        return SessionId == other.SessionId
            && Kind == other.Kind
            && State == other.State
            && Instant == other.Instant
            && LastCompletedTickIndex == other.LastCompletedTickIndex
            && Step == other.Step
            && Speed == other.Speed
            && PendingDuration == other.PendingDuration
            && PendingFractionalTicks == other.PendingFractionalTicks
            && object.Equals(Systems, other.Systems)
            && object.Equals(Randomness, other.Randomness)
            && object.Equals(ContentVersions, other.ContentVersions);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(SessionId);
        hash.Add(Kind);
        hash.Add(State);
        hash.Add(Instant);
        hash.Add(LastCompletedTickIndex);
        hash.Add(Step);
        hash.Add(Speed);
        hash.Add(PendingDuration);
        hash.Add(PendingFractionalTicks);
        hash.Add(Systems);
        hash.Add(Randomness);
        hash.Add(ContentVersions);
        return hash.ToHashCode();
    }
}
