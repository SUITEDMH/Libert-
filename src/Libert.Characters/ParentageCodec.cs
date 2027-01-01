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
        ArgumentNullException.ThrowIfNull(component);
        if (component.Links.IsDefault)
            throw new InvalidOperationException("The parent links must be initialized.");

        var links = new JsonArray();
        // A single link cannot be duplicated. Avoid allocating a set on the
        // common one-parent path while retaining the check for larger lists.
        HashSet<EntityId>? seenParents = component.Links.Length > 1
            ? new HashSet<EntityId>(component.Links.Length)
            : null;
        foreach (var link in component.Links)
        {
            if (link.Parent.IsEmpty || !Enum.IsDefined(link.Kind)
                || (seenParents is not null && !seenParents.Add(link.Parent)))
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
        if (!ComponentCodecJson.TryParse(json, out var document) || document is null)
            return Invalid("The parentage is not valid, unambiguous JSON.");

        using (document)
        {
            var root = document.RootElement;
            if (!ComponentCodecJson.HasClosedProperties(root, ["parents"])
                || !root.TryGetProperty("parents", out var linksArray)
                || linksArray.ValueKind != JsonValueKind.Array)
                return Invalid("The parentage must hold only a parents array.");

            var links = ImmutableArray.CreateBuilder<ParentLink>(linksArray.GetArrayLength());
            var seenParents = new HashSet<EntityId>(linksArray.GetArrayLength());
            foreach (var element in linksArray.EnumerateArray())
            {
                if (!ComponentCodecJson.HasClosedProperties(element, ["parent", "kind"])
                    || !ComponentCodecJson.TryGetGuid(element, "parent", out var parentGuid)
                    || !ComponentCodecJson.TryGetByte(element, "kind", out var kindByte)
                    || !Enum.IsDefined(typeof(ParentKind), kindByte))
                    return Invalid("Every parent link is invalid or ambiguous.");

                var parent = new EntityId(parentGuid);
                if (!seenParents.Add(parent))
                    return Invalid($"Parent '{parent}' appears twice.");
                links.Add(new ParentLink(parent, (ParentKind)kindByte));
            }

            return Result<Parentage>.Success(new Parentage(links.ToImmutable()));
        }
    }

    private static Result<Parentage> Invalid(string message)
        => Result<Parentage>.Failure(new Error(
            "character.parentage_invalid", message, ErrorSeverity.Error));
}
