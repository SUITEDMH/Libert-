using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Characters;

/// <summary>
/// Explicit active conflicts between family entities. Conflicts use the same
/// single-storage, symmetric-read model as alliances. Declaration, escalation
/// and resolution are application commands; no automatic AI decision is hidden
/// in these rules.
/// </summary>
public static class Conflicts
{
    /// <summary>Declares a Dispute and stores one link on <paramref name="family"/>.</summary>
    public static Result Declare(
        EntityStore store,
        EntityId family,
        EntityId otherFamily,
        SimulationInstant declaredAt,
        DomainEventDispatcher? events = null,
        SessionId? sessionId = null)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (declaredAt.Ticks < 0)
            return Failure("conflict.invalid_instant",
                "A conflict cannot be declared before simulation zero.");
        if (family == otherFamily)
            return Failure("conflict.self",
                "A family cannot be in conflict with itself.");

        var familyCheck = RequireFamily(store, family);
        if (familyCheck.IsFailure)
            return familyCheck;
        var otherCheck = RequireFamily(store, otherFamily);
        if (otherCheck.IsFailure)
            return otherCheck;

        var allied = Alliances.AreAllied(store, family, otherFamily);
        if (allied.IsFailure)
            return Result.Failure(allied.Error!);
        if (allied.Value)
            return Failure("conflict.allied",
                $"Families '{family}' and '{otherFamily}' are allied; dissolve the alliance first.");

        var own = Links(store, family);
        if (own.IsFailure)
            return Result.Failure(own.Error!);
        var reverse = Links(store, otherFamily);
        if (reverse.IsFailure)
            return Result.Failure(reverse.Error!);
        if (own.Value.Any(link => link.OtherFamily == otherFamily)
            || reverse.Value.Any(link => link.OtherFamily == family))
            return Failure("conflict.exists",
                $"Families '{family}' and '{otherFamily}' already have an active conflict.");

        var updated = own.Value.Add(new FamilyConflictLink(
            otherFamily, FamilyConflictLevel.Dispute, declaredAt));
        var stored = store.Set(family, new FamilyConflicts(updated));
        if (stored.IsFailure)
            return stored;

