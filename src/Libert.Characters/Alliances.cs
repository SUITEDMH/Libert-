using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Characters;

/// <summary>
/// Explicit mutual alliances between family entities. A link is stored once,
/// on the family that forms it; reads check both storage directions so the
/// alliance has the same meaning for both families. No simulation system is
/// needed: forming and dissolving are application commands.
/// </summary>
public static class Alliances
{
    /// <summary>Forms an alliance and stores one link on <paramref name="family"/>.</summary>
    public static Result Form(
        EntityStore store,
        EntityId family,
        EntityId otherFamily,
        SimulationInstant formedAt,
        DomainEventDispatcher? events = null,
        SessionId? sessionId = null)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (formedAt.Ticks < 0)
            return Failure("alliance.invalid_instant",
                "An alliance cannot be formed before simulation zero.");
        if (family == otherFamily)
            return Failure("alliance.self",
                "A family cannot ally with itself.");

        var familyCheck = RequireFamily(store, family);
        if (familyCheck.IsFailure)
            return familyCheck;
        var otherCheck = RequireFamily(store, otherFamily);
        if (otherCheck.IsFailure)
            return otherCheck;

        var conflict = Conflicts.AreInConflict(store, family, otherFamily);
        if (conflict.IsFailure)
            return Result.Failure(conflict.Error!);
        if (conflict.Value)
            return Failure("alliance.conflict",
                $"Families '{family}' and '{otherFamily}' have an active conflict; resolve it first.");

        var own = Links(store, family);
        if (own.IsFailure)
            return Result.Failure(own.Error!);
        var reverse = Links(store, otherFamily);
        if (reverse.IsFailure)
            return Result.Failure(reverse.Error!);

        if (own.Value.Any(link => link.OtherFamily == otherFamily)
            || reverse.Value.Any(link => link.OtherFamily == family))
            return Failure("alliance.exists",
                $"Families '{family}' and '{otherFamily}' are already allied.");

        var updated = own.Value.Add(
            new FamilyAllianceLink(otherFamily, formedAt));
        var stored = store.Set(family, new FamilyAlliances(updated));
        if (stored.IsFailure)
            return stored;

