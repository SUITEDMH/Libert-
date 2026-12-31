using Libert.World;

namespace Libert.AI;

/// <summary>Host-independent proximity policy for NPC objective simulation.
/// The projection remains owned by the caller: this policy only selects a cadence
/// for an entity that is already inside that projection.</summary>
public static class NpcSimulationLevelPolicy
{
    /// <summary>The maximum distance at which an NPC objective runs in detail.</summary>
    public const long DetailedRadiusCells = 4;

    /// <summary>The maximum distance at which an NPC objective runs in intermediate batches.</summary>
    public const long IntermediateRadiusCells = 8;

    /// <summary>The maximum projection distance for objective simulation.</summary>
    public const long ProjectionRadiusCells = 12;

    /// <summary>Selects the objective cadence inside the existing projection.
    /// A smaller projection radius never expands the validated distance bands.
    /// Entities outside that projection are frozen by the caller and never reach
    /// this selector.</summary>
    public static NpcSimulationLevel Select(
        WorldPosition focus, WorldPosition position, long radiusCells)
    {
        var radius = Math.Max(0L, radiusCells);
        var detailedRadius = Math.Min(DetailedRadiusCells, radius);
        var intermediateRadius = Math.Min(IntermediateRadiusCells, radius);
        if (Interest.IsNear(focus, position, detailedRadius))
            return NpcSimulationLevel.Detailed;
        if (Interest.IsNear(focus, position, intermediateRadius))
            return NpcSimulationLevel.Intermediate;
        return NpcSimulationLevel.Aggregated;
    }
}
