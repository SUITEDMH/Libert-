using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.AI;

/// <summary>
/// Serialization contract of <see cref="Needs"/> under the stable key
/// "ai.needs". The strict reader re-checks both ranges and refuses duplicate
/// or unknown fields, so a tampered save cannot carry invalid arithmetic.
/// </summary>
public sealed class NeedsCodec : IComponentCodec<Needs>
{
    public ContentId Key { get; } = ContentId.Parse("ai.needs");

    public string Write(Needs component)
        => WriteObject(component).ToJsonString();

    internal JsonObject WriteObject(Needs component)
    {
        if (component.Hunger is < 0 or > Needs.MaxValue
            || component.Energy is < 0 or > Needs.MaxValue)
            throw new InvalidOperationException(
                $"Needs ({component.Hunger}, {component.Energy}) are out of range.");

        return new JsonObject
        {
            ["hunger"] = component.Hunger,
            ["energy"] = component.Energy
        };
    }

    public Result<Needs> Read(string json)
    {
        if (!ComponentCodecJson.TryParse(json, out var document) || document is null)
            return Invalid("The needs are not valid, unambiguous JSON.");

        using (document)
        {
            return Read(document.RootElement);
        }
    }

    internal Result<Needs> Read(JsonElement root)
    {
        if (!ComponentCodecJson.HasClosedProperties(root, ["hunger", "energy"])
            || !ComponentCodecJson.TryGetInt32(root, "hunger", out var hunger)
            || hunger is < 0 or > Needs.MaxValue
            || !ComponentCodecJson.TryGetInt32(root, "energy", out var energy)
            || energy is < 0 or > Needs.MaxValue)
            return Invalid("Needs must contain only bounded hunger and energy values.");

        return Result<Needs>.Success(new Needs(hunger, energy));
    }

    private static Result<Needs> Invalid(string message)
        => Result<Needs>.Failure(new Error(
            "ai.needs_invalid", message, ErrorSeverity.Error));
}
