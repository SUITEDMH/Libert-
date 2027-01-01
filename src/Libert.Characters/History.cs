using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Characters;

/// <summary>
/// Records selected facts on a character's life. Every entry must belong
/// to a character and cannot predate their birth; entries are appended in
/// recording order and are never rewritten from here.
/// </summary>
public static class History
{
    /// <summary>Recorded facts, in recording order.</summary>
    public static Result<ImmutableArray<HistoryEntry>> Entries(
        EntityStore store, EntityId character)
    {
        ArgumentNullException.ThrowIfNull(store);

        var current = store.Get<LifeHistory>(character);
        if (current.IsSuccess)
        {
            if (current.Value.Entries.IsDefault)
                return Result<ImmutableArray<HistoryEntry>>.Failure(
                    new Error("character.history_invalid",
                        "The history entries must be initialized.", ErrorSeverity.Error));
            return Result<ImmutableArray<HistoryEntry>>.Success(
                current.Value.Entries);
        }
        if (current.Error?.Code == "entity.component_missing")
            return Result<ImmutableArray<HistoryEntry>>.Success(
                ImmutableArray<HistoryEntry>.Empty);
        return Result<ImmutableArray<HistoryEntry>>.Failure(current.Error!);
    }

    /// <summary>
    /// Appends one fact. Refuses an unknown entity, an entity that is not
    /// a character, an empty kind and a date before the character's birth
    /// (the birth itself is allowed).
    /// </summary>
    public static Result Add(
        EntityStore store, EntityId character,
        SimulationInstant when, ContentId kind)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (!store.Contains(character))
            return Failure("entity.unknown",
                $"Entity '{character}' does not exist.");

        var identity = store.Get<CharacterIdentity>(character);
        if (identity.IsFailure
            && identity.Error?.Code == "entity.component_missing")
            return Failure("history.not_a_character",
                $"Entity '{character}' is not a character.");
        if (identity.IsFailure)
            return Result.Failure(identity.Error!);

        if (string.IsNullOrWhiteSpace(kind.Value))
            return Failure("history.invalid_kind",
                "A history fact needs a non-empty content id.");
        if (when.Ticks < identity.Value.BornAt.Ticks)
            return Failure("history.before_birth",
                $"A fact dated {when.Ticks} predates the birth " +
                $"at {identity.Value.BornAt.Ticks}.");

        var current = Entries(store, character);
        if (current.IsFailure)
            return Result.Failure(current.Error!);

        return store.Set(character, new LifeHistory(
            current.Value.Add(new HistoryEntry(when, kind))));
    }

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));
}
