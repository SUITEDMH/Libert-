using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Characters;

/// <summary>
/// Serialization contract of <see cref="SocialRelations"/> under the stable
/// key "character.relations". The reader re-checks every rule of the service
/// — valid targets, defined kinds, strengths in range, no duplicate target —
/// so a tampered save cannot carry a link the rules would refuse.
/// </summary>
public sealed class SocialRelationsCodec : IComponentCodec<SocialRelations>
{
    public ContentId Key { get; } = ContentId.Parse("character.relations");

    public string Write(SocialRelations component)
    {
        ArgumentNullException.ThrowIfNull(component);
        if (component.Links.IsDefault)
            throw new InvalidOperationException("The relation links must be initialized.");
        var sourceLinks = component.Links;
        var links = new JsonArray();
        var seenTargets = new HashSet<EntityId>(sourceLinks.Length);
        foreach (var link in sourceLinks)
        {
            if (link.Other.IsEmpty || !Enum.IsDefined(link.Kind)
                || link.Strength is < 0 or > RelationLink.MaxStrength
                || !seenTargets.Add(link.Other))
                throw new InvalidOperationException(
                    $"The link toward '{link.Other}' breaks the relation rules.");

            links.Add(new JsonObject
            {
                ["other"] = link.Other.Value.ToString("D"),
                ["kind"] = (byte)link.Kind,
                ["strength"] = link.Strength
            });
        }

        return new JsonObject { ["links"] = links }.ToJsonString();
    }

    public Result<SocialRelations> Read(string json)
    {
        if (!ComponentCodecJson.TryParse(json, out var document) || document is null)
            return Invalid("The relations are not valid, unambiguous JSON.");

        using (document)
        {
            var root = document.RootElement;
            if (!ComponentCodecJson.HasClosedProperties(root, ["links"])
                || !root.TryGetProperty("links", out var linksArray)
                || linksArray.ValueKind != System.Text.Json.JsonValueKind.Array)
                return Invalid("The relations must hold only a links array.");

            var links = ImmutableArray.CreateBuilder<RelationLink>(
                linksArray.GetArrayLength());
            var seenTargets = new HashSet<EntityId>(linksArray.GetArrayLength());
            foreach (var link in linksArray.EnumerateArray())
            {
                if (!ComponentCodecJson.HasClosedProperties(
                        link, ["other", "kind", "strength"])
                    || !ComponentCodecJson.TryGetGuid(link, "other", out var otherGuid)
                    || !ComponentCodecJson.TryGetByte(link, "kind", out var kindByte)
                    || !Enum.IsDefined(typeof(RelationKind), kindByte)
                    || !ComponentCodecJson.TryGetInt32(
                        link, "strength", out var strength)
                    || strength is < 0 or > RelationLink.MaxStrength)
                    return Invalid("Every relation link is invalid or ambiguous.");

                var other = new EntityId(otherGuid);
                if (!seenTargets.Add(other))
                    return Invalid($"Target '{other}' appears twice.");

                links.Add(new RelationLink(
                    other, (RelationKind)kindByte, strength));
            }

            return Result<SocialRelations>.Success(
                new SocialRelations(links.ToImmutable()));
        }
    }

    private static Result<SocialRelations> Invalid(string message)
        => Result<SocialRelations>.Failure(new Error(
            "character.relations_invalid", message, ErrorSeverity.Error));
}
