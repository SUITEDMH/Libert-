using System.Numerics;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Economy;

/// <summary>Pure demand transitions; callers decide when and how flows are observed.</summary>
public static class Market
{
    public static Result<MarketState> UpdateDemand(
        MarketState state,
        MarketRuleSet rules,
        MarketFlow flow)
    {
        ArgumentNullException.ThrowIfNull(flow);
        if (!flow.IsComplete)
            return Result<MarketState>.Failure(new Error(
                "economy.market_flow_incomplete",
                "A partial or non-comparable restore cannot update market demand.",
                ErrorSeverity.Error));
        return UpdateDemand(state, rules, flow.Produced, flow.Consumed);
    }

    public static Result<MarketState> UpdateDemand(
        MarketState state,
        MarketRuleSet rules,
        IReadOnlyDictionary<ContentId, long> produced,
        IReadOnlyDictionary<ContentId, long> consumed)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(produced);
        ArgumentNullException.ThrowIfNull(consumed);

        var validation = ValidateForRules(state, rules);
        if (validation.IsFailure)
            return Result<MarketState>.Failure(validation.Error!);
        if (!AreKnownResources(produced, rules, out var producedError))
            return Result<MarketState>.Failure(producedError!);
        if (!AreKnownResources(consumed, rules, out var consumedError))
            return Result<MarketState>.Failure(consumedError!);

        var updated = state.Demand.ToBuilder();
        foreach (var resource in rules.Resources.Keys)
        {
            var producedQuantity = produced.TryGetValue(resource, out var producedValue)
                ? producedValue
                : 0;
            var consumedQuantity = consumed.TryGetValue(resource, out var consumedValue)
                ? consumedValue
                : 0;

            var next = (BigInteger)updated[resource]
                + consumedQuantity - producedQuantity;
            if (next < rules.DemandMin)
                next = rules.DemandMin;
            else if (next > rules.DemandMax)
                next = rules.DemandMax;
            updated[resource] = (long)next;
        }

        return Result<MarketState>.Success(new MarketState(state.Era, updated.ToImmutable())
        {
            StockReference = state.StockReference,
        });
    }

    internal static Result ValidateForRules(MarketState state, MarketRuleSet rules)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(rules);
        var rulesValidation = rules.Validate();
        if (rulesValidation.IsFailure)
            return rulesValidation;
        var stateValidation = state.Validate();
        if (stateValidation.IsFailure)
            return stateValidation;
        if (state.Era != rules.Era)
            return Failure("economy.market_state_invalid",
                "The market state belongs to a different era.");
        if (state.Demand.Count != rules.Resources.Count)
            return Failure("economy.market_state_invalid",
                "The demand table does not match the era resources.");

        foreach (var resource in rules.Resources.Keys)
        {
            if (!state.Demand.TryGetValue(resource, out var demand)
                || demand < rules.DemandMin || demand > rules.DemandMax)
                return Failure("economy.market_state_invalid",
                    $"Demand for '{resource}' is missing or outside its era bounds.");
        }
        foreach (var resource in state.Demand.Keys)
        {
            if (!rules.Resources.ContainsKey(resource))
                return Failure("economy.market_state_invalid",
                    $"Demand contains unknown resource '{resource}'.");
        }
        if (state.StockReference is not null)
        {
            if (state.StockReference.Count != rules.Resources.Count)
                return Failure("economy.market_state_invalid",
                    "The stock reference does not match the era resources.");
            foreach (var resource in rules.Resources.Keys)
            {
                if (!state.StockReference.TryGetValue(resource, out var quantity)
                    || quantity < 0)
                    return Failure("economy.market_state_invalid",
                        $"Stock reference for '{resource}' is missing or invalid.");
            }
            foreach (var resource in state.StockReference.Keys)
            {
                if (!rules.Resources.ContainsKey(resource))
                    return Failure("economy.market_state_invalid",
                        $"Stock reference contains unknown resource '{resource}'.");
            }
        }
        return Result.Success();
    }

    private static bool AreKnownResources(
        IReadOnlyDictionary<ContentId, long> flows,
        MarketRuleSet rules,
        out Error? error)
    {
        error = null;
        foreach (var pair in flows)
        {
            if (pair.Value < 0 || !rules.Resources.ContainsKey(pair.Key))
            {
                error = new Error("economy.market_flow_invalid",
                    "A market flow contains a negative or unknown resource quantity.",
                    ErrorSeverity.Error);
                return false;
            }
        }
        return true;
    }

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));
}
