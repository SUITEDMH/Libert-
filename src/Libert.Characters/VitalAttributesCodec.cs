using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Characters;

/// <summary>
/// Serialization contract of <see cref="VitalAttributes"/>: the stable key
/// "character.vitals". The strict reader re-checks the health range and
/// refuses duplicate or unknown fields.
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
        if (!ComponentCodecJson.TryParse(json, out var document) || document is null)
            return Invalid("The vitality is not valid, unambiguous JSON.");

        using (document)
        {
            var root = document.RootElement;
            if (!ComponentCodecJson.HasClosedProperties(root, ["health"])
                || !ComponentCodecJson.TryGetInt32(root, "health", out var health)
                || health is < 0 or > VitalAttributes.MaxHealth)
                return Invalid("Health must be a single integer between 0 and 100.");

            return Result<VitalAttributes>.Success(new VitalAttributes(health));
        }
    }

    private static Result<VitalAttributes> Invalid(string message)
        => Result<VitalAttributes>.Failure(
            new Error("character.vitals_invalid", message, ErrorSeverity.Error));
}
