using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Economy;

/// <summary>
/// Serialization contract of <see cref="Stock"/> under the stable key
/// "economy.stock". The reader re-checks the rules: positive quantities,
/// non-empty resource ids and no duplicate line.
/// </summary>
public sealed class StockCodec : IComponentCodec<Stock>
{
    public ContentId Key { get; } = ContentId.Parse("economy.stock");

    public string Write(Stock component)
    {
        var lines = new JsonArray();
        var seen = new HashSet<string>();
        foreach (var line in component.Lines)
        {
            if (string.IsNullOrWhiteSpace(line.Resource.Value) || line.Quantity < 1
                || !seen.Add(line.Resource.Value.ToString()))
                throw new InvalidOperationException(
                    "The stock breaks the economy rules.");

            lines.Add(new JsonObject
            {
                ["resource"] = line.Resource.Value.ToString(),
                ["quantity"] = line.Quantity
            });
        }

        return new JsonObject { ["lines"] = lines }.ToJsonString();
    }

    public Result<Stock> Read(string json)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json);
        }
        catch (JsonException exception)
        {
            return Invalid(exception.Message);
        }

        if (node is not JsonObject obj || obj["lines"] is not JsonArray lines)
            return Invalid("A stock must be an object with a lines array.");

        var rebuilt = ImmutableArray.CreateBuilder<StockLine>();
        var seen = new HashSet<string>();
        foreach (var entry in lines)
        {
            if (entry is not JsonObject line
                || line["resource"] is not JsonValue resourceValue
                || !resourceValue.TryGetValue<string>(out var resourceText)
                || string.IsNullOrWhiteSpace(resourceText)
                || !ContentId.TryParse(resourceText, out var resource)
                || line["quantity"] is not JsonValue quantityValue
                || !quantityValue.TryGetValue<long>(out var quantity)
                || quantity < 1
                || !seen.Add(resource.Value.ToString()))
                return Invalid(
                    "Every stock line needs a unique resource and a positive quantity.");

            rebuilt.Add(new StockLine(resource, quantity));
        }

        return Result<Stock>.Success(
            new Stock(rebuilt.ToImmutable()));
    }

    private static Result<Stock> Invalid(string message)
        => Result<Stock>.Failure(
            new Error("economy.stock_invalid", message, ErrorSeverity.Error));
}
