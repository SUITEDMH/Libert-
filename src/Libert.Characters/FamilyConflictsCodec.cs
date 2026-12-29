using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Characters;

/// <summary>
/// Serialization contract of <see cref="FamilyConflicts"/> under the stable
/// key "family.conflicts". The reader rejects malformed references, unknown
/// levels, negative dates and duplicate targets.
/// </summary>
public sealed class FamilyConflictsCodec : IComponentCodec<FamilyConflicts>
{
    public ContentId Key { get; } = ContentId.Parse("family.conflicts");

    public string Write(FamilyConflicts component)
    {
        var links = new JsonArray();
        var seen = new HashSet<EntityId>();
        foreach (var link in component.Links)
        {
            if (link.OtherFamily.IsEmpty || link.DeclaredAt.Ticks < 0
                || !Enum.IsDefined(link.Level) || !seen.Add(link.OtherFamily))
                throw new InvalidOperationException(
                    "A family conflict needs a valid other family, level, date and unique target.");

            links.Add(new JsonObject
            {
                ["other"] = link.OtherFamily.Value.ToString("D"),
                ["level"] = (byte)link.Level,
                ["declaredAt"] = link.DeclaredAt.Ticks,
            });
        }

        return new JsonObject { ["conflicts"] = links }.ToJsonString();
    }

    public Result<FamilyConflicts> Read(string json)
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
            || obj["conflicts"] is not JsonArray conflictArray)
            return Invalid("The family conflicts must hold a conflicts array.");

        var links = ImmutableArray.CreateBuilder<FamilyConflictLink>(conflictArray.Count);
        var seen = new HashSet<EntityId>();
        foreach (var element in conflictArray)
        {
            if (element is not JsonObject linkObject)
                return Invalid("Every family conflict must be an object.");
            if (linkObject["other"] is not JsonValue otherValue
                || !otherValue.TryGetValue<string>(out var otherText)
                || !Guid.TryParse(otherText, out var otherGuid)
                || otherGuid == Guid.Empty)
                return Invalid("A family conflict needs a valid other family id.");
            var other = new EntityId(otherGuid);
            if (!seen.Add(other))
                return Invalid($"Family '{other}' appears twice.");
            if (linkObject["level"] is not JsonValue levelValue
                || !levelValue.TryGetValue<byte>(out var levelByte)
                || !Enum.IsDefined(typeof(FamilyConflictLevel), levelByte))
                return Invalid("A family conflict needs a defined level.");
            if (linkObject["declaredAt"] is not JsonValue dateValue
                || !dateValue.TryGetValue<long>(out var declaredAt)
                || declaredAt < 0)
                return Invalid("A family conflict needs a non-negative declaration date.");

            links.Add(new FamilyConflictLink(
                other, (FamilyConflictLevel)levelByte,
                new SimulationInstant(declaredAt)));
        }

        return Result<FamilyConflicts>.Success(
            new FamilyConflicts(links.ToImmutable()));
    }

    private static Result<FamilyConflicts> Invalid(string message)
        => Result<FamilyConflicts>.Failure(new Error(
            "family.conflicts_invalid", message, ErrorSeverity.Error));
}
