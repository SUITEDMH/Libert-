using System.Collections.Immutable;
using System.Numerics;
using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Economy;

/// <summary>
/// Settles a dead character's personal stock without losing or duplicating
/// units. With no testament, a family member's stock goes to the family
/// entity's <see cref="Stock"/>, which is the family patrimony. A testament
/// can instead select eligible people or families and choose equal or weighted
/// shares. Ineligible selected beneficiaries are skipped; if none remains,
/// the family patrimony receives the estate. A character with neither a
/// family nor a testament keeps the legacy no-automatic-transfer behavior.
/// </summary>
public static class Inheritance
{
    /// <summary>
    /// Transfers the complete personal stock once, after the death fact has
    /// been recorded. All stocks are validated and all final values are
    /// computed before the first write; an unexpected write failure rolls back
    /// every touched component. The settlement marker makes retries idempotent.
    /// </summary>
    public static Result SettleOnDeath(
        EntityStore store, EntityId deceased, SimulationInstant occurredAt)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (occurredAt.Ticks < 0)
            return Failure("inheritance.invalid_instant",
                "An inheritance cannot be settled before simulation zero.");
        if (!store.Contains(deceased))
            return Failure("entity.unknown",
                $"Entity '{deceased}' does not exist.");

        var dead = CharacterLife.IsDead(store, deceased);
        if (dead.IsFailure)
            return Result.Failure(dead.Error!);
        if (!dead.Value)
            return Failure("inheritance.not_dead",
                "Death must be recorded before the estate can be settled.");

        var existingSettlement = store.Get<InheritanceSettlement>(deceased);
        if (existingSettlement.IsSuccess)
        {
            return existingSettlement.Value.SettledAt.Ticks < 0
                ? Failure("inheritance.settlement_invalid",
                    "The stored inheritance settlement has a negative date.")
                : Result.Success();
        }
        if (existingSettlement.Error?.Code != "entity.component_missing")
            return Result.Failure(existingSettlement.Error!);

        var planResult = InheritancePlans.Get(store, deceased);
        if (planResult.IsFailure)
            return Result.Failure(planResult.Error!);
        var plan = planResult.Value;

        if (plan is not null)
        {
            foreach (var beneficiary in plan.Beneficiaries)
            {
                if (beneficiary.Recipient == deceased)
                    return Failure("inheritance.self_recipient",
                        "A dead character cannot inherit from themselves.");
            }
        }

        EntityId? family = null;
        List<InheritanceBeneficiary> eligible = [];
        if (plan is not null)
        {
            foreach (var beneficiary in plan.Beneficiaries)
            {
                var eligibility = IsEligible(
                    store, beneficiary.Recipient, occurredAt);
                if (eligibility.IsFailure)
                    return Result.Failure(eligibility.Error!);
                if (eligibility.Value)
                    eligible.Add(beneficiary);
            }
        }

        var useFamilyPatrimony = plan is null || eligible.Count == 0;
        if (useFamilyPatrimony)
        {
            var familyResult = FamilyOf(store, deceased);
            if (familyResult.IsFailure)
                return Result.Failure(familyResult.Error!);
            family = familyResult.Value;

            // Characters outside every family and without a testament retain
            // the old lifecycle behavior: there is no family patrimony to use.
            if (plan is null && family is null)
                return Result.Success();
            if (family is null)
                return Failure("inheritance.no_eligible_recipient",
                    "No selected beneficiary or family patrimony can receive the estate.");
        }

        var sourceResult = ReadStock(store, deceased);
        if (sourceResult.IsFailure)
            return Result.Failure(sourceResult.Error!);
        var source = sourceResult.Value;
        var sourceLines = source is null
            ? ImmutableArray<StockLine>.Empty
            : source.Lines;

        var allocations = new List<Allocation>();
        if (useFamilyPatrimony)
        {
            foreach (var line in sourceLines)
                allocations.Add(new Allocation(family!.Value, line.Resource,
                    line.Quantity));
        }
        else
        {
            foreach (var line in sourceLines)
            {
                var shares = plan!.Mode == InheritanceDistributionMode.Equal
                    ? EqualShares(line.Quantity, eligible.Count)
                    : WeightedShares(line.Quantity, eligible);
                for (var index = 0; index < eligible.Count; index++)
                {
                    if (shares[index] > 0)
                        allocations.Add(new Allocation(
                            eligible[index].Recipient, line.Resource,
                            shares[index]));
                }
            }
        }

        var finalStocks = new Dictionary<EntityId, Stock>();
        if (source is not null && source.Lines.Length > 0)
            finalStocks.Add(deceased, Stock.Empty);

