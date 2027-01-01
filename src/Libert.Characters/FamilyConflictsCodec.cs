using System.Collections.Immutable;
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
        ArgumentNullException.ThrowIfNull(component);
        if (component.Links.IsDefault)
            throw new InvalidOperationException("The family conflict links must be initialized.");
        var sourceLinks = component.Links;
        var links = new JsonArray();
        var seen = new HashSet<EntityId>(sourceLinks.Length);
        foreach (var link in sourceLinks)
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
        if (!ComponentCodecJson.TryParse(json, out var document) || document is null)
            return Invalid("The family conflicts are not valid, unambiguous JSON.");

        using (document)
        {
            var root = document.RootElement;
            if (!ComponentCodecJson.HasClosedProperties(root, ["conflicts"])
                || !root.TryGetProperty("conflicts", out var conflictArray)
                || conflictArray.ValueKind != System.Text.Json.JsonValueKind.Array)
                return Invalid("The family conflicts must hold only a conflicts array.");

            var links = ImmutableArray.CreateBuilder<FamilyConflictLink>(
                conflictArray.GetArrayLength());
            var seen = new HashSet<EntityId>(conflictArray.GetArrayLength());
            foreach (var element in conflictArray.EnumerateArray())
            {
                if (!ComponentCodecJson.HasClosedProperties(
                        element, ["other", "level", "declaredAt"])
                    || !ComponentCodecJson.TryGetGuid(element, "other", out var otherGuid)
                    || !ComponentCodecJson.TryGetByte(element, "level", out var levelByte)
                    || !Enum.IsDefined(typeof(FamilyConflictLevel), levelByte)
                    || !ComponentCodecJson.TryGetInt64(element, "declaredAt", out var declaredAt)
                    || declaredAt < 0)
                    return Invalid("Every family conflict is invalid or ambiguous.");

                var other = new EntityId(otherGuid);
                if (!seen.Add(other))
                    return Invalid($"Family '{other}' appears twice.");

                links.Add(new FamilyConflictLink(
                    other, (FamilyConflictLevel)levelByte,
                    new SimulationInstant(declaredAt)));
            }

            return Result<FamilyConflicts>.Success(
                new FamilyConflicts(links.ToImmutable()));
        }
    }

    private static Result<FamilyConflicts> Invalid(string message)
        => Result<FamilyConflicts>.Failure(new Error(
            "family.conflicts_invalid", message, ErrorSeverity.Error));
}
