using System.Collections.Immutable;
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
        ArgumentNullException.ThrowIfNull(component);
        if (component.Lines.IsDefault)
            throw new InvalidOperationException("The stock lines must be initialized.");
        var sourceLines = component.Lines;
        var lines = new JsonArray();
        var seen = new HashSet<ContentId>(sourceLines.Length);
        foreach (var line in sourceLines)
        {
            if (string.IsNullOrWhiteSpace(line.Resource.Value)
                || !ContentId.TryParse(line.Resource.Value, out _)
                || line.Quantity < 1
                || !seen.Add(line.Resource))
                throw new InvalidOperationException(
                    "The stock breaks the economy rules.");

            lines.Add(new JsonObject
            {
                ["resource"] = line.Resource.Value,
                ["quantity"] = line.Quantity
            });
        }

        return new JsonObject { ["lines"] = lines }.ToJsonString();
    }

    public Result<Stock> Read(string json)
    {
        if (!ComponentCodecJson.TryParse(json, out var document) || document is null)
            return Invalid("The stock is not valid, unambiguous JSON.");

        using (document)
        {
            var root = document.RootElement;
            if (!ComponentCodecJson.HasClosedProperties(root, ["lines"])
                || !root.TryGetProperty("lines", out var lines)
                || lines.ValueKind != System.Text.Json.JsonValueKind.Array)
                return Invalid("A stock must hold only a lines array.");

            var rebuilt = ImmutableArray.CreateBuilder<StockLine>(lines.GetArrayLength());
            var seen = new HashSet<ContentId>(lines.GetArrayLength());
            foreach (var entry in lines.EnumerateArray())
            {
                if (!ComponentCodecJson.HasClosedProperties(entry, ["resource", "quantity"])
                    || !ComponentCodecJson.TryGetString(entry, "resource", out var resourceText)
                    || !ContentId.TryParse(resourceText, out var resource)
                    || !ComponentCodecJson.TryGetInt64(entry, "quantity", out var quantity)
                    || quantity < 1
                    || !seen.Add(resource))
                    return Invalid(
                        "Every stock line needs a unique resource and a positive quantity.");

                rebuilt.Add(new StockLine(resource, quantity));
            }

            return Result<Stock>.Success(new Stock(rebuilt.ToImmutable()));
        }
    }

    private static Result<Stock> Invalid(string message)
        => Result<Stock>.Failure(
            new Error("economy.stock_invalid", message, ErrorSeverity.Error));
}
