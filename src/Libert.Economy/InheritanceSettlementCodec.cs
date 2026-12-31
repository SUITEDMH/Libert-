using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Economy;

/// <summary>Serialization contract of <see cref="InheritanceSettlement"/>.</summary>
public sealed class InheritanceSettlementCodec
    : IComponentCodec<InheritanceSettlement>
{
    public ContentId Key { get; } =
        ContentId.Parse("economy.inheritance_settlement");

    public string Write(InheritanceSettlement component)
    {
        if (component.SettledAt.Ticks < 0)
            throw new InvalidOperationException(
                "An inheritance settlement cannot predate simulation zero.");

        return new JsonObject
        {
            ["settledAt"] = component.SettledAt.Ticks,
        }.ToJsonString();
    }

    public Result<InheritanceSettlement> Read(string json)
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

        if (node is not JsonObject obj
            || obj["settledAt"] is not JsonValue dateValue
            || !dateValue.TryGetValue<long>(out var settledAt)
            || settledAt < 0)
            return Invalid("An inheritance settlement needs a non-negative date.");

        return Result<InheritanceSettlement>.Success(
            new InheritanceSettlement(new SimulationInstant(settledAt)));
    }

    private static Result<InheritanceSettlement> Invalid(string message)
        => Result<InheritanceSettlement>.Failure(new Error(
            "economy.inheritance_settlement_invalid", message,
            ErrorSeverity.Error));
}
