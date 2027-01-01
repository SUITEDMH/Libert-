using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Characters;

/// <summary>
/// Serialization contract of <see cref="FamilySuccession"/> under the stable
/// key "family.succession". The strict reader validates both the heir and the
/// designation date and refuses duplicate or unknown fields.
/// </summary>
public sealed class FamilySuccessionCodec : IComponentCodec<FamilySuccession>
{
    public ContentId Key { get; } = ContentId.Parse("family.succession");

    public string Write(FamilySuccession component)
    {
        ArgumentNullException.ThrowIfNull(component);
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
        if (!ComponentCodecJson.TryParse(json, out var document) || document is null)
            return Invalid("The family succession is not valid, unambiguous JSON.");

        using (document)
        {
            var root = document.RootElement;
            if (!ComponentCodecJson.HasClosedProperties(root, ["heir", "designatedAt"])
                || !ComponentCodecJson.TryGetGuid(root, "heir", out var heirGuid)
                || !ComponentCodecJson.TryGetInt64(root, "designatedAt", out var ticks)
                || ticks < 0)
                return Invalid("The succession needs one valid heir and a non-negative date.");

            return Result<FamilySuccession>.Success(new FamilySuccession(
                new EntityId(heirGuid), new SimulationInstant(ticks)));
        }
    }

    private static Result<FamilySuccession> Invalid(string message)
        => Result<FamilySuccession>.Failure(new Error(
            "family.succession_invalid", message, ErrorSeverity.Error));
}
