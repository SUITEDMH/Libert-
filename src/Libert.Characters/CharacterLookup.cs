using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Characters;

/// <summary>
/// Finding a character by its name, for the resume: the save does not say which
/// entity is the player, so the host asks for the one that carries the player's
/// name.
/// </summary>
/// <remarks>
/// A name is a label, not an identity: two characters can carry the same one. This
/// lookup refuses that case instead of choosing, because a resume that picks one of
/// two and calls it the player is a silent mistake nobody would see.
/// </remarks>
public static class CharacterLookup
{
    /// <summary>
    /// The single character whose identity carries this exact name. Refused when
    /// nobody carries it (<c>character.not_found</c>) or when several do
    /// (<c>character.name_ambiguous</c>).
    /// </summary>
    public static Result<EntityId> Named(EntityStore store, string name)
    {
        var found = All(store, name);
        return found.Length switch
        {
            1 => Result<EntityId>.Success(found[0]),
            0 => Result<EntityId>.Failure(new Error(
                "character.not_found",
                $"Aucun personnage ne porte le nom '{name}'.",
                ErrorSeverity.Error)),
            _ => Result<EntityId>.Failure(new Error(
                "character.name_ambiguous",
                $"Plusieurs personnages portent le nom '{name}'.",
                ErrorSeverity.Error))
        };
    }

    /// <summary>Every character whose identity carries this exact name.</summary>
    public static ImmutableArray<EntityId> All(EntityStore store, string name)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(name);

        var found = ImmutableArray.CreateBuilder<EntityId>();
        foreach (var id in store.With<CharacterIdentity>())
        {
            var identity = store.Get<CharacterIdentity>(id);
            if (identity.IsSuccess
                && string.Equals(identity.Value.Name, name, StringComparison.Ordinal))
                found.Add(id);
        }

        return found.ToImmutable();
    }
}
