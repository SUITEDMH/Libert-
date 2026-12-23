using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.AI;

/// <summary>
/// Serialization contract of <see cref="Needs"/> under the stable key
/// "ai.needs". The reader re-checks both ranges, so a tampered save cannot
/// carry a need outside the rules.
/// </summary>
public sealed class NeedsCodec : IComponentCodec<Needs>
{
    public ContentId Key { get; } = ContentId.Parse("ai.needs");

    public string Write(Needs component)
    {
        if (component.Hunger is < 0 or > Needs.MaxValue
            || component.Energy is < 0 or > Needs.MaxValue)
            throw new InvalidOperationException(
                $"Needs ({component.Hunger}, {component.Energy}) are out of range.");

        return new JsonObject
        {
            ["hunger"] = component.Hunger,
            ["energy"] = component.Energy
        }.ToJsonString();
    }

    public Result<Needs> Read(string json)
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

        if (node is not JsonObject obj)
            return Invalid("The needs must be a JSON object.");
        if (obj["hunger"] is not JsonValue hungerValue
            || !hungerValue.TryGetValue<int>(out var hunger)
            || hunger is < 0 or > Needs.MaxValue)
            return Invalid(
                $"Hunger must be between 0 and {Needs.MaxValue}.");
        if (obj["energy"] is not JsonValue energyValue
            || !energyValue.TryGetValue<int>(out var energy)
            || energy is < 0 or > Needs.MaxValue)
            return Invalid(
                $"Energy must be between 0 and {Needs.MaxValue}.");

        return Result<Needs>.Success(new Needs(hunger, energy));
    }

    private static Result<Needs> Invalid(string message)
        => Result<Needs>.Failure(new Error(
            "ai.needs_invalid", message, ErrorSeverity.Error));
}
