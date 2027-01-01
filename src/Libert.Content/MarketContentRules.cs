using System.Collections.Immutable;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Economy;

namespace Libert.Content;

/// <summary>
/// Reads the optional barter block stored on an era entry. A legacy era with no
/// market parameter is left untouched; a partially declared block is an error.
/// </summary>
public static class MarketContentRules
{
    private static readonly string[] GlobalParameters =
    [
        "barter_reference", "demand_base", "demand_min", "demand_max",
        "demand_factor_min", "demand_factor_max", "price_factor_min", "price_factor_max",
    ];

    private static readonly HashSet<string> Seasons = new(StringComparer.Ordinal)
    {
        "spring", "summer", "autumn", "winter",
    };

    public static Result<MarketRuleSet?> FromEra(ContentCatalog catalog, ContentId eraId)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var era = catalog.Get(eraId);
        if (era.IsFailure)
            return Result<MarketRuleSet?>.Failure(era.Error!);
        if (era.Value.Category != ContentCategory.Era)
            return Failure("content.invalid_parameter", "The market rules must belong to an era.");

        var parameters = era.Value.Parameters;
        if (!parameters.Keys.Any(IsMarketParameter))
            return Result<MarketRuleSet?>.Success(null);

        foreach (var name in parameters.Keys)
        {
            if (IsMarketParameter(name) && !IsRecognizedMarketParameter(name))
                return Failure("content.invalid_parameter",
                    $"Unknown market parameter '{name}'.");
        }
        foreach (var name in GlobalParameters)
        {
            if (!parameters.ContainsKey(name))
                return Failure("content.missing_parameter",
                    $"Market parameter '{name}' is required when the block is present.");
        }

        var referenceResult = ReadReference(parameters, eraId, catalog);
        if (referenceResult.IsFailure)
            return Result<MarketRuleSet?>.Failure(referenceResult.Error!);
        var reference = referenceResult.Value;

        var resources = ImmutableDictionary.CreateBuilder<ContentId, MarketResourceRule>();
        foreach (var pair in parameters)
        {
            if (!pair.Key.StartsWith("barter_base.", StringComparison.Ordinal))
                continue;
            var resourceText = pair.Key["barter_base.".Length..];
            if (!ContentId.TryParse(resourceText, out var resource)
                || !IsItemOfEra(catalog, resource, eraId))
                return Failure("content.missing_reference",
                    $"Barter base '{pair.Key}' does not name an item of this era.");
            var ratio = ReadPositiveNumber(pair.Value, pair.Key);
            if (ratio.IsFailure)
                return Result<MarketRuleSet?>.Failure(ratio.Error!);
            resources.Add(resource, new MarketResourceRule(
                ratio.Value, ImmutableDictionary<string, decimal>.Empty,
                ImmutableDictionary<string, decimal>.Empty));
        }
        if (resources.Count == 0)
            return Failure("content.missing_parameter",
                "At least one 'barter_base.<item>' parameter is required.");

        var resourceRules = resources.ToImmutable();
        var seasons = resourceRules.Keys.ToImmutableDictionary(
            resource => resource, _ => ImmutableDictionary<string, decimal>.Empty);
        var events = resourceRules.Keys.ToImmutableDictionary(
            resource => resource, _ => ImmutableDictionary<string, decimal>.Empty);

        foreach (var pair in parameters)
        {
            if (pair.Key.StartsWith("season_factor.", StringComparison.Ordinal))
            {
                var parsed = ParseSeasonFactor(pair.Key, pair.Value, resourceRules, catalog, eraId);
                if (parsed.IsFailure)
                    return Result<MarketRuleSet?>.Failure(parsed.Error!);
                var value = parsed.Value;
                var table = seasons[value.Resource];
                if (table.ContainsKey(value.Season))
                    return Failure("content.invalid_parameter",
                        $"Duplicate season factor '{pair.Key}'.");
                seasons = seasons.SetItem(value.Resource, table.Add(value.Season, value.Factor));
            }
            else if (pair.Key.StartsWith("event_factor.", StringComparison.Ordinal))
            {
                var parsed = ParseEventFactor(pair.Key, pair.Value, resourceRules, catalog, eraId);
                if (parsed.IsFailure)
                    return Result<MarketRuleSet?>.Failure(parsed.Error!);
                var value = parsed.Value;
                var table = events[value.Resource];
                if (table.ContainsKey(value.EventId))
                    return Failure("content.invalid_parameter",
                        $"Duplicate event factor '{pair.Key}'.");
                events = events.SetItem(value.Resource, table.Add(value.EventId, value.Factor));
            }
        }

