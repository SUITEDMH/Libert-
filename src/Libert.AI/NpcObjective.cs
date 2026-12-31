using Libert.Core.Identity;
using Libert.World;

namespace Libert.AI;

/// <summary>The objective kinds supported by the pure NPC vertical slice.</summary>
public enum NpcObjectiveKind : byte
{
    Eat = 0,
    Rest = 1,
    Wander = 2
}

/// <summary>
/// An active logical NPC objective. Durations are expressed in pure NPC
/// logical ticks (60 ticks per simulated second), not in the engine's
/// 100-nanosecond <see cref="Libert.Core.Time.SimulationDuration"/> ticks.
/// A null <see cref="HabitId"/> denotes a needs-driven objective; otherwise
/// the id references an entry of <see cref="NpcHabitCatalog"/>.
/// </summary>
public readonly record struct NpcObjective(
    NpcObjectiveKind Kind,
    ContentId? HabitId,
    WorldPosition? Target,
    long DurationTicks,
    long RemainingTicks)
{
    /// <summary>The standard duration of a needs-driven eat or rest objective.</summary>
    public const long NeedsDurationTicks = NpcSimulationCadence.TicksPerSecond;

    public bool IsHabit => HabitId is not null;
}
