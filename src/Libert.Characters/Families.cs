using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Characters;

/// <summary>
/// Creates families and moves characters in and out of them. A family is an
/// entity marked by the <see cref="Family"/> component; only entities that
/// are characters can become members. Membership is replaced as a whole, so
/// captures always see one consistent value.
/// </summary>
public static class Families
{
    /// <summary>Creates a family entity. The name is stored trimmed.</summary>
    public static Result<EntityId> Create(
        EntityStore store, string name,
        ContentId? definitionId = null, int definitionVersion = 0)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (string.IsNullOrWhiteSpace(name))
            return Failure<EntityId>("family.invalid_name",
                "A family needs a non-empty name.");

        var created = store.Create(definitionId, definitionVersion);
        if (created.IsFailure)
            return Result<EntityId>.Failure(created.Error!);

        var id = created.Value;
        var marked = store.Add(id, new Family(name.Trim()));
        if (marked.IsFailure)
        {
            _ = store.Remove(id);
            return Result<EntityId>.Failure(marked.Error!);
        }

        return Result<EntityId>.Success(id);
    }

    /// <summary>
/// Puts a character into a family with a role. Refuses unknown entities,
/// a target that is not a family, a member that is not a character, an
/// undefined role, a character that already belongs to a family, and a second
/// Head. Guardian is family custody, not the ParentKind.Guardian tutelle link.
    /// </summary>
    public static Result Join(
        EntityStore store, EntityId character, EntityId family,
        FamilyRole role = FamilyRole.Member)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (!Enum.IsDefined(role))
            return Failure("family.invalid_role",
                $"'{role}' is not a defined family role.");

        var familyComponent = store.Get<Family>(family);
        if (familyComponent.IsFailure
            && familyComponent.Error?.Code == "entity.component_missing")
            return Failure("family.not_a_family",
                $"Entity '{family}' is not a family.");
        if (familyComponent.IsFailure)
            return Result.Failure(familyComponent.Error!);

        var identity = store.Get<CharacterIdentity>(character);
        if (identity.IsFailure
            && identity.Error?.Code == "entity.component_missing")
            return Failure("family.invalid_member",
                $"Entity '{character}' is not a character.");
        if (identity.IsFailure)
            return Result.Failure(identity.Error!);

        var existing = store.Get<FamilyMembership>(character);
        if (existing.IsSuccess)
            return Failure("family.exists",
                $"Character '{character}' already belongs to a family.");
        if (existing.Error?.Code != "entity.component_missing")
            return Result.Failure(existing.Error!);

        if (role == FamilyRole.Head)
        {
            // Authority has one role per family. Succession demotes the dead
            // head before promoting its heir, so it never needs to bypass this
            // invariant by adding a second Head.
            foreach (var id in store.With<FamilyMembership>())
            {
                var membership = store.Get<FamilyMembership>(id);
                if (membership.IsFailure)
                    return Result.Failure(membership.Error!);
                if (membership.Value.Family == family
                    && membership.Value.Role == FamilyRole.Head)
                    return Failure("family.head_exists",
                        $"Family '{family}' already has a head.");
            }
        }

        return store.Add(character, new FamilyMembership(family, role));
    }

    /// <summary>
    /// Removes the membership of a character. An unknown entity refuses; a
    /// character without a family is `family.not_member`.
    /// </summary>
    public static Result Leave(EntityStore store, EntityId character)
    {
        ArgumentNullException.ThrowIfNull(store);

        var existing = store.Get<FamilyMembership>(character);
        if (existing.IsFailure
            && existing.Error?.Code != "entity.component_missing")
            return Result.Failure(existing.Error!);
        if (existing.IsFailure)
            return Failure("family.not_member",
                $"Character '{character}' belongs to no family.");

        return store.RemoveComponent<FamilyMembership>(character);
    }

    /// <summary>Membership of a character, or `family.not_member`.</summary>
    public static Result<FamilyMembership> Membership(
        EntityStore store, EntityId character)
    {
        ArgumentNullException.ThrowIfNull(store);

        var existing = store.Get<FamilyMembership>(character);
        if (existing.IsSuccess)
            return existing;
        if (existing.Error?.Code == "entity.component_missing")
            return Failure<FamilyMembership>("family.not_member",
                $"Character '{character}' belongs to no family.");
        return Result<FamilyMembership>.Failure(existing.Error!);
    }

    /// <summary>
    /// Members of a family, in entity creation order. A query only: it does
    /// not check that the id really is a family.
    /// </summary>
    public static Result<ImmutableArray<EntityId>> Members(
        EntityStore store, EntityId family)
    {
        ArgumentNullException.ThrowIfNull(store);

        var builder = ImmutableArray.CreateBuilder<EntityId>();
        foreach (var id in store.With<FamilyMembership>())
        {
            var membership = store.Get<FamilyMembership>(id);
            if (membership.IsFailure)
                return Result<ImmutableArray<EntityId>>.Failure(membership.Error!);
            if (membership.Value.Family == family)
                builder.Add(id);
        }

        return Result<ImmutableArray<EntityId>>.Success(builder.ToImmutable());
    }

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));

    private static Result<T> Failure<T>(string code, string message)
        => Result<T>.Failure(new Error(code, message, ErrorSeverity.Error));
}
