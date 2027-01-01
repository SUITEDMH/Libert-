using System.Collections.Immutable;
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
        ArgumentNullException.ThrowIfNull(component);
        if (component.Links.IsDefault)
            throw new InvalidOperationException("The family alliance links must be initialized.");
        var sourceLinks = component.Links;
        var links = new JsonArray();
        var seen = new HashSet<EntityId>(sourceLinks.Length);
        foreach (var link in sourceLinks)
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
        if (!ComponentCodecJson.TryParse(json, out var document) || document is null)
            return Invalid("The family alliances are not valid, unambiguous JSON.");

        using (document)
        {
            var root = document.RootElement;
            if (!ComponentCodecJson.HasClosedProperties(root, ["alliances"])
                || !root.TryGetProperty("alliances", out var allianceArray)
                || allianceArray.ValueKind != System.Text.Json.JsonValueKind.Array)
                return Invalid("The family alliances must hold only an alliances array.");

            var links = ImmutableArray.CreateBuilder<FamilyAllianceLink>(
                allianceArray.GetArrayLength());
            var seen = new HashSet<EntityId>(allianceArray.GetArrayLength());
            foreach (var element in allianceArray.EnumerateArray())
            {
                if (!ComponentCodecJson.HasClosedProperties(element, ["other", "formedAt"])
                    || !ComponentCodecJson.TryGetGuid(element, "other", out var otherGuid)
                    || !ComponentCodecJson.TryGetInt64(element, "formedAt", out var formedAt)
                    || formedAt < 0)
                    return Invalid("Every family alliance is invalid or ambiguous.");

                var other = new EntityId(otherGuid);
                if (!seen.Add(other))
                    return Invalid($"Family '{other}' appears twice.");

                links.Add(new FamilyAllianceLink(other, new SimulationInstant(formedAt)));
            }

            return Result<FamilyAlliances>.Success(
                new FamilyAlliances(links.ToImmutable()));
        }
    }

    private static Result<FamilyAlliances> Invalid(string message)
        => Result<FamilyAlliances>.Failure(new Error(
            "family.alliances_invalid", message, ErrorSeverity.Error));
}
