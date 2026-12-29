using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Characters;

/// <summary>
/// Serialization contract of <see cref="FamilyAlliances"/> under the stable
/// key "family.alliances". The reader rejects malformed references, negative
/// dates and duplicate targets instead of restoring an ambiguous alliance.
/// </summary>
public sealed class FamilyAlliancesCodec : IComponentCodec<FamilyAlliances>
{
    public ContentId Key { get; } = ContentId.Parse("family.alliances");

    public string Write(FamilyAlliances component)
    {
        var links = new JsonArray();
        var seen = new HashSet<EntityId>();
        foreach (var link in component.Links)
        {
            if (link.OtherFamily.IsEmpty || link.FormedAt.Ticks < 0
                || !seen.Add(link.OtherFamily))
                throw new InvalidOperationException(
                    "A family alliance needs a valid other family, a non-negative date and a unique target.");

            links.Add(new JsonObject
            {
                ["other"] = link.OtherFamily.Value.ToString("D"),
                ["formedAt"] = link.FormedAt.Ticks,
            });
        }

        return new JsonObject { ["alliances"] = links }.ToJsonString();
    }

    public Result<FamilyAlliances> Read(string json)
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
            || obj["alliances"] is not JsonArray allianceArray)
            return Invalid("The family alliances must hold an alliances array.");

        var links = ImmutableArray.CreateBuilder<FamilyAllianceLink>(allianceArray.Count);
        var seen = new HashSet<EntityId>();
        foreach (var element in allianceArray)
        {
            if (element is not JsonObject linkObject)
                return Invalid("Every family alliance must be an object.");
            if (linkObject["other"] is not JsonValue otherValue
                || !otherValue.TryGetValue<string>(out var otherText)
                || !Guid.TryParse(otherText, out var otherGuid)
                || otherGuid == Guid.Empty)
                return Invalid("A family alliance needs a valid other family id.");
            var other = new EntityId(otherGuid);
            if (!seen.Add(other))
                return Invalid($"Family '{other}' appears twice.");
            if (linkObject["formedAt"] is not JsonValue dateValue
                || !dateValue.TryGetValue<long>(out var formedAt)
                || formedAt < 0)
                return Invalid("A family alliance needs a non-negative formation date.");

            links.Add(new FamilyAllianceLink(other, new SimulationInstant(formedAt)));
        }

        return Result<FamilyAlliances>.Success(
            new FamilyAlliances(links.ToImmutable()));
    }

    private static Result<FamilyAlliances> Invalid(string message)
        => Result<FamilyAlliances>.Failure(new Error(
            "family.alliances_invalid", message, ErrorSeverity.Error));
}
