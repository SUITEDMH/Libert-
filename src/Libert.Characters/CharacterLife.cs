using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Characters;

/// <summary>
/// Life facts shared by the character module and the era systems. A recorded
/// death is the canonical boundary between a living and a dead character;
/// health zero alone means dying until the life-cycle system records it.
/// </summary>
public static class CharacterLife
{
    /// <summary>Kind of the single death fact recorded on a life history.</summary>
    public static readonly ContentId DeathKind =
        ContentId.Parse("character.death");

    /// <summary>Whether a death fact is recorded for the character.</summary>
    public static Result<bool> IsDead(EntityStore store, EntityId character)
    {
        ArgumentNullException.ThrowIfNull(store);

        var history = History.Entries(store, character);
        if (history.IsFailure)
            return Result<bool>.Failure(history.Error!);

        return Result<bool>.Success(history.Value.Any(
            entry => entry.Kind == DeathKind));
    }
}
