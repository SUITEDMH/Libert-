using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Characters;

/// <summary>
/// Finding characters by their persistent identity or by their display name.
/// A name is a label, not an identity: two characters can carry the same one.
/// The player lookup uses the explicit <see cref="PlayerCharacter"/> marker and
/// never chooses between two same-named characters.
/// </summary>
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

    /// <summary>
    /// The single character marked as the local player. A missing marker is
    /// reported separately so a host can offer the explicit legacy-name path;
    /// multiple markers or a marker on a non-character are corruption, not a
    /// reason to fall back to a name.
    /// </summary>
    public static Result<EntityId> Player(EntityStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        var marked = store.With<PlayerCharacter>();
        if (marked.Length == 0)
            return Result<EntityId>.Failure(new Error(
                "character.player_missing",
                "The save does not identify a player.",
                ErrorSeverity.Error));
        if (marked.Length != 1)
            return Result<EntityId>.Failure(new Error(
                "character.player_ambiguous",
                "Several characters are marked as the local player.",
                ErrorSeverity.Error));

        var id = marked[0];
        var identity = store.Get<CharacterIdentity>(id);
        if (identity.IsFailure)
            return Result<EntityId>.Failure(new Error(
                "character.player_invalid",
                "The player marker is not attached to a character.",
                ErrorSeverity.Error));

        return Result<EntityId>.Success(id);
    }

    /// <summary>
    /// Resolves the player by marker, or by an exact legacy name only when the
    /// save predates that marker. <paramref name="usedLegacyName"/> tells the
    /// caller that it must persist the marker before the next save. An ambiguous
    /// legacy name is refused rather than guessed.
    /// </summary>
    public static Result<EntityId> PlayerOrLegacyName(
        EntityStore store, string legacyName, out bool usedLegacyName)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(legacyName);
        usedLegacyName = false;

        var player = Player(store);
        if (player.IsSuccess || player.Error?.Code != "character.player_missing")
            return player;

        var named = Named(store, legacyName);
        if (named.IsFailure)
            return named;

        usedLegacyName = true;
        return named;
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
