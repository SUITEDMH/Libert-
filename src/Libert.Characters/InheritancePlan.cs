using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;

namespace Libert.Characters;

/// <summary>How a character's personal stock is shared after death.</summary>
public enum InheritanceDistributionMode : byte
{
    /// <summary>Equal parts among the eligible selected people or families.</summary>
    Equal = 0,

    /// <summary>Positive weights; each eligible beneficiary receives a proportional part.</summary>
    Weighted = 1,
}

/// <summary>A selected beneficiary and the weight used in weighted mode.</summary>
public readonly record struct InheritanceBeneficiary(
    EntityId Recipient, long Weight);

/// <summary>
/// Persistent testament of one character. An absent component means the
/// default rule: the personal stock goes to the family patrimony. The plan
/// contains beneficiaries only; it does not move any resource by itself.
/// </summary>
public sealed record InheritancePlan(
    ImmutableArray<InheritanceBeneficiary> Beneficiaries,
    InheritanceDistributionMode Mode) : IEntityComponent;