        events?.Publish(ConflictEvents.Declared(
            family, otherFamily, FamilyConflictLevel.Dispute, declaredAt,
            sessionId ?? SessionId.New()));
        return Result.Success();
    }

    /// <summary>Moves an active conflict one level upward, from either side.</summary>
    public static Result Escalate(
        EntityStore store,
        EntityId family,
        EntityId otherFamily,
        SimulationInstant escalatedAt,
        DomainEventDispatcher? events = null,
        SessionId? sessionId = null)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (escalatedAt.Ticks < 0)
            return Failure("conflict.invalid_instant",
                "A conflict cannot be escalated before simulation zero.");
        if (family == otherFamily)
            return Failure("conflict.self",
                "A family cannot be in conflict with itself.");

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
            return Failure("conflict.missing",
                $"Families '{family}' and '{otherFamily}' have no active conflict.");
        if (ownMatches + reverseMatches != 1)
            return Failure("conflict.ambiguous",
                $"The conflict between '{family}' and '{otherFamily}' is stored more than once.");

        ImmutableArray<FamilyConflictLink> updated;
        FamilyConflictLevel previous;
        FamilyConflictLevel next;
        EntityId storageFamily;
        if (ownMatches == 1)
        {
            var escalation = EscalateLink(own.Value, otherFamily);
            if (escalation.IsFailure)
                return Result.Failure(escalation.Error!);
            updated = escalation.Value.Links;
            previous = escalation.Value.Previous;
            next = escalation.Value.Next;
            storageFamily = family;
        }
        else
        {
            var escalation = EscalateLink(reverse.Value, family);
            if (escalation.IsFailure)
                return Result.Failure(escalation.Error!);
            updated = escalation.Value.Links;
            previous = escalation.Value.Previous;
            next = escalation.Value.Next;
            storageFamily = otherFamily;
        }

        var stored = store.Set(storageFamily, new FamilyConflicts(updated));
        if (stored.IsFailure)
            return stored;
        events?.Publish(ConflictEvents.Escalated(
            family, otherFamily, previous, next, escalatedAt,
            sessionId ?? SessionId.New()));
        return Result.Success();
    }

    /// <summary>Resolves and removes an active conflict, from either side.</summary>
    public static Result Resolve(
        EntityStore store,
        EntityId family,
        EntityId otherFamily,
        SimulationInstant resolvedAt,
        DomainEventDispatcher? events = null,
        SessionId? sessionId = null)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (resolvedAt.Ticks < 0)
            return Failure("conflict.invalid_instant",
                "A conflict cannot be resolved before simulation zero.");
        if (family == otherFamily)
            return Failure("conflict.self",
                "A family cannot be in conflict with itself.");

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
            return Failure("conflict.missing",
                $"Families '{family}' and '{otherFamily}' have no active conflict.");
        if (ownMatches + reverseMatches != 1)
            return Failure("conflict.ambiguous",
                $"The conflict between '{family}' and '{otherFamily}' is stored more than once.");

        Result stored;
        if (ownMatches == 1)
        {
            var remaining = own.Value
                .Where(link => link.OtherFamily != otherFamily)
                .ToImmutableArray();
            stored = store.Set(family, new FamilyConflicts(remaining));
        }
        else
        {
            var remaining = reverse.Value
                .Where(link => link.OtherFamily != family)
                .ToImmutableArray();
            stored = store.Set(otherFamily, new FamilyConflicts(remaining));
        }
        if (stored.IsFailure)
            return stored;

        events?.Publish(ConflictEvents.Resolved(
            family, otherFamily, resolvedAt, sessionId ?? SessionId.New()));
        return Result.Success();
    }

    /// <summary>Whether two families have an active conflict in either direction.</summary>
    public static Result<bool> AreInConflict(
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

    /// <summary>Active conflict partners in family creation order.</summary>
    public static Result<ImmutableArray<EntityId>> ConflictPartners(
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

        var incomingPartners = new HashSet<EntityId>();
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
                incomingPartners.Add(candidate);
                break;
            }
        }

        var partners = ImmutableArray.CreateBuilder<EntityId>();
        foreach (var candidate in families)
        {
            if (candidate != family
                && (ownTargets.Contains(candidate) || incomingPartners.Contains(candidate)))
                partners.Add(candidate);
        }

        return Result<ImmutableArray<EntityId>>.Success(partners.ToImmutable());
    }

    private static Result<Escalation> EscalateLink(
        ImmutableArray<FamilyConflictLink> links, EntityId otherFamily)
    {
        var builder = links.ToBuilder();
        for (var index = 0; index < links.Length; index++)
        {
            var link = links[index];
            if (link.OtherFamily != otherFamily)
                continue;
            if (!Enum.IsDefined(link.Level))
                return Failure<Escalation>("conflict.invalid_level",
                    $"Conflict level '{link.Level}' is not defined.");
            if (link.Level == FamilyConflictLevel.War)
                return Failure<Escalation>("conflict.max_level",
                    "A conflict at War cannot be escalated further.");

            var next = (FamilyConflictLevel)((byte)link.Level + 1);
            builder[index] = link with { Level = next };
            return Result<Escalation>.Success(
                new Escalation(builder.ToImmutable(), link.Level, next));
        }

        return Failure<Escalation>("conflict.missing",
            $"Family '{otherFamily}' has no active conflict.");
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

    private static Result<ImmutableArray<FamilyConflictLink>> Links(
        EntityStore store, EntityId family)
    {
        var current = store.Get<FamilyConflicts>(family);
        if (current.IsSuccess)
        {
            if (current.Value.Links.IsDefault)
                return Result<ImmutableArray<FamilyConflictLink>>.Failure(
                    new Error("family.conflicts_invalid",
                        "The conflict links must be initialized.", ErrorSeverity.Error));
            return Result<ImmutableArray<FamilyConflictLink>>.Success(
                current.Value.Links);
        }
        if (current.Error?.Code == "entity.component_missing")
            return Result<ImmutableArray<FamilyConflictLink>>.Success(
                ImmutableArray<FamilyConflictLink>.Empty);
        return Result<ImmutableArray<FamilyConflictLink>>.Failure(current.Error!);
    }

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));

    private static Result<T> Failure<T>(string code, string message)
        => Result<T>.Failure(new Error(code, message, ErrorSeverity.Error));

    private sealed record Escalation(
        ImmutableArray<FamilyConflictLink> Links,
        FamilyConflictLevel Previous,
        FamilyConflictLevel Next);
}
