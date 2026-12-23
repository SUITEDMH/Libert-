using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Characters;

/// <summary>
/// Serialization contract of <see cref="Parentage"/> under the stable key
/// "character.parentage". The reader re-checks the rules of the Lineage
/// service: valid parents, defined kinds, no duplicate parent.
/// </summary>
public sealed class ParentageCodec : IComponentCodec<Parentage>
{
    public ContentId Key { get; } = ContentId.Parse("character.parentage");

    public string Write(Parentage component)
    {
        var links = new JsonArray();
        foreach (var link in component.Links)
        {
            if (link.Parent.IsEmpty || !Enum.IsDefined(link.Kind))
                throw new InvalidOperationException(
                    $"The parent link toward '{link.Parent}' breaks the lineage rules.");

            links.Add(new JsonObject
            {
                ["parent"] = link.Parent.Value.ToString("D"),
                ["kind"] = (byte)link.Kind
            });
        }

        return new JsonObject { ["parents"] = links }.ToJsonString();
    }

    public Result<Parentage> Read(string json)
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

        if (node is not JsonObject obj || obj["parents"] is not JsonArray linksArray)
            return Invalid("The parentage must hold a parents array.");

        var links = ImmutableArray.CreateBuilder<ParentLink>(linksArray.Count);
        var seenParents = new HashSet<EntityId>();
        foreach (var linkNode in linksArray)
        {
            if (linkNode is not JsonObject linkObject)
                return Invalid("Every parent link must be an object.");
            if (linkObject["parent"] is not JsonValue parentValue
                || !parentValue.TryGetValue<string>(out var parentText)
                || !Guid.TryParse(parentText, out var parentGuid)
                || parentGuid == Guid.Empty)
                return Invalid("A parent link needs a valid parent id.");
            var parent = new EntityId(parentGuid);
            if (!seenParents.Add(parent))
                return Invalid($"Parent '{parent}' appears twice.");
            if (linkObject["kind"] is not JsonValue kindValue
                || !kindValue.TryGetValue<byte>(out var kindByte)
                || !Enum.IsDefined(typeof(ParentKind), kindByte))
                return Invalid("A parent link needs a defined parent kind.");

            links.Add(new ParentLink(parent, (ParentKind)kindByte));
        }

        return Result<Parentage>.Success(new Parentage(links.MoveToImmutable()));
    }

    private static Result<Parentage> Invalid(string message)
        => Result<Parentage>.Failure(new Error(
            "character.parentage_invalid", message, ErrorSeverity.Error));
}
