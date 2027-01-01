using System.Numerics;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Economy;

/// <summary>Bounded barter ratios and exact positive-quantity quotes.</summary>
public static class BarterPricing
{
    public static Result<decimal> Ratio(
        MarketRuleSet rules,
        MarketState state,
        ContentId resource,
        string? season = null,
        string? eventId = null)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(state);
        var validation = Market.ValidateForRules(state, rules);
        if (validation.IsFailure)
            return Result<decimal>.Failure(validation.Error!);
        if (!rules.Resources.TryGetValue(resource, out var rule))
            return FailureDecimal("economy.market_resource_unknown",
                $"Resource '{resource}' has no barter rule.");

        var demandFactor = Math.Clamp(
            (decimal)state.Demand[resource] / rules.DemandBase,
            rules.DemandFactorMin,
            rules.DemandFactorMax);
        var seasonFactor = Factor(rule.SeasonFactors, season);
        var eventFactor = Factor(rule.EventFactors, eventId);

        try
        {
            var raw = rule.BaseRatio * demandFactor * seasonFactor * eventFactor;
            var minimum = rule.BaseRatio * rules.PriceFactorMin;
            var maximum = rule.BaseRatio * rules.PriceFactorMax;
            var ratio = Math.Clamp(raw, minimum, maximum);
            return ratio > 0
                ? Result<decimal>.Success(ratio)
                : FailureDecimal("economy.market_price_invalid", "A barter ratio must be positive.");
        }
        catch (OverflowException)
        {
            return FailureDecimal("economy.market_price_invalid",
                "The barter ratio exceeds the supported numeric range.");
        }
    }

    /// <summary>
    /// Computes the final floor of the received quantity. This quantization alone
    /// does not guarantee that an immediate round trip cannot gain units when
    /// the two resource ratios differ; that rule needs a separate decision.
    /// </summary>
    public static Result<long> Quote(
        MarketRuleSet rules,
        MarketState state,
        ContentId given,
        ContentId received,
        long quantityGiven,
        string? season = null,
        string? eventId = null)
    {
        if (given == received)
            return FailureLong("economy.barter_same_resource",
                "A barter must exchange two different resources.");
        if (quantityGiven < 1)
            return FailureLong("economy.invalid_quantity",
                "A barter gives at least one unit.");
        var givenRatio = Ratio(rules, state, given, season, eventId);
        if (givenRatio.IsFailure)
            return Result<long>.Failure(givenRatio.Error!);
        var receivedRatio = Ratio(rules, state, received, season, eventId);
        if (receivedRatio.IsFailure)
            return Result<long>.Failure(receivedRatio.Error!);

        var givenRational = ToRational(givenRatio.Value);
        var receivedRational = ToRational(receivedRatio.Value);
        var numerator = (BigInteger)quantityGiven
            * givenRational.Numerator * receivedRational.Denominator;
        var denominator = givenRational.Denominator * receivedRational.Numerator;
        if (denominator <= 0)
            return FailureLong("economy.market_price_invalid",
                "A barter denominator must be positive.");

        var quantity = numerator / denominator;
        if (quantity < 1)
            return FailureLong("economy.barter_quantity_zero",
                "The barter would receive zero units and is refused.");
        if (quantity > long.MaxValue)
            return FailureLong("economy.quantity_overflow",
                "The barter quantity exceeds a long can count.");
        return Result<long>.Success((long)quantity);
    }

    private static decimal Factor(
        IReadOnlyDictionary<string, decimal> factors,
        string? key)
        => !string.IsNullOrEmpty(key) && factors.TryGetValue(key, out var value)
            ? value
            : 1m;

    private static Rational ToRational(decimal value)
    {
        var bits = decimal.GetBits(value);
        var mantissa = (BigInteger)(uint)bits[0]
            | ((BigInteger)(uint)bits[1] << 32)
            | ((BigInteger)(uint)bits[2] << 64);
        if (bits[3] < 0)
            mantissa = -mantissa;
        var scale = (bits[3] >> 16) & 0x7f;
        return new Rational(mantissa, BigInteger.Pow(10, scale));
    }

    private static Result<long> FailureLong(string code, string message)
        => Result<long>.Failure(new Error(code, message, ErrorSeverity.Error));

    private static Result<decimal> FailureDecimal(string code, string message)
        => Result<decimal>.Failure(new Error(code, message, ErrorSeverity.Error));

    private readonly record struct Rational(BigInteger Numerator, BigInteger Denominator);
}