        events?.Publish(AllianceEvents.Formed(
            family, otherFamily, formedAt, sessionId ?? SessionId.New()));
        return Result.Success();
    }

    /// <summary>
    /// Dissolves an existing alliance. If a crafted save contains both storage
    /// directions, the command refuses the ambiguity instead of choosing one.
    /// </summary>
    public static Result Dissolve(
        EntityStore store,
        EntityId family,
        EntityId otherFamily,
        SimulationInstant dissolvedAt,
        DomainEventDispatcher? events = null,
        SessionId? sessionId = null)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (dissolvedAt.Ticks < 0)
            return Failure("alliance.invalid_instant",
                "An alliance cannot be dissolved before simulation zero.");
        if (family == otherFamily)
            return Failure("alliance.self",
                "A family cannot ally with itself.");

        var familyCheck = RequireFamily(store, family);
        if (familyCheck.IsFailure)
            return familyCheck;
        var otherCheck = RequireFamily(store, otherFamily);
        if (otherCheck.IsFailure)
            return otherCheck;

        var own = Links(store, family);
        if (own.IsFailure)
            return Result.Failure(own.Error!);
        var reverse = Links(store, otherFamily);
        if (reverse.IsFailure)
            return Result.Failure(reverse.Error!);

        var ownMatches = own.Value.Count(link => link.OtherFamily == otherFamily);
        var reverseMatches = reverse.Value.Count(link => link.OtherFamily == family);
        if (ownMatches + reverseMatches == 0)
            return Failure("alliance.missing",
                $"Families '{family}' and '{otherFamily}' are not allied.");
        if (ownMatches + reverseMatches != 1)
            return Failure("alliance.ambiguous",
                $"The alliance between '{family}' and '{otherFamily}' is stored more than once.");

        Result stored;
        if (ownMatches == 1)
        {
            var remaining = own.Value
                .Where(link => link.OtherFamily != otherFamily)
                .ToImmutableArray();
            stored = store.Set(family, new FamilyAlliances(remaining));
        }
        else
        {
            var remaining = reverse.Value
                .Where(link => link.OtherFamily != family)
                .ToImmutableArray();
            stored = store.Set(otherFamily, new FamilyAlliances(remaining));
        }
        if (stored.IsFailure)
            return stored;

        events?.Publish(AllianceEvents.Dissolved(
            family, otherFamily, dissolvedAt, sessionId ?? SessionId.New()));
        return Result.Success();
    }

    /// <summary>Whether two families are allied in either storage direction.</summary>
    public static Result<bool> AreAllied(
        EntityStore store, EntityId family, EntityId otherFamily)
    {
        ArgumentNullException.ThrowIfNull(store);

        var familyCheck = RequireFamily(store, family);
        if (familyCheck.IsFailure)
            return Result<bool>.Failure(familyCheck.Error!);
        var otherCheck = RequireFamily(store, otherFamily);
        if (otherCheck.IsFailure)
            return Result<bool>.Failure(otherCheck.Error!);
        if (family == otherFamily)
            return Result<bool>.Success(false);

        var own = Links(store, family);
        if (own.IsFailure)
            return Result<bool>.Failure(own.Error!);
        if (own.Value.Any(link => link.OtherFamily == otherFamily))
            return Result<bool>.Success(true);

        var reverse = Links(store, otherFamily);
        if (reverse.IsFailure)
            return Result<bool>.Failure(reverse.Error!);
        return Result<bool>.Success(
            reverse.Value.Any(link => link.OtherFamily == family));
    }

    /// <summary>
    /// All allies of a family in family creation order. Duplicate storage
    /// directions are returned once.
    /// </summary>
    public static Result<ImmutableArray<EntityId>> Allies(
        EntityStore store, EntityId family)
    {
        ArgumentNullException.ThrowIfNull(store);

        var familyCheck = RequireFamily(store, family);
        if (familyCheck.IsFailure)
            return Result<ImmutableArray<EntityId>>.Failure(familyCheck.Error!);
        var own = Links(store, family);
        if (own.IsFailure)
            return Result<ImmutableArray<EntityId>>.Failure(own.Error!);

        var families = store.With<Family>();
        var ownTargets = new HashSet<EntityId>(own.Value.Length);
        foreach (var link in own.Value)
            ownTargets.Add(link.OtherFamily);

        // Read each incoming component once instead of scanning every link
        // list again for every candidate. The second pass keeps creation order.
        var incomingAllies = new HashSet<EntityId>();
        foreach (var candidate in families)
        {
            if (candidate == family)
                continue;
            var incoming = Links(store, candidate);
            if (incoming.IsFailure)
                return Result<ImmutableArray<EntityId>>.Failure(incoming.Error!);
            foreach (var link in incoming.Value)
            {
                if (link.OtherFamily != family)
                    continue;
                incomingAllies.Add(candidate);
                break;
            }
        }

        var allies = ImmutableArray.CreateBuilder<EntityId>();
        foreach (var candidate in families)
        {
            if (candidate != family
                && (ownTargets.Contains(candidate) || incomingAllies.Contains(candidate)))
                allies.Add(candidate);
        }

        return Result<ImmutableArray<EntityId>>.Success(allies.ToImmutable());
    }

    private static Result RequireFamily(EntityStore store, EntityId family)
    {
        var component = store.Get<Family>(family);
        if (component.IsSuccess)
            return Result.Success();
        if (component.Error?.Code == "entity.component_missing")
            return Failure("family.not_a_family",
                $"Entity '{family}' is not a family.");
        return Result.Failure(component.Error!);
    }

    private static Result<ImmutableArray<FamilyAllianceLink>> Links(
        EntityStore store, EntityId family)
    {
        var current = store.Get<FamilyAlliances>(family);
        if (current.IsSuccess)
        {
            if (current.Value.Links.IsDefault)
                return Result<ImmutableArray<FamilyAllianceLink>>.Failure(
                    new Error("family.alliances_invalid",
                        "The alliance links must be initialized.", ErrorSeverity.Error));
            return Result<ImmutableArray<FamilyAllianceLink>>.Success(
                current.Value.Links);
        }
        if (current.Error?.Code == "entity.component_missing")
            return Result<ImmutableArray<FamilyAllianceLink>>.Success(
                ImmutableArray<FamilyAllianceLink>.Empty);
        return Result<ImmutableArray<FamilyAllianceLink>>.Failure(current.Error!);
    }

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));
}
