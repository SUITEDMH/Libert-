using System.Collections.Immutable;
using System.Text.Json;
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
        var links = new JsonArray();
        foreach (var link in component.Links)
        {
            if (link.Other.IsEmpty || !Enum.IsDefined(link.Kind)
                || link.Strength is < 0 or > RelationLink.MaxStrength)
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
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json);
        }
        catch (JsonException exception)
        {
            return Invalid(exception.Message);
        }

        if (node is not JsonObject obj || obj["links"] is not JsonArray linksArray)
            return Invalid("The relations must hold a links array.");

        var links = ImmutableArray.CreateBuilder<RelationLink>(linksArray.Count);
        var seenTargets = new HashSet<EntityId>();
        foreach (var linkNode in linksArray)
        {
            if (linkNode is not JsonObject linkObject)
                return Invalid("Every link must be an object.");
            if (linkObject["other"] is not JsonValue otherValue
                || !otherValue.TryGetValue<string>(out var otherText)
                || !Guid.TryParse(otherText, out var otherGuid)
                || otherGuid == Guid.Empty)
                return Invalid("A link needs a valid target id.");
            var other = new EntityId(otherGuid);
            if (!seenTargets.Add(other))
                return Invalid($"Target '{other}' appears twice.");
            if (linkObject["kind"] is not JsonValue kindValue
                || !kindValue.TryGetValue<byte>(out var kindByte)
                || !Enum.IsDefined(typeof(RelationKind), kindByte))
                return Invalid("A link needs a defined relation kind.");
            if (linkObject["strength"] is not JsonValue strengthValue
                || !strengthValue.TryGetValue<int>(out var strength)
                || strength is < 0 or > RelationLink.MaxStrength)
                return Invalid(
                    $"Strength must be between 0 and {RelationLink.MaxStrength}.");

            links.Add(new RelationLink(
                other, (RelationKind)kindByte, strength));
        }

        return Result<SocialRelations>.Success(
            new SocialRelations(links.MoveToImmutable()));
    }

    private static Result<SocialRelations> Invalid(string message)
        => Result<SocialRelations>.Failure(new Error(
            "character.relations_invalid", message, ErrorSeverity.Error));
}
