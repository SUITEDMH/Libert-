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
    SimulationInstant? HandledUntil);