        // Read and validate every destination before constructing any write.
        var destinationLines = new Dictionary<EntityId, List<StockLine>>();
        var destinationIndexes = new Dictionary<EntityId, Dictionary<ContentId, int>>();
        foreach (var allocation in allocations)
        {
            if (allocation.Destination == deceased)
                return Failure("inheritance.invalid_destination",
                    "A deceased character cannot receive their own inheritance.");
            if (destinationLines.ContainsKey(allocation.Destination))
                continue;

            var current = ReadStock(store, allocation.Destination);
            if (current.IsFailure)
                return Result.Failure(current.Error!);
            var lines = current.Value is null
                ? []
                : current.Value.Lines.ToList();
            destinationLines.Add(allocation.Destination, lines);
            destinationIndexes.Add(allocation.Destination, new Dictionary<ContentId, int>());
            for (var index = 0; index < lines.Count; index++)
                destinationIndexes[allocation.Destination].Add(lines[index].Resource, index);
        }

        foreach (var allocation in allocations)
        {
            var lines = destinationLines[allocation.Destination];
            var indexes = destinationIndexes[allocation.Destination];
            if (indexes.TryGetValue(allocation.Resource, out var index))
            {
                var current = lines[index];
                if (current.Quantity > long.MaxValue - allocation.Quantity)
                    return Failure("economy.quantity_overflow",
                        $"'{allocation.Destination}' cannot hold more than {long.MaxValue} of '{allocation.Resource}'.");
                lines[index] = new StockLine(allocation.Resource,
                    current.Quantity + allocation.Quantity);
                continue;
            }

            indexes.Add(allocation.Resource, lines.Count);
            lines.Add(new StockLine(allocation.Resource, allocation.Quantity));
        }

        foreach (var pair in destinationLines)
        {
            var stock = new Stock(pair.Value.ToImmutableArray());
            var validation = Stocks.Validate(stock);
            if (validation.IsFailure)
                return Result.Failure(validation.Error!);
            finalStocks.Add(pair.Key, stock);
        }

        var transaction = new SettlementTransaction(store);
        foreach (var pair in finalStocks)
        {
            var written = transaction.SetStock(pair.Key, pair.Value);
            if (written.IsFailure)
                return Abort(transaction, written);
        }

