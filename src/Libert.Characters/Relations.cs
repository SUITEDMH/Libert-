using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Characters;

/// <summary>
/// Reads and changes the outgoing relations of characters. Links are
/// directed: friendship and enmity can be one-sided, and a mutual link is
/// two calls. Every change replaces the whole component, keeping values
/// snapshot-safe for the entity store capture.
/// </summary>
public static class Relations
{
    /// <summary>
    /// Adds a directed link from one character to another. Refuses unknown
    /// characters, self-links, a target that is already linked, an undefined
    /// kind or a strength outside 0..100.
    /// </summary>
    public static Result Add(
        EntityStore store,
        EntityId from,
        EntityId to,
        RelationKind kind,
        int strength = RelationLink.MaxStrength)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (!Enum.IsDefined(kind))
            return Failure("relation.invalid_kind",
                $"'{kind}' is not a defined relation kind.");
        if (strength is < 0 or > RelationLink.MaxStrength)
            return Failure("relation.invalid_strength",
                $"Strength must be between 0 and {RelationLink.MaxStrength}.");
        if (from == to)
            return Failure("relation.self",
                "A character cannot be related to itself.");
        if (!store.Contains(to))
            return Failure("entity.unknown",
                $"Entity '{to}' does not exist.");

        var current = Outgoing(store, from);
        if (current.IsFailure)
            return Result.Failure(current.Error!);
        if (ContainsTarget(current.Value, to))
            return Failure("relation.exists",
                $"A link to '{to}' already exists.");

        var updated = current.Value.Add(
            new RelationLink(to, kind, strength));
        return store.Set(from, new SocialRelations(updated));
    }

    /// <summary>
    /// Removes the link from one character to another. An unknown character
    /// refuses; a character without that link is `relation.missing`.
    /// </summary>
    public static Result Remove(EntityStore store, EntityId from, EntityId to)
    {
        ArgumentNullException.ThrowIfNull(store);

        var current = Outgoing(store, from);
        if (current.IsFailure)
            return Result.Failure(current.Error!);

        var remaining = RemoveTarget(current.Value, to, out var found);
        if (!found)
            return Failure("relation.missing",
                $"No link to '{to}' exists.");

        return store.Set(from, new SocialRelations(remaining));
    }

    /// <summary>
    /// Outgoing links of a character, in insertion order. A character without
    /// a relations component simply has none.
    /// </summary>
    public static Result<ImmutableArray<RelationLink>> Outgoing(
        EntityStore store, EntityId from)
    {
        ArgumentNullException.ThrowIfNull(store);

        var current = store.Get<SocialRelations>(from);
        if (current.IsSuccess)
        {
            if (current.Value.Links.IsDefault)
                return Result<ImmutableArray<RelationLink>>.Failure(
                    new Error("character.relations_invalid",
                        "The relation links must be initialized.", ErrorSeverity.Error));
            return Result<ImmutableArray<RelationLink>>.Success(current.Value.Links);
        }
        if (current.Error?.Code == "entity.component_missing")
            return Result<ImmutableArray<RelationLink>>.Success(
                ImmutableArray<RelationLink>.Empty);
        return Result<ImmutableArray<RelationLink>>.Failure(current.Error!);
    }

    /// <summary>Whether a directed link exists from one character to another.</summary>
    public static Result<bool> AreRelated(
        EntityStore store, EntityId from, EntityId to)
    {
        var outgoing = Outgoing(store, from);
        if (outgoing.IsFailure)
            return Result<bool>.Failure(outgoing.Error!);

        return Result<bool>.Success(ContainsTarget(outgoing.Value, to));
    }

    private static bool ContainsTarget(
        ImmutableArray<RelationLink> links, EntityId target)
    {
        for (var index = 0; index < links.Length; index++)
        {
            if (links[index].Other == target)
                return true;
        }
        return false;
    }

    private static ImmutableArray<RelationLink> RemoveTarget(
        ImmutableArray<RelationLink> links, EntityId target, out bool found)
    {
        var firstMatch = -1;
        var matches = 0;
        for (var index = 0; index < links.Length; index++)
        {
            if (links[index].Other != target)
                continue;
            if (firstMatch < 0)
                firstMatch = index;
            matches++;
        }

        found = matches != 0;
        if (!found)
            return links;
        if (matches == 1)
            return links.RemoveAt(firstMatch);

        // A crafted component may contain duplicates even though the service
        // and codec refuse them. Keep the old remove-all behavior without a
        // capturing predicate on the normal, single-link path.
        var remaining = links;
        for (var index = remaining.Length - 1; index >= 0; index--)
        {
            if (remaining[index].Other == target)
                remaining = remaining.RemoveAt(index);
        }
        return remaining;
    }

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));
}
