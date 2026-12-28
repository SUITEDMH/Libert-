using Libert.Core.Time;

namespace Libert.World;

/// <summary>
/// Simulation state owned by one logical region. It is deliberately separate
/// from the session clock: a region can have its own cursor and random stream
/// state without cloning its zones or their entities.
/// </summary>
public readonly record struct RegionSimulationState(
    SimulationInstant LastCompletedInstant,
    long RandomState)
{
    /// <summary>The initial state of a newly declared region.</summary>
    public static RegionSimulationState Initial
        => new(SimulationInstant.Zero, 0);

    /// <summary>Region cursors cannot move before the beginning of time.</summary>
    public bool IsValid => LastCompletedInstant.Ticks >= 0;
}
