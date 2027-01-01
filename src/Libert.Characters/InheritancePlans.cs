using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Characters;

/// <summary>
/// Writes and reads a character's testament. A plan can be replaced while the
/// owner is alive. Recipients must be living, born characters or existing
/// families at the date of the designation; eligibility is checked again when
/// the estate is settled.
/// </summary>
public static class InheritancePlans
{
    /// <summary>Stores an equal-share plan with the selected recipients.</summary>
    public static Result<InheritancePlan> SetEqual(
        EntityStore store,
        EntityId owner,
        IReadOnlyList<EntityId> recipients,
        SimulationInstant designatedAt)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (recipients is null)
            return Failure<InheritancePlan>("inheritance.empty_plan",
                "An inheritance plan needs at least one recipient.");

        var beneficiaries = new InheritanceBeneficiary[recipients.Count];
        for (var index = 0; index < recipients.Count; index++)
            beneficiaries[index] = new InheritanceBeneficiary(recipients[index], 1);

        return Set(store, owner,
            new InheritancePlan(beneficiaries.ToImmutableArray(),
                InheritanceDistributionMode.Equal), designatedAt);
    }

    /// <summary>Stores a weighted plan; every weight must be strictly positive.</summary>
    public static Result<InheritancePlan> SetWeighted(
        EntityStore store,
        EntityId owner,
        IReadOnlyList<InheritanceBeneficiary> beneficiaries,
        SimulationInstant designatedAt)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (beneficiaries is null)
            return Failure<InheritancePlan>("inheritance.empty_plan",
                "An inheritance plan needs at least one recipient.");

        return Set(store, owner,
            new InheritancePlan(beneficiaries.ToImmutableArray(),
                InheritanceDistributionMode.Weighted), designatedAt);
    }

    /// <summary>Reads the plan, or null when the default family rule applies.</summary>
    public static Result<InheritancePlan?> Get(
        EntityStore store, EntityId owner)
    {
        ArgumentNullException.ThrowIfNull(store);
        var current = store.Get<InheritancePlan>(owner);
        if (current.IsFailure)
        {
            return current.Error?.Code == "entity.component_missing"
                ? Result<InheritancePlan?>.Success(null)
                : Result<InheritancePlan?>.Failure(current.Error!);
        }

        var validation = ValidateStructure(current.Value);
        return validation.IsFailure
            ? Result<InheritancePlan?>.Failure(validation.Error!)
            : Result<InheritancePlan?>.Success(current.Value);
    }

    /// <summary>Removes a plan so the default family rule applies again.</summary>
    public static Result Clear(EntityStore store, EntityId owner)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!store.Contains(owner))
            return Failure("entity.unknown",
                $"Entity '{owner}' does not exist.");

        var removed = store.RemoveComponent<InheritancePlan>(owner);
        return removed.IsFailure
            && removed.Error?.Code == "entity.component_missing"
            ? Result.Success()
            : removed;
    }

    /// <summary>
    /// Validates the persisted shape without checking whether recipients are
    /// still alive. Settlement performs that second eligibility check.
    /// </summary>
    public static Result ValidateStructure(InheritancePlan plan)
    {
        if (plan.Beneficiaries.IsDefaultOrEmpty)
            return Failure("inheritance.empty_plan",
                "An inheritance plan needs at least one recipient.");
        if (!Enum.IsDefined(plan.Mode))
            return Failure("inheritance.invalid_mode",
                "The inheritance distribution mode is unknown.");

        var seen = new HashSet<EntityId>();
        foreach (var beneficiary in plan.Beneficiaries)
        {
            if (beneficiary.Recipient.IsEmpty)
                return Failure("inheritance.plan_invalid",
                    "An inheritance beneficiary needs a valid entity id.");
            if (!seen.Add(beneficiary.Recipient))
                return Failure("inheritance.duplicate_recipient",
                    $"Character '{beneficiary.Recipient}' is selected more than once.");
            if (plan.Mode == InheritanceDistributionMode.Equal
                && beneficiary.Weight != 1)
                return Failure("inheritance.invalid_weight",
                    "Equal-share beneficiaries must have weight one.");
            if (plan.Mode == InheritanceDistributionMode.Weighted
                && beneficiary.Weight < 1)
                return Failure("inheritance.invalid_weight",
                    "Weighted inheritance needs strictly positive weights.");
        }

        return Result.Success();
    }

    private static Result<InheritancePlan> Set(
        EntityStore store,
        EntityId owner,
        InheritancePlan plan,
        SimulationInstant designatedAt)
    {
        if (designatedAt.Ticks < 0)
            return Failure<InheritancePlan>("inheritance.invalid_instant",
                "An inheritance plan cannot be dated before simulation zero.");

        var structure = ValidateStructure(plan);
        if (structure.IsFailure)
            return Result<InheritancePlan>.Failure(structure.Error!);

        var ownerCheck = CheckCharacter(store, owner, designatedAt);
        if (ownerCheck.IsFailure)
            return Result<InheritancePlan>.Failure(ownerCheck.Error!);

        var seen = new HashSet<EntityId>();
        foreach (var beneficiary in plan.Beneficiaries)
        {
            if (beneficiary.Recipient == owner)
                return Failure<InheritancePlan>("inheritance.self_recipient",
                    "A character cannot be a beneficiary of their own estate.");
            if (!seen.Add(beneficiary.Recipient))
                return Failure<InheritancePlan>("inheritance.duplicate_recipient",
                    $"Character '{beneficiary.Recipient}' is selected more than once.");

            var recipientCheck = CheckRecipient(
                store, beneficiary.Recipient, designatedAt);
            if (recipientCheck.IsFailure)
                return Result<InheritancePlan>.Failure(recipientCheck.Error!);
        }

        var stored = store.Set(owner, plan);
        return stored.IsSuccess
            ? Result<InheritancePlan>.Success(plan)
            : Result<InheritancePlan>.Failure(stored.Error!);
    }

    private static Result CheckRecipient(
        EntityStore store, EntityId recipient, SimulationInstant at)
    {
        // Families are valid testament beneficiaries in their own right. They
        // do not have character birth, vitality or death components.
        var family = store.Get<Family>(recipient);
        if (family.IsSuccess)
        {
            return string.IsNullOrWhiteSpace(family.Value.Name)
                ? Failure("family.name_invalid",
                    $"Family '{recipient}' has an invalid name.")
                : Result.Success();
        }
        if (family.Error?.Code != "entity.component_missing")
            return Result.Failure(family.Error!);
        return CheckCharacter(store, recipient, at);
    }

    private static Result CheckCharacter(
        EntityStore store, EntityId character, SimulationInstant at)
    {
        var identity = store.Get<CharacterIdentity>(character);
        if (identity.IsFailure)
        {
            if (identity.Error?.Code == "entity.unknown")
                return Failure("entity.unknown",
                    $"Entity '{character}' does not exist.");
            if (identity.Error?.Code == "entity.component_missing")
                return Failure("inheritance.not_a_character",
                    $"Entity '{character}' is not a character.");
            return Result.Failure(identity.Error!);
        }

        if (identity.Value.BornAt.Ticks > at.Ticks)
            return Failure("inheritance.not_born",
                $"Character '{character}' is not born at {at.Ticks}.");

        var dead = CharacterLife.IsDead(store, character);
        if (dead.IsFailure)
            return Result.Failure(dead.Error!);
        if (dead.Value)
            return Failure("inheritance.dead_character",
                $"Character '{character}' has a recorded death.");

        var vitals = store.Get<VitalAttributes>(character);
        if (vitals.IsFailure)
        {
            if (vitals.Error?.Code == "entity.component_missing")
                return Failure("inheritance.not_alive",
                    $"Character '{character}' has no living vitality.");
            return Result.Failure(vitals.Error!);
        }
        if (vitals.Value.Health is < 0 or > VitalAttributes.MaxHealth)
            return Failure("character.vitals_invalid",
                $"Character '{character}' has vitality outside 0..{VitalAttributes.MaxHealth}.");
        return vitals.Value.Health > 0
            ? Result.Success()
            : Failure("inheritance.not_alive",
                $"Character '{character}' is dying or has no vitality.");
    }

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));

    private static Result<T> Failure<T>(string code, string message)
        => Result<T>.Failure(new Error(code, message, ErrorSeverity.Error));
}