        var settled = transaction.AddSettlement(deceased,
            new InheritanceSettlement(occurredAt));
        if (settled.IsFailure)
            return Abort(transaction, settled);
        return Result.Success();
    }

    private static long[] EqualShares(long quantity, int count)
    {
        var shares = new long[count];
        var quotient = quantity / count;
        var remainder = quantity % count;
        for (var index = 0; index < count; index++)
            shares[index] = quotient + ((long)index < remainder ? 1 : 0);
        return shares;
    }

    private static long[] WeightedShares(
        long quantity, IReadOnlyList<InheritanceBeneficiary> beneficiaries)
    {
        BigInteger totalWeight = 0;
        foreach (var beneficiary in beneficiaries)
            totalWeight += beneficiary.Weight;

        var bases = new BigInteger[beneficiaries.Count];
        var remainders = new BigInteger[beneficiaries.Count];
        BigInteger allocated = 0;
        for (var index = 0; index < beneficiaries.Count; index++)
        {
            var numerator = (BigInteger)quantity * beneficiaries[index].Weight;
            bases[index] = numerator / totalWeight;
            remainders[index] = numerator % totalWeight;
            allocated += bases[index];
        }

        var shares = new long[beneficiaries.Count];
        for (var index = 0; index < bases.Length; index++)
            shares[index] = (long)bases[index];

        // Largest-remainder rounding conserves every unit. Ties follow the
        // order in which the character selected the beneficiaries.
        var order = Enumerable.Range(0, beneficiaries.Count)
            .OrderByDescending(index => remainders[index])
            .ThenBy(index => index)
            .ToArray();
        var remaining = (int)(quantity - (long)allocated);
        for (var index = 0; index < remaining; index++)
            shares[order[index]]++;
        return shares;
    }

    private static Result<Stock?> ReadStock(EntityStore store, EntityId holder)
    {
        var current = store.Get<Stock>(holder);
        if (current.IsFailure)
        {
            return current.Error?.Code == "entity.component_missing"
                ? Result<Stock?>.Success(null)
                : Result<Stock?>.Failure(current.Error!);
        }

        var validation = Stocks.Validate(current.Value);
        return validation.IsFailure
            ? Result<Stock?>.Failure(validation.Error!)
            : Result<Stock?>.Success(current.Value);
    }

    private static Result<EntityId?> FamilyOf(
        EntityStore store, EntityId character)
    {
        var membership = store.Get<FamilyMembership>(character);
        if (membership.IsFailure)
        {
            return membership.Error?.Code == "entity.component_missing"
                ? Result<EntityId?>.Success(null)
                : Result<EntityId?>.Failure(membership.Error!);
        }

        var family = store.Get<Family>(membership.Value.Family);
        if (family.IsFailure)
        {
            return family.Error?.Code == "entity.component_missing"
                ? Result<EntityId?>.Failure(Error("family.not_a_family",
                    $"Entity '{membership.Value.Family}' is not a family."))
                : Result<EntityId?>.Failure(family.Error!);
        }
        return Result<EntityId?>.Success(membership.Value.Family);
    }

    private static Result<bool> IsEligible(
        EntityStore store, EntityId recipient, SimulationInstant at)
    {
        // A family is a persistent entity rather than a character. It remains
        // an eligible destination without requiring birth, vitality or life
        // components; a missing family is simply ineligible at settlement.
        var family = store.Get<Family>(recipient);
        if (family.IsSuccess)
        {
            return string.IsNullOrWhiteSpace(family.Value.Name)
                ? Result<bool>.Failure(Error("family.name_invalid",
                    $"Family '{recipient}' has an invalid name."))
                : Result<bool>.Success(true);
        }
        if (family.Error?.Code != "entity.component_missing")
        {
            return family.Error?.Code == "entity.unknown"
                ? Result<bool>.Success(false)
                : Result<bool>.Failure(family.Error!);
        }

        var identity = store.Get<CharacterIdentity>(recipient);
        if (identity.IsFailure)
        {
            if (identity.Error?.Code is "entity.unknown"
                or "entity.component_missing")
                return Result<bool>.Success(false);
            return Result<bool>.Failure(identity.Error!);
        }
        if (identity.Value.BornAt.Ticks > at.Ticks)
            return Result<bool>.Success(false);

        var dead = CharacterLife.IsDead(store, recipient);
        if (dead.IsFailure)
            return Result<bool>.Failure(dead.Error!);
        if (dead.Value)
            return Result<bool>.Success(false);

        var vitals = store.Get<VitalAttributes>(recipient);
        if (vitals.IsFailure)
        {
            if (vitals.Error?.Code == "entity.component_missing")
                return Result<bool>.Success(false);
            return Result<bool>.Failure(vitals.Error!);
        }
        if (vitals.Value.Health is < 0 or > VitalAttributes.MaxHealth)
            return Result<bool>.Failure(Error("character.vitals_invalid",
                $"Character '{recipient}' has vitality outside 0..{VitalAttributes.MaxHealth}."));
        return Result<bool>.Success(vitals.Value.Health > 0);
    }

    private static Result Abort(SettlementTransaction transaction, Result failure)
    {
        var rollback = transaction.Rollback();
        return rollback.IsFailure ? rollback : failure;
    }

    private static Result Failure(string code, string message)
        => Result.Failure(Error(code, message));

    private static Error Error(string code, string message)
        => new(code, message, ErrorSeverity.Error);

    private readonly record struct Allocation(
        EntityId Destination, ContentId Resource, long Quantity);

    /// <summary>Captures each touched component before its first write.</summary>
    private sealed class SettlementTransaction
    {
        private readonly EntityStore _store;
        private readonly List<Func<Result>> _undo = [];

        public SettlementTransaction(EntityStore store) => _store = store;

        public Result SetStock(EntityId id, Stock value)
        {
            var captured = Capture<Stock>(id);
            return captured.IsFailure ? captured : _store.Set(id, value);
        }

        public Result AddSettlement(EntityId id, InheritanceSettlement value)
        {
            var captured = Capture<InheritanceSettlement>(id);
            return captured.IsFailure ? captured : _store.Add(id, value);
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

        private Result Capture<T>(EntityId id) where T : IEntityComponent
        {
            var current = _store.Get<T>(id);
            if (current.IsSuccess)
            {
                var previous = current.Value;
                _undo.Add(() => _store.Set(id, previous));
                return Result.Success();
            }
            if (current.Error?.Code != "entity.component_missing")
                return Result.Failure(current.Error!);

            _undo.Add(() =>
            {
                var existing = _store.Get<T>(id);
                if (existing.IsSuccess)
                    return _store.RemoveComponent<T>(id);
                return existing.Error?.Code == "entity.component_missing"
                    ? Result.Success()
                    : Result.Failure(existing.Error!);
            });
            return Result.Success();
        }
    }
}