        var rebuilt = resourceRules.ToBuilder();
        foreach (var pair in resourceRules)
        {
            rebuilt[pair.Key] = pair.Value with
            {
                SeasonFactors = seasons[pair.Key],
                EventFactors = events[pair.Key],
            };
        }

        var demandBase = ReadLong(parameters["demand_base"], "demand_base");
        if (demandBase.IsFailure)
            return Result<MarketRuleSet?>.Failure(demandBase.Error!);
        var demandMin = ReadLong(parameters["demand_min"], "demand_min");
        if (demandMin.IsFailure)
            return Result<MarketRuleSet?>.Failure(demandMin.Error!);
        var demandMax = ReadLong(parameters["demand_max"], "demand_max");
        if (demandMax.IsFailure)
            return Result<MarketRuleSet?>.Failure(demandMax.Error!);
        var demandFactorMin = ReadPositiveNumber(
            parameters["demand_factor_min"], "demand_factor_min");
        if (demandFactorMin.IsFailure)
            return Result<MarketRuleSet?>.Failure(demandFactorMin.Error!);
        var demandFactorMax = ReadPositiveNumber(
            parameters["demand_factor_max"], "demand_factor_max");
        if (demandFactorMax.IsFailure)
            return Result<MarketRuleSet?>.Failure(demandFactorMax.Error!);
        var priceFactorMin = ReadPositiveNumber(
            parameters["price_factor_min"], "price_factor_min");
        if (priceFactorMin.IsFailure)
            return Result<MarketRuleSet?>.Failure(priceFactorMin.Error!);
        var priceFactorMax = ReadPositiveNumber(
            parameters["price_factor_max"], "price_factor_max");
        if (priceFactorMax.IsFailure)
            return Result<MarketRuleSet?>.Failure(priceFactorMax.Error!);

