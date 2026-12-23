using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Characters;

/// <summary>
/// Serialization contract of <see cref="VitalAttributes"/>: the stable key
/// "character.vitals" and a reader that re-checks the health range, so a
/// tampered save cannot carry a health value outside the rules.
/// </summary>
public sealed class VitalAttributesCodec : IComponentCodec<VitalAttributes>
{
    public ContentId Key { get; } = ContentId.Parse("character.vitals");

    public string Write(VitalAttributes component)
    {
        if (component.Health is < 0 or > VitalAttributes.MaxHealth)
            throw new InvalidOperationException(
                $"Health {component.Health} is out of range.");

        return new JsonObject { ["health"] = component.Health }.ToJsonString();
    }

    public Result<VitalAttributes> Read(string json)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return Invalid("The vitality is not valid JSON.");
        }

        if (node is not JsonObject obj)
            return Invalid("The vitality must be a JSON object.");
        if (obj["health"] is not JsonValue healthValue
            || !healthValue.TryGetValue<int>(out var health)
            || health is < 0 or > VitalAttributes.MaxHealth)
            return Invalid(
                $"Health must be between 0 and {VitalAttributes.MaxHealth}.");

        return Result<VitalAttributes>.Success(new VitalAttributes(health));
    }

    private static Result<VitalAttributes> Invalid(string message)
        => Result<VitalAttributes>.Failure(
            new Error("character.vitals_invalid", message, ErrorSeverity.Error));
}
