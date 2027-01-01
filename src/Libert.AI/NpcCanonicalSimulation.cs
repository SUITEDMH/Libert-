using Libert.Core.Entities;

namespace Libert.AI;

/// <summary>
/// Marks an NPC whose physiological decay is owned by the canonical 60 Hz
/// objective transition. LogicalTicks is the absolute pure NPC clock; it is
/// persisted so memory completion times survive save and restore.
/// </summary>
public readonly record struct NpcCanonicalSimulation(long LogicalTicks) : IEntityComponent
{
    public const int Version = 1;

    public static NpcCanonicalSimulation Create(long logicalTicks = 0)
        => new(logicalTicks);
}
