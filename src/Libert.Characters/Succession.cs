using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Characters;

/// <summary>
/// Explicit heir designation and the death-driven transfer of family
/// authority, with an automatic descendant fallback. The component and its
/// codec stay in Characters; era systems call this service as a command when
/// a head dies (ARCH-001 §9).
/// </summary>
public static class Succession
{
    /// <summary>History fact recorded on a character when they are designated.</summary>
    public static readonly ContentId HeirDesignatedKind =
        ContentId.Parse("family.heir_designated");

    /// <summary>History fact recorded on both heads when authority changes.</summary>
    public static readonly ContentId HeadChangedKind =
        ContentId.Parse("family.head_changed");

    /// <summary>History fact recorded on the former head when no heir remains.</summary>
    public static readonly ContentId HeadVacantKind =
        ContentId.Parse("family.head_vacant");

    /// <summary>
    /// Designates (or replaces) the heir of a family. The heir must belong to
    /// that family, already be born, be alive, and not be the current head.
    /// No age threshold is imposed. The designation is persisted on the
    /// family and the fact is appended to the heir's life history. A Guardian
    /// may be designated; promotion later replaces that membership role and
    /// never rewrites the distinct ParentKind.Guardian lineage link.
    /// </summary>
    public static Result<FamilySuccession> Designate(
        EntityStore store,
        EntityId family,
        EntityId heir,
        SimulationInstant designatedAt,
        DomainEventDispatcher? events = null,
        SessionId? sessionId = null)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (designatedAt.Ticks < 0)
            return Failure<FamilySuccession>("succession.invalid_instant",
                "A designation cannot be dated before simulation zero.");

        var familyComponent = store.Get<Family>(family);
        if (familyComponent.IsFailure)
            return Result<FamilySuccession>.Failure(familyComponent.Error!);

        var eligibility = EvaluateHeir(store, family, heir, designatedAt);
        if (eligibility.IsFailure)
            return Result<FamilySuccession>.Failure(eligibility.Error!);
        if (eligibility.Value != HeirState.Eligible)
            return Result<FamilySuccession>.Failure(
                EligibilityError(eligibility.Value, heir));

        var head = FindHead(store, family);
        if (head.IsFailure)
            return Result<FamilySuccession>.Failure(head.Error!);
        if (head.Value is { } currentHead && currentHead == heir)
            return Failure<FamilySuccession>("succession.head_already",
                $"Character '{heir}' is already the head of '{family}'.");

        var designation = new FamilySuccession(heir, designatedAt);
        var transaction = new Transaction();
        var stored = transaction.Set(store, family, designation);
        if (stored.IsFailure)
            return Result<FamilySuccession>.Failure(
                Abort(transaction, stored).Error!);

        var fact = transaction.AddHistory(
            store, heir, designatedAt, HeirDesignatedKind);
        if (fact.IsFailure)
            return Result<FamilySuccession>.Failure(
                Abort(transaction, fact).Error!);

