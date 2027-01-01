using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Economy;

/// <summary>
/// Global demand pressure for each resource of one era. <see cref="StockReference"/>
/// is the optional, complete stock photograph used as the baseline of later flow
/// observations. Null is retained when reading captures written before that
/// reference existed; an explicit initialization can fill it, but resume never does.
/// </summary>
public sealed record MarketState(
    ContentId Era,
    ImmutableDictionary<ContentId, long> Demand)
    : IEntityComponent
{
    public ImmutableDictionary<ContentId, long>? StockReference { get; init; }

    public static MarketState ForRules(MarketRuleSet rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var validation = rules.Validate();
        if (validation.IsFailure)
            throw new ArgumentException(validation.Error!.Message, nameof(rules));

        return new MarketState(rules.Era, rules.Resources!.Keys.ToImmutableDictionary(
            resource => resource, _ => rules.DemandBase));
    }

    public static MarketState ForRules(
        MarketRuleSet rules, IReadOnlyDictionary<ContentId, long> stockReference)
    {
        ArgumentNullException.ThrowIfNull(stockReference);
        return ForRules(rules) with
        {
            StockReference = stockReference.ToImmutableDictionary(),
        };
    }

    public Result Validate()
    {
        if (!ContentId.TryParse(Era.Value, out var era) || era != Era)
            return Failure("The era id is invalid.");
        if (Demand is null)
            return Failure("The demand table must be initialized.");
        foreach (var pair in Demand!)
        {
            if (!ContentId.TryParse(pair.Key.Value, out var parsed) || parsed != pair.Key
                || pair.Value < 0)
                return Failure("Demand entries need a valid resource and a non-negative quantity.");
        }
        if (StockReference is not null)
        {
            foreach (var pair in StockReference)
            {
                if (!ContentId.TryParse(pair.Key.Value, out var parsed) || parsed != pair.Key
                    || pair.Value < 0)
                    return Failure("Stock reference entries need a valid resource and a non-negative quantity.");
            }
        }
        return Result.Success();
    }

    private static Result Failure(string message)
        => Result.Failure(new Error(
            "economy.market_state_invalid", message, ErrorSeverity.Error));
}
