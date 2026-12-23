using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Characters;

/// <summary>
/// Reads and changes parentage. The child stores its parents; children of a
/// parent are found by scanning the parentage components, which stays honest
/// for the population sizes the first milestones promise. Both sides must be
/// characters. One link per parent: the kind classifies the link, it does not
/// stack meanings.
/// </summary>
public static class Lineage
{
    /// <summary>
    /// Records a parent on a child. Refuses non-characters, self-links, an
    /// undefined kind, a parent that is already recorded, and a parent whose
    /// own chain climbs back to the child — two valid calls must not be able
    /// to make characters each other's ancestor.
    /// </summary>
    public static Result AddParent(
        EntityStore store, EntityId child, EntityId parent,
        ParentKind kind = ParentKind.Biological)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (!Enum.IsDefined(kind))
            return Failure("lineage.invalid_kind",
                $"'{kind}' is not a defined parent kind.");
        if (child == parent)
            return Failure("lineage.self",
                "A character cannot be their own parent.");

        var childIdentity = store.Get<CharacterIdentity>(child);
        if (childIdentity.IsFailure
            && childIdentity.Error?.Code == "entity.component_missing")
            return Failure("lineage.not_a_character",
                $"Entity '{child}' is not a character.");
        if (childIdentity.IsFailure)
            return Result.Failure(childIdentity.Error!);

        var parentIdentity = store.Get<CharacterIdentity>(parent);
        if (parentIdentity.IsFailure
            && parentIdentity.Error?.Code == "entity.component_missing")
            return Failure("lineage.not_a_character",
                $"Entity '{parent}' is not a character.");
        if (parentIdentity.IsFailure)
            return Result.Failure(parentIdentity.Error!);

        var current = Parents(store, child);
        if (current.IsFailure)
            return Result.Failure(current.Error!);
        if (current.Value.Any(link => link.Parent == parent))
            return Failure("lineage.exists",
                $"Parent '{parent}' is already recorded.");

        // The parent's own chain must not climb back to the child: no kind of
        // parenthood can mean that, and the walk itself must never spin on a
        // cycle a crafted save already restored.
        var seen = new HashSet<EntityId> { parent };
        var toVisit = new Stack<EntityId>();
        toVisit.Push(parent);
        while (toVisit.Count > 0)
        {
            var ancestorLinks = Parents(store, toVisit.Pop());
            if (ancestorLinks.IsFailure)
                return Result.Failure(ancestorLinks.Error!);
            foreach (var link in ancestorLinks.Value)
            {
                if (link.Parent == child)
                    return Failure("lineage.cycle",
                        $"'{parent}' is already a descendant of '{child}'.");
                if (seen.Add(link.Parent))
                    toVisit.Push(link.Parent);
            }
        }

        return store.Set(child, new Parentage(
            current.Value.Add(new ParentLink(parent, kind))));
    }

    /// <summary>
    /// Forgets a parent on a child. An unknown or non-character child
    /// refuses; a missing link is `lineage.missing`.
    /// </summary>
    public static Result RemoveParent(
        EntityStore store, EntityId child, EntityId parent)
    {
        ArgumentNullException.ThrowIfNull(store);

        var current = store.Get<Parentage>(child);
        if (current.IsFailure
            && current.Error?.Code != "entity.component_missing")
            return Result.Failure(current.Error!);
        if (current.IsFailure)
            return Failure("lineage.missing",
                $"Parent '{parent}' is not recorded.");

        var remaining = current.Value.Links
            .Where(link => link.Parent != parent)
            .ToImmutableArray();
        if (remaining.Length == current.Value.Links.Length)
            return Failure("lineage.missing",
                $"Parent '{parent}' is not recorded.");

        return store.Set(child, new Parentage(remaining));
    }

    /// <summary>Parents of a child, in insertion order.</summary>
    public static Result<ImmutableArray<ParentLink>> Parents(
        EntityStore store, EntityId child)
    {
        ArgumentNullException.ThrowIfNull(store);

        var current = store.Get<Parentage>(child);
        if (current.IsSuccess)
            return Result<ImmutableArray<ParentLink>>.Success(current.Value.Links);
        if (current.Error?.Code == "entity.component_missing")
            return Result<ImmutableArray<ParentLink>>.Success(
                ImmutableArray<ParentLink>.Empty);
        return Result<ImmutableArray<ParentLink>>.Failure(current.Error!);
    }

    /// <summary>
    /// Children that record this parent, in entity creation order. Scans the
    /// parentage components; honest for modest populations, to be indexed
    /// later if measurements demand it.
    /// </summary>
    public static Result<ImmutableArray<EntityId>> Children(
        EntityStore store, EntityId parent)
    {
        ArgumentNullException.ThrowIfNull(store);

        var builder = ImmutableArray.CreateBuilder<EntityId>();
        foreach (var id in store.With<Parentage>())
        {
            var parentage = store.Get<Parentage>(id);
            if (parentage.IsFailure)
                return Result<ImmutableArray<EntityId>>.Failure(parentage.Error!);
            if (parentage.Value.Links.Any(link => link.Parent == parent))
                builder.Add(id);
        }

        return Result<ImmutableArray<EntityId>>.Success(builder.ToImmutable());
    }

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));
}
