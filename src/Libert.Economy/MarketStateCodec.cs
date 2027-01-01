using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Economy;

/// <summary>Stable JSON contract of <see cref="MarketState"/>.</summary>
public sealed class MarketStateCodec : IComponentCodec<MarketState>
{
    public ContentId Key { get; } = ContentId.Parse("economy.market_state");

    public string Write(MarketState component)
    {
        ArgumentNullException.ThrowIfNull(component);
        var validation = component.Validate();
        if (validation.IsFailure)
            throw new InvalidOperationException(validation.Error!.Message);

        var document = new JsonObject
        {
            ["era"] = component.Era.Value,
            ["demand"] = WriteQuantities(component.Demand),
        };
        // Captures written by the first market slice have no reference. Keep
        // that shape readable; a newly initialized state writes it explicitly.
        if (component.StockReference is { } reference)
            document["stockReference"] = WriteQuantities(reference);
        return document.ToJsonString();
    }

    public Result<MarketState> Read(string json)
    {
        if (!ComponentCodecJson.TryParse(json, out var document) || document is null)
            return Invalid("The market state is not valid, unambiguous JSON.");

        using (document)
        {
            var root = document.RootElement;
            if (!ComponentCodecJson.HasOnlyProperties(root, ["era", "demand", "stockReference"])
                || !ComponentCodecJson.TryGetString(root, "era", out var eraText)
                || !ContentId.TryParse(eraText, out var era)
                || !root.TryGetProperty("demand", out var demand)
                || demand.ValueKind != System.Text.Json.JsonValueKind.Array)
                return Invalid("A market state must contain an era and a demand array.");

            var demandResult = ReadQuantities(demand);
            if (demandResult.IsFailure)
                return Result<MarketState>.Failure(demandResult.Error!);

            ImmutableDictionary<ContentId, long>? stockReference = null;
            if (root.TryGetProperty("stockReference", out var reference))
            {
                var referenceResult = ReadQuantities(reference);
                if (referenceResult.IsFailure)
                    return Result<MarketState>.Failure(referenceResult.Error!);
                stockReference = referenceResult.Value;
            }

            var state = new MarketState(era, demandResult.Value)
            {
                StockReference = stockReference,
            };
            var validation = state.Validate();
            return validation.IsFailure
                ? Result<MarketState>.Failure(validation.Error!)
                : Result<MarketState>.Success(state);
        }
    }

    private static JsonArray WriteQuantities(
        IEnumerable<KeyValuePair<ContentId, long>> quantities)
    {
        var result = new JsonArray();
        foreach (var pair in quantities.OrderBy(
                     pair => pair.Key.Value, StringComparer.Ordinal))
        {
            result.Add(new JsonObject
            {
                ["resource"] = pair.Key.Value,
                ["quantity"] = pair.Value,
            });
        }
        return result;
    }

    private static Result<ImmutableDictionary<ContentId, long>> ReadQuantities(
        System.Text.Json.JsonElement array)
    {
        if (array.ValueKind != System.Text.Json.JsonValueKind.Array)
            return InvalidQuantities("Market quantities must be an array.");

        var entries = ImmutableDictionary.CreateBuilder<ContentId, long>();
        foreach (var entry in array.EnumerateArray())
        {
            if (!ComponentCodecJson.HasClosedProperties(entry, ["resource", "quantity"])
                || !ComponentCodecJson.TryGetString(entry, "resource", out var resourceText)
                || !ContentId.TryParse(resourceText, out var resource)
                || !ComponentCodecJson.TryGetInt64(entry, "quantity", out var quantity)
                || quantity < 0
                || !entries.TryAdd(resource, quantity))
                return InvalidQuantities("Every quantity entry needs a unique resource and a non-negative quantity.");
        }
        return Result<ImmutableDictionary<ContentId, long>>.Success(entries.ToImmutable());
    }

    private static Result<MarketState> Invalid(string message)
        => Result<MarketState>.Failure(new Error(
            "economy.market_state_invalid", message, ErrorSeverity.Error));

    private static Result<ImmutableDictionary<ContentId, long>> InvalidQuantities(string message)
        => Result<ImmutableDictionary<ContentId, long>>.Failure(new Error(
            "economy.market_state_invalid", message, ErrorSeverity.Error));
}
