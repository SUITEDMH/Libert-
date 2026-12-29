using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Characters;

/// <summary>
/// Serialization contract of <see cref="FamilySuccession"/> under the stable
/// key "family.succession". Both references and dates are checked on read so
/// a tampered save cannot create an empty or invalid designation.
/// </summary>
public sealed class FamilySuccessionCodec : IComponentCodec<FamilySuccession>
{
    public ContentId Key { get; } = ContentId.Parse("family.succession");

    public string Write(FamilySuccession component)
    {
        if (component.Heir.IsEmpty || component.DesignatedAt.Ticks < 0)
            throw new InvalidOperationException(
                "A family succession needs a valid heir and a non-negative designation date.");

        return new JsonObject
        {
            ["heir"] = component.Heir.Value.ToString("D"),
            ["designatedAt"] = component.DesignatedAt.Ticks,
        }.ToJsonString();
    }

    public Result<FamilySuccession> Read(string json)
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
            return Invalid("The family succession must be a JSON object.");
        if (obj["heir"] is not JsonValue heirValue
            || !heirValue.TryGetValue<string>(out var heirText)
            || !Guid.TryParse(heirText, out var heirGuid)
            || heirGuid == Guid.Empty)
            return Invalid("A family succession needs a valid heir id.");
        if (obj["designatedAt"] is not JsonValue dateValue
            || !dateValue.TryGetValue<long>(out var designatedAt)
            || designatedAt < 0)
            return Invalid("A family succession needs a non-negative designation date.");

        return Result<FamilySuccession>.Success(new FamilySuccession(
            new EntityId(heirGuid), new SimulationInstant(designatedAt)));
    }

    private static Result<FamilySuccession> Invalid(string message)
        => Result<FamilySuccession>.Failure(new Error(
            "family.succession_invalid", message, ErrorSeverity.Error));
}
