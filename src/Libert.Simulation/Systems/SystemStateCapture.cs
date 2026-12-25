using Libert.Core.Identity;
using Libert.Core.Time;

namespace Libert.Simulation.Systems;

/// <summary>
/// Scheduling and state of one system, taken between two completed ticks.
/// NextDue is null for a system that runs on every tick or has not been planned
/// yet; HandledUntil is null for one that has not completed a run yet. The pair
/// lets a restored system keep its pace instead of receiving the whole pending
/// time at once (ARCH-005 §6.1).
/// </summary>
public sealed record SystemStateCapture(
    ContentId SystemId,
    int ContractVersion,
    string? State,
    SimulationInstant? NextDue,
    SimulationInstant? HandledUntil)
{
    /// <summary>
    /// Lifecycle the system had when the capture was taken, or null for a
    /// capture written before this field existed. A system that was faulted
    /// or disabled at save time must come back in that state: a save restart
    /// must not bring a module back to life behind the player's back.
    /// Only the states a running session can be in between two ticks are
    /// accepted by a restore.
    /// </summary>
    public SystemLifecycleState? Lifecycle { get; init; }
}
