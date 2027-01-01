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

        var demand = new JsonArray();
        foreach (var pair in component.Demand.OrderBy(
                     pair => pair.Key.Value, StringComparer.Ordinal))
        {
            demand.Add(new JsonObject
            {
                ["resource"] = pair.Key.Value,
                ["quantity"] = pair.Value,
            });
        }
        return new JsonObject
        {
            ["era"] = component.Era.Value,
            ["demand"] = demand,
        }.ToJsonString();
    }

    public Result<MarketState> Read(string json)
    {
        if (!ComponentCodecJson.TryParse(json, out var document) || document is null)
            return Invalid("The market state is not valid, unambiguous JSON.");

        using (document)
        {
            var root = document.RootElement;
            if (!ComponentCodecJson.HasClosedProperties(root, ["era", "demand"])
                || !ComponentCodecJson.TryGetString(root, "era", out var eraText)
                || !ContentId.TryParse(eraText, out var era)
                || !root.TryGetProperty("demand", out var demand)
                || demand.ValueKind != System.Text.Json.JsonValueKind.Array)
                return Invalid("A market state must contain an era and a demand array.");

            var entries = ImmutableDictionary.CreateBuilder<ContentId, long>();
            foreach (var entry in demand.EnumerateArray())
            {
                if (entry.ValueKind != System.Text.Json.JsonValueKind.Object
                    || !ComponentCodecJson.HasClosedProperties(entry, ["resource", "quantity"])
                    || !ComponentCodecJson.TryGetString(entry, "resource", out var resourceText)
                    || !ContentId.TryParse(resourceText, out var resource)
                    || !ComponentCodecJson.TryGetInt64(entry, "quantity", out var quantity)
                    || quantity < 0
                    || !entries.TryAdd(resource, quantity))
                    return Invalid("Every demand entry needs a unique resource and a non-negative quantity.");
            }

            var state = new MarketState(era, entries.ToImmutable());
            var validation = state.Validate();
            return validation.IsFailure
                ? Result<MarketState>.Failure(validation.Error!)
                : Result<MarketState>.Success(state);
        }
    }

    private static Result<MarketState> Invalid(string message)
        => Result<MarketState>.Failure(new Error(
            "economy.market_state_invalid", message, ErrorSeverity.Error));
}
