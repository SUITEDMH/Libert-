using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.AI;

/// <summary>One physiological effect requested by a completed NPC objective.</summary>
public readonly record struct NpcNeedsEffect(int HungerDelta, int EnergyDelta);

/// <summary>
/// Owner contract for physiological commands. The AI objective system submits
/// effects here; it never writes the Needs component itself.
/// </summary>
public interface INpcNeedsCommandOwner
{
    Result<Needs> ApplyCommands(
        EntityId entity, IReadOnlyList<NpcNeedsEffect> effects);
}