        events?.Publish(FamilyEvents.HeirDesignated(
            family, heir, designatedAt, sessionId ?? SessionId.New()));
        return Result<FamilySuccession>.Success(designation);
    }

    /// <summary>
    /// Reads the pending designation, or returns null when the family has no
    /// designated heir. The family itself must exist.
    /// </summary>
    public static Result<FamilySuccession?> Designation(
        EntityStore store, EntityId family)
    {
        ArgumentNullException.ThrowIfNull(store);

        var familyComponent = store.Get<Family>(family);
        if (familyComponent.IsFailure)
            return Result<FamilySuccession?>.Failure(familyComponent.Error!);

        var current = store.Get<FamilySuccession>(family);
        if (current.IsSuccess)
            return Result<FamilySuccession?>.Success(current.Value);
        if (current.Error?.Code == "entity.component_missing")
            return Result<FamilySuccession?>.Success(null);
        return Result<FamilySuccession?>.Failure(current.Error!);
    }

    /// <summary>
    /// Consumes the succession of a family whose head has a recorded death.
    /// The former head becomes a Member. An eligible explicitly designated heir
    /// becomes Head first; otherwise the first eligible descendant is promoted
    /// by degree, birth and creation order. If neither path has an heir, the
    /// family is left without a Head and a vacancy event is emitted. A non-head
    /// death and a second call for an already transferred head are no-ops.
    /// </summary>
    public static Result TransferOnDeath(
        EntityStore store,
        EntityId deceased,
        SimulationInstant occurredAt,
        DomainEventDispatcher? events = null,
        SessionId? sessionId = null)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (occurredAt.Ticks < 0)
            return Failure("succession.invalid_instant",
                "A succession cannot be dated before simulation zero.");

        var membershipResult = store.Get<FamilyMembership>(deceased);
        if (membershipResult.IsFailure)
        {
            if (membershipResult.Error?.Code == "entity.component_missing")
                return Result.Success();
            return Result.Failure(membershipResult.Error!);
        }

        var membership = membershipResult.Value;
        if (membership.Role != FamilyRole.Head)
            return Result.Success();

        var family = membership.Family;
        var familyComponent = store.Get<Family>(family);
        if (familyComponent.IsFailure)
            return Result.Failure(familyComponent.Error!);

        var dead = CharacterLife.IsDead(store, deceased);
        if (dead.IsFailure)
            return Result.Failure(dead.Error!);
        if (!dead.Value)
            return Failure("succession.head_alive",
                $"Character '{deceased}' is still alive; death must be recorded first.");

        // A crafted save with two heads is not silently resolved by choosing
        // one. The explicit error keeps the authority invariant visible.
        var otherHead = FindHead(store, family, exclude: deceased);
        if (otherHead.IsFailure)
            return Result.Failure(otherHead.Error!);
        if (otherHead.Value is not null)
            return Failure("family.multiple_heads",
                $"Family '{family}' has more than one head.");

        var designationResult = store.Get<FamilySuccession>(family);
        FamilySuccession? designation = null;
        if (designationResult.IsSuccess)
            designation = designationResult.Value;
        else if (designationResult.Error?.Code != "entity.component_missing")
            return Result.Failure(designationResult.Error!);

        var hasHeir = false;
        var newHead = default(EntityId);
        var newHeadMembership = default(FamilyMembership);
        if (designation is not null && designation.Heir != deceased)
        {
            var eligibility = EvaluateHeir(
                store, family, designation.Heir, occurredAt);
            if (eligibility.IsFailure)
                return Result.Failure(eligibility.Error!);

            if (eligibility.Value == HeirState.Eligible)
            {
                var candidate = store.Get<FamilyMembership>(designation.Heir);
                if (candidate.IsFailure)
                    return Result.Failure(candidate.Error!);
                if (candidate.Value.Role == FamilyRole.Head)
                    return Failure("family.head_exists",
                        $"Family '{family}' already has a head.");

                hasHeir = true;
                newHead = designation.Heir;
                newHeadMembership = candidate.Value;
            }
            // An unknown, departed, unborn, dying or dead designated heir is
            // no longer eligible. The descendant fallback below still applies.
        }

        if (!hasHeir)
        {
            var descendant = FindDescendant(
                store, family, deceased, occurredAt);
            if (descendant.IsFailure)
                return Result.Failure(descendant.Error!);
            if (descendant.Value is { } candidateId)
            {
                var candidate = store.Get<FamilyMembership>(candidateId);
                if (candidate.IsFailure)
                    return Result.Failure(candidate.Error!);
                if (candidate.Value.Role == FamilyRole.Head)
                    return Failure("family.head_exists",
                        $"Family '{family}' already has a head.");

                hasHeir = true;
                newHead = candidateId;
                newHeadMembership = candidate.Value;
            }
        }

        var transaction = new Transaction();
        var demoted = transaction.Set(store, deceased,
            membership with { Role = FamilyRole.Member });
        if (demoted.IsFailure)
            return Abort(transaction, demoted);

        if (hasHeir)
        {
            var promoted = transaction.Set(store, newHead,
                newHeadMembership with { Role = FamilyRole.Head });
            if (promoted.IsFailure)
                return Abort(transaction, promoted);

            var removed = transaction.Remove<FamilySuccession>(store, family);
            if (removed.IsFailure)
                return Abort(transaction, removed);

            var formerFact = transaction.AddHistory(
                store, deceased, occurredAt, HeadChangedKind);
            if (formerFact.IsFailure)
                return Abort(transaction, formerFact);
            var newFact = transaction.AddHistory(
                store, newHead, occurredAt, HeadChangedKind);
            if (newFact.IsFailure)
                return Abort(transaction, newFact);

            events?.Publish(FamilyEvents.HeadChanged(
                family, deceased, newHead, occurredAt,
                sessionId ?? SessionId.New()));
            return Result.Success();
        }

        var vacancyRemoval = transaction.Remove<FamilySuccession>(store, family);
        if (vacancyRemoval.IsFailure)
            return Abort(transaction, vacancyRemoval);
        var vacancyFact = transaction.AddHistory(
            store, deceased, occurredAt, HeadVacantKind);
        if (vacancyFact.IsFailure)
            return Abort(transaction, vacancyFact);

        events?.Publish(FamilyEvents.HeadVacant(
            family, deceased, occurredAt, sessionId ?? SessionId.New()));
        return Result.Success();
    }

    /// <summary>
    /// Finds the first eligible descendant of a deceased head. Breadth-first
    /// traversal makes direct children precede more remote descendants; within
    /// one degree, birth and then entity creation order provide a stable tie
    /// break. Ineligible intermediate characters do not hide their descendants.
    /// </summary>
    private static Result<EntityId?> FindDescendant(
        EntityStore store,
        EntityId family,
        EntityId deceased,
        SimulationInstant at)
    {
        var childrenResult = DescendantsByParent(store);
        if (childrenResult.IsFailure)
            return Result<EntityId?>.Failure(childrenResult.Error!);
        var children = childrenResult.Value;

        var creationOrder = new Dictionary<EntityId, int>();
        var index = 0;
        foreach (var id in store.All())
            creationOrder.Add(id, index++);

        // The first discovery is the shortest degree. The visited set also
        // bounds traversal if a crafted save contains a parentage cycle; the
        // deceased head is never considered as its own successor.
        var visited = new HashSet<EntityId> { deceased };
        var level = new List<EntityId> { deceased };
        while (level.Count > 0)
        {
            var nextLevel = new List<EntityId>();
            var candidates = new List<EntityId>();
            foreach (var parent in level)
            {
                if (!children.TryGetValue(parent, out var offspring))
                    continue;
                foreach (var child in offspring)
                {
                    if (!visited.Add(child))
                        continue;
                    nextLevel.Add(child);
                    candidates.Add(child);
                }
            }

            EntityId? best = null;
            var bestBirth = 0L;
            var bestCreationOrder = int.MaxValue;
            foreach (var candidate in candidates)
            {
                var eligibility = EvaluateHeir(store, family, candidate, at);
                if (eligibility.IsFailure)
                    return Result<EntityId?>.Failure(eligibility.Error!);
                if (eligibility.Value != HeirState.Eligible)
                    continue;

                var identity = store.Get<CharacterIdentity>(candidate);
                if (identity.IsFailure)
                    return Result<EntityId?>.Failure(identity.Error!);
                var order = creationOrder[candidate];
                if (best is null
                    || identity.Value.BornAt.Ticks < bestBirth
                    || (identity.Value.BornAt.Ticks == bestBirth
                        && order < bestCreationOrder))
                {
                    best = candidate;
                    bestBirth = identity.Value.BornAt.Ticks;
                    bestCreationOrder = order;
                }
            }

            if (best is not null)
                return Result<EntityId?>.Success(best);
            level = nextLevel;
        }

        return Result<EntityId?>.Success(null);
    }

    /// <summary>
    /// Builds the descendant edges used by succession. Only biological and
    /// adoptive parentage count; Guardian remains a distinct tutelle link.
    /// Malformed restored components are refused rather than silently interpreted.
    /// </summary>
    private static Result<Dictionary<EntityId, List<EntityId>>> DescendantsByParent(
        EntityStore store)
    {
        var children = new Dictionary<EntityId, List<EntityId>>();
        foreach (var child in store.With<Parentage>())
        {
            var current = store.Get<Parentage>(child);
            if (current.IsFailure)
                return Result<Dictionary<EntityId, List<EntityId>>>.Failure(
                    current.Error!);
            if (current.Value.Links.IsDefault)
                return Result<Dictionary<EntityId, List<EntityId>>>.Failure(
                    new Error("character.parentage_invalid",
                        "The parent links must be initialized.", ErrorSeverity.Error));

            var seenParents = new HashSet<EntityId>();
            foreach (var link in current.Value.Links)
            {
                if (link.Parent.IsEmpty
                    || !Enum.IsDefined(link.Kind)
                    || !seenParents.Add(link.Parent))
                    return Result<Dictionary<EntityId, List<EntityId>>>.Failure(
                        new Error("character.parentage_invalid",
                            "The parentage contains an invalid or duplicate link.",
                            ErrorSeverity.Error));
                if (link.Kind is not (ParentKind.Biological or ParentKind.Adoptive))
                    continue;

                if (!children.TryGetValue(link.Parent, out var offspring))
                {
                    offspring = [];
                    children.Add(link.Parent, offspring);
                }
                offspring.Add(child);
            }
        }

        return Result<Dictionary<EntityId, List<EntityId>>>.Success(children);
    }

    private static Result<HeirState> EvaluateHeir(
        EntityStore store,
        EntityId family,
        EntityId candidate,
        SimulationInstant at)
    {
        var identity = store.Get<CharacterIdentity>(candidate);
        if (identity.IsFailure)
        {
            if (identity.Error?.Code == "entity.unknown")
                return Result<HeirState>.Success(HeirState.Unknown);
            if (identity.Error?.Code == "entity.component_missing")
                return Result<HeirState>.Success(HeirState.NotCharacter);
            return Result<HeirState>.Failure(identity.Error!);
        }

        var membership = store.Get<FamilyMembership>(candidate);
        if (membership.IsFailure)
        {
            if (membership.Error?.Code == "entity.unknown")
                return Result<HeirState>.Success(HeirState.Unknown);
            if (membership.Error?.Code == "entity.component_missing")
                return Result<HeirState>.Success(HeirState.NotMember);
            return Result<HeirState>.Failure(membership.Error!);
        }
        if (membership.Value.Family != family)
            return Result<HeirState>.Success(HeirState.OtherFamily);

        if (identity.Value.BornAt.Ticks > at.Ticks)
            return Result<HeirState>.Success(HeirState.NotBorn);

        var dead = CharacterLife.IsDead(store, candidate);
        if (dead.IsFailure)
            return Result<HeirState>.Failure(dead.Error!);
        if (dead.Value)
            return Result<HeirState>.Success(HeirState.Dead);

        var vitals = store.Get<VitalAttributes>(candidate);
        if (vitals.IsFailure)
        {
            if (vitals.Error?.Code == "entity.component_missing")
                return Result<HeirState>.Success(HeirState.NotAlive);
            return Result<HeirState>.Failure(vitals.Error!);
        }
        if (vitals.Value.Health <= 0)
            return Result<HeirState>.Success(HeirState.NotAlive);

        return Result<HeirState>.Success(HeirState.Eligible);
    }

    private static Error EligibilityError(HeirState state, EntityId candidate)
    {
        return state switch
        {
            HeirState.Unknown => new Error("entity.unknown",
                $"Entity '{candidate}' does not exist.", ErrorSeverity.Error),
            HeirState.NotCharacter => new Error("succession.not_a_character",
                $"Entity '{candidate}' is not a character.", ErrorSeverity.Error),
            HeirState.NotMember or HeirState.OtherFamily => new Error(
                "succession.not_member",
                $"Character '{candidate}' does not belong to this family.",
                ErrorSeverity.Error),
            HeirState.NotBorn => new Error("succession.not_born",
                $"Character '{candidate}' is not born at the designation date.",
                ErrorSeverity.Error),
            HeirState.Dead => new Error("succession.dead_heir",
                $"Character '{candidate}' has a recorded death.", ErrorSeverity.Error),
            HeirState.NotAlive => new Error("succession.not_alive",
                $"Character '{candidate}' is dying or has no vitality.",
                ErrorSeverity.Error),
            _ => new Error("succession.invalid_heir",
                $"Character '{candidate}' cannot be designated.", ErrorSeverity.Error),
        };
    }

    private static Result<EntityId?> FindHead(
        EntityStore store, EntityId family, EntityId? exclude = null)
    {
        EntityId? head = null;
        foreach (var id in store.With<FamilyMembership>())
        {
            var membership = store.Get<FamilyMembership>(id);
            if (membership.IsFailure)
                return Result<EntityId?>.Failure(membership.Error!);
            if (membership.Value.Family != family
                || membership.Value.Role != FamilyRole.Head
                || (exclude is { } excluded && id == excluded))
                continue;
            if (head is not null)
                return Result<EntityId?>.Failure(new Error(
                    "family.multiple_heads",
                    $"Family '{family}' has more than one head.",
                    ErrorSeverity.Error));
            head = id;
        }

        return Result<EntityId?>.Success(head);
    }

    private static Result Abort(Transaction transaction, Result failure)
    {
        var rollback = transaction.Rollback();
        return rollback.IsFailure ? rollback : failure;
    }

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));

    private static Result<T> Failure<T>(string code, string message)
        => Result<T>.Failure(new Error(code, message, ErrorSeverity.Error));

    private enum HeirState : byte
    {
        Eligible,
        Unknown,
        NotCharacter,
        NotMember,
        OtherFamily,
        NotBorn,
        Dead,
        NotAlive,
    }

    /// <summary>
    /// Captures each touched component before its first write. Undo actions
    /// run in reverse order, so a refused history fact cannot leave a half
    /// transferred family behind.
    /// </summary>
    private sealed class Transaction
    {
        private readonly List<Func<Result>> _undo = [];

        public Result Set<T>(
            EntityStore store, EntityId id, T value)
            where T : IEntityComponent
        {
            var captured = Capture<T>(store, id);
            if (captured.IsFailure)
                return captured;
            return store.Set(id, value);
        }

        public Result Remove<T>(EntityStore store, EntityId id)
            where T : IEntityComponent
        {
            var captured = Capture<T>(store, id);
            if (captured.IsFailure)
                return captured;

            var removed = store.RemoveComponent<T>(id);
            return removed.IsFailure
                && removed.Error?.Code == "entity.component_missing"
                ? Result.Success()
                : removed;
        }

        public Result AddHistory(
            EntityStore store, EntityId id, SimulationInstant when, ContentId kind)
        {
            var captured = Capture<LifeHistory>(store, id);
            if (captured.IsFailure)
                return captured;
            return History.Add(store, id, when, kind);
        }

        public Result Rollback()
        {
            Result? failure = null;
            for (var index = _undo.Count - 1; index >= 0; index--)
            {
                var result = _undo[index]();
                if (result.IsFailure && failure is null)
                    failure = result;
            }
            _undo.Clear();
            return failure ?? Result.Success();
        }

        private Result Capture<T>(EntityStore store, EntityId id)
            where T : IEntityComponent
        {
            var current = store.Get<T>(id);
            if (current.IsSuccess)
            {
                var previous = current.Value;
                _undo.Add(() => store.Set(id, previous));
                return Result.Success();
            }

            if (current.Error?.Code != "entity.component_missing")
                return Result.Failure(current.Error!);

            _undo.Add(() =>
            {
                var existing = store.Get<T>(id);
                if (existing.IsSuccess)
                    return store.RemoveComponent<T>(id);
                return existing.Error?.Code == "entity.component_missing"
                    ? Result.Success()
                    : Result.Failure(existing.Error!);
            });
            return Result.Success();
        }
    }
}