        var rules = new MarketRuleSet(eraId, reference, rebuilt.ToImmutable(),
            demandBase.Value, demandMin.Value, demandMax.Value,
            demandFactorMin.Value, demandFactorMax.Value,
            priceFactorMin.Value, priceFactorMax.Value);
        var validation = rules.Validate();
        return validation.IsFailure
            ? Result<MarketRuleSet?>.Failure(validation.Error!)
            : Result<MarketRuleSet?>.Success(rules);
    }

    private static Result<ContentId> ReadReference(
        ImmutableDictionary<string, ContentParameter> parameters,
        ContentId eraId, ContentCatalog catalog)
    {
        var parameter = parameters["barter_reference"];
        if (parameter.Text is { } text
            && ContentId.TryParse(text, out var id)
            && IsItemOfEra(catalog, id, eraId))
            return Result<ContentId>.Success(id);
        return Result<ContentId>.Failure(new Error(
            "content.missing_reference",
            "'barter_reference' must name an item of this era.", ErrorSeverity.Error));
    }

    private static bool IsItemOfEra(ContentCatalog catalog, ContentId id, ContentId eraId)
        => catalog.Get(id) is { IsSuccess: true } item
            && item.Value.Category == ContentCategory.Item && item.Value.Era == eraId;

    private static Result<(string Season, ContentId Resource, decimal Factor)> ParseSeasonFactor(
        string key,
        ContentParameter parameter,
        IReadOnlyDictionary<ContentId, MarketResourceRule> resources,
        ContentCatalog catalog, ContentId eraId)
    {
        var remainder = key["season_factor.".Length..];
        var separator = remainder.IndexOf('.');
        if (separator < 1)
            return SeasonFailure(key);
        var season = remainder[..separator];
        var resourceText = remainder[(separator + 1)..];
        if (!Seasons.Contains(season)
            || !ContentId.TryParse(resourceText, out var resource)
            || !resources.ContainsKey(resource)
            || !IsItemOfEra(catalog, resource, eraId))
            return SeasonFailure(key);
        var factor = ReadPositiveNumber(parameter, key);
        return factor.IsFailure
            ? Result<(string, ContentId, decimal)>.Failure(factor.Error!)
            : Result<(string, ContentId, decimal)>.Success((season, resource, factor.Value));
    }

    private static Result<(string EventId, ContentId Resource, decimal Factor)> ParseEventFactor(
        string key,
        ContentParameter parameter,
        IReadOnlyDictionary<ContentId, MarketResourceRule> resources,
        ContentCatalog catalog, ContentId eraId)
    {
        ContentId? matchedEvent = null;
        var matchedResource = default(ContentId);
        foreach (var eventEntry in catalog.Entries)
        {
            if (eventEntry.Category != ContentCategory.Event
                || (eventEntry.Era is not null && eventEntry.Era != eraId))
                continue;
            var prefix = $"event_factor.{eventEntry.Id.Value}.";
            if (!key.StartsWith(prefix, StringComparison.Ordinal))
                continue;
            var resourceText = key[prefix.Length..];
            if (!ContentId.TryParse(resourceText, out var resource)
                || !resources.ContainsKey(resource)
                || !IsItemOfEra(catalog, resource, eraId))
                continue;
            if (matchedEvent is not null)
                return Result<(string, ContentId, decimal)>.Failure(new Error(
                    "content.invalid_parameter",
                    $"Event factor '{key}' is ambiguous.", ErrorSeverity.Error));
            matchedEvent = eventEntry.Id;
            matchedResource = resource;
        }

        if (matchedEvent is not { } eventId)
            return Result<(string, ContentId, decimal)>.Failure(new Error(
                "content.missing_reference",
                $"Event factor '{key}' does not name an event and market item of this era.",
                ErrorSeverity.Error));
        var factor = ReadPositiveNumber(parameter, key);
        return factor.IsFailure
            ? Result<(string, ContentId, decimal)>.Failure(factor.Error!)
            : Result<(string, ContentId, decimal)>.Success(
                (eventId.Value, matchedResource, factor.Value));
    }

    private static bool IsMarketParameter(string name)
        => name is "barter_reference" or "demand_base" or "demand_min" or "demand_max"
            or "demand_factor_min" or "demand_factor_max"
            or "price_factor_min" or "price_factor_max"
            or "season_factor" or "event_factor"
            || name.StartsWith("barter_", StringComparison.Ordinal)
            || name.StartsWith("demand_", StringComparison.Ordinal)
            || name.StartsWith("price_", StringComparison.Ordinal)
            || name.StartsWith("season_factor.", StringComparison.Ordinal)
            || name.StartsWith("event_factor.", StringComparison.Ordinal);

    private static bool IsRecognizedMarketParameter(string name)
        => GlobalParameters.Contains(name)
            || name.StartsWith("barter_base.", StringComparison.Ordinal)
            || name.StartsWith("season_factor.", StringComparison.Ordinal)
            || name.StartsWith("event_factor.", StringComparison.Ordinal);

    private static Result<decimal> ReadPositiveNumber(ContentParameter parameter, string name)
        => parameter.Number is { } value && value > 0
            ? Result<decimal>.Success(value)
            : Result<decimal>.Failure(new Error(
                "content.invalid_parameter",
                $"Parameter '{name}' must be a strictly positive number.", ErrorSeverity.Error));

    private static Result<long> ReadLong(ContentParameter parameter, string name)
    {
        if (parameter.Number is not { } value
            || value != decimal.Truncate(value)
            || value < long.MinValue || value > long.MaxValue)
            return Result<long>.Failure(new Error(
                "content.invalid_parameter",
                $"Parameter '{name}' must be an integer.", ErrorSeverity.Error));
        return Result<long>.Success((long)value);
    }

    private static Result<(string Season, ContentId Resource, decimal Factor)> SeasonFailure(string key)
        => Result<(string, ContentId, decimal)>.Failure(new Error(
            "content.invalid_parameter",
            $"Season factor '{key}' has an unknown season or resource.", ErrorSeverity.Error));

    private static Result<MarketRuleSet?> Failure(string code, string message)
        => Result<MarketRuleSet?>.Failure(new Error(code, message, ErrorSeverity.Error));
}
