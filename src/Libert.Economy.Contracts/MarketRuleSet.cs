using System.Collections.Immutable;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Economy;

// These records are shared data contracts, kept in Libert.Economy.Contracts so
// Content can validate them without referencing the runtime Economy assembly.

/// <summary>Base barter value and contextual modifiers of one resource.</summary>
public sealed record MarketResourceRule(
    decimal BaseRatio,
    ImmutableDictionary<string, decimal> SeasonFactors,
    ImmutableDictionary<string, decimal> EventFactors)
{
    public Result Validate()
    {
        if (BaseRatio <= 0)
            return Failure("The base barter ratio must be strictly positive.");
        if (SeasonFactors is null || EventFactors is null)
            return Failure("The modifier tables must be initialized.");

        foreach (var pair in SeasonFactors!)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) || pair.Value <= 0)
                return Failure("Season modifiers need a name and a positive value.");
        }
        foreach (var pair in EventFactors!)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) || pair.Value <= 0)
                return Failure("Event modifiers need a name and a positive value.");
        }
        return Result.Success();
    }

    private static Result Failure(string message)
        => Result.Failure(new Error(
            "economy.market_rules_invalid", message, ErrorSeverity.Error));
}

/// <summary>Validated, era-scoped rules for global demand and barter prices.</summary>
public sealed record MarketRuleSet(
    ContentId Era,
    ContentId ReferenceResource,
    ImmutableDictionary<ContentId, MarketResourceRule> Resources,
    long DemandBase,
    long DemandMin,
    long DemandMax,
    decimal DemandFactorMin,
    decimal DemandFactorMax,
    decimal PriceFactorMin,
    decimal PriceFactorMax)
{
    public Result Validate()
    {
        if (!IsValidId(Era))
            return Failure("The era id is invalid.");
        if (!IsValidId(ReferenceResource))
            return Failure("The reference resource id is invalid.");
        if (Resources is null || Resources.Count == 0)
            return Failure("At least one market resource is required.");
        if (DemandMin < 1 || DemandMax < DemandMin
            || DemandBase < DemandMin || DemandBase > DemandMax)
            return Failure("Demand bounds must be positive and contain the base value.");
        if (DemandFactorMin <= 0 || DemandFactorMax < DemandFactorMin
            || PriceFactorMin <= 0 || PriceFactorMax < PriceFactorMin)
            return Failure("Multiplier bounds must be positive and ordered.");
        if (!Resources!.TryGetValue(ReferenceResource, out var reference)
            || reference is null || reference.BaseRatio != 1m)
            return Failure("The reference resource must have a base ratio of one.");

        foreach (var pair in Resources!)
        {
            if (!IsValidId(pair.Key) || pair.Value is null)
                return Failure("A market resource id or rule is invalid.");
            var validation = pair.Value.Validate();
            if (validation.IsFailure)
                return validation;
        }
        return Result.Success();
    }

    private static bool IsValidId(ContentId id)
        => ContentId.TryParse(id.Value, out var parsed) && parsed == id;

    private static Result Failure(string message)
        => Result.Failure(new Error(
            "economy.market_rules_invalid", message, ErrorSeverity.Error));
}
