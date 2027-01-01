using Libert.Characters;
using Libert.Core.Identity;
using Libert.World;

namespace Libert.AI;

/// <summary>
/// An in-memory habit definition. The id is the stable content reference;
/// no JSON content pack is required by this vertical slice.
/// </summary>
public readonly record struct NpcHabit(
    ContentId Id,
    NpcObjectiveKind Kind,
    long DurationTicks,
    WorldPosition? Target,
    int HungerDelta,
    int EnergyDelta,
    int Priority = 0,
    ContentId? RelationTarget = null,
    RelationKind? RelationKind = null,
    int RelationWeight = 100);
