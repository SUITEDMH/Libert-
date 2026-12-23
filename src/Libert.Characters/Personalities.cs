using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Characters;

/// <summary>
/// Reads and changes the personality traits of characters. Traits are a
/// set: adding one twice is refused, and a character without a component
/// simply has none. Only characters exist as targets — an unknown entity
/// refuses before anything is written.
/// </summary>
public static class Personalities
{
    /// <summary>Traits of a character, in insertion order.</summary>
    public static Result<ImmutableArray<ContentId>> TraitsOf(
        EntityStore store, EntityId character)
    {
        ArgumentNullException.ThrowIfNull(store);

        var current = store.Get<Personality>(character);
        if (current.IsSuccess)
            return Result<ImmutableArray<ContentId>>.Success(
                current.Value.Traits);
        if (current.Error?.Code == "entity.component_missing")
            return Result<ImmutableArray<ContentId>>.Success(
                ImmutableArray<ContentId>.Empty);
        return Result<ImmutableArray<ContentId>>.Failure(current.Error!);
    }

    /// <summary>
    /// Gives a character a trait. Refuses an unknown entity, an empty trait
    /// id or a trait the character already carries.
    /// </summary>
    public static Result Add(
        EntityStore store, EntityId character, ContentId trait)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (!store.Contains(character))
            return Failure("entity.unknown",
                $"Entity '{character}' does not exist.");
        if (string.IsNullOrWhiteSpace(trait.Value))
            return Failure("personality.invalid_trait",
                "A trait needs a non-empty content id.");

        var current = TraitsOf(store, character);
        if (current.IsFailure)
            return Result.Failure(current.Error!);
        if (current.Value.Contains(trait))
            return Failure("personality.exists",
                $"Trait '{trait}' is already recorded.");

        return store.Set(character,
            new Personality(current.Value.Add(trait)));
    }

    /// <summary>
    /// Forgets a trait. Refuses an unknown entity; a character without that
    /// trait is `personality.missing`.
    /// </summary>
    public static Result Remove(
        EntityStore store, EntityId character, ContentId trait)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (!store.Contains(character))
            return Failure("entity.unknown",
                $"Entity '{character}' does not exist.");

        var current = TraitsOf(store, character);
        if (current.IsFailure)
            return Result.Failure(current.Error!);
        if (!current.Value.Contains(trait))
            return Failure("personality.missing",
                $"Trait '{trait}' is not recorded.");

        return store.Set(character,
            new Personality(current.Value.Remove(trait)));
    }

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));
}
