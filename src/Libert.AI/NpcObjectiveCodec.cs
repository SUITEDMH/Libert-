using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.World;

namespace Libert.AI;

/// <summary>
/// Strict autonomous JSON codec for one active NPC objective. It is
/// deliberately not an IComponentCodec registration in this pure slice.
/// </summary>
public sealed class NpcObjectiveCodec
{
    public ContentId Key { get; } = ContentId.Parse("ai.npc_objective");

    public string Write(NpcObjective component)
        => WriteObject(component).ToJsonString();

    internal JsonObject WriteObject(NpcObjective component)
    {
        var valid = NpcObjectiveRules.ValidateObjective(component);
        if (valid.IsFailure)
            throw new InvalidOperationException(valid.Error!.Message);

        JsonNode? habitId = component.HabitId is { } id
            ? id.Value
            : null;
        JsonNode? target = component.Target is { } point
            ? new JsonObject { ["x"] = point.X, ["y"] = point.Y }
            : null;
        return new JsonObject
        {
            ["kind"] = (int)component.Kind,
            ["habitId"] = habitId,
            ["target"] = target,
            ["durationTicks"] = component.DurationTicks,
            ["remainingTicks"] = component.RemainingTicks
        };
    }

    public Result<NpcObjective> Read(string json)
    {
        if (!ComponentCodecJson.TryParse(json, out var document) || document is null)
            return Invalid("The objective JSON is not valid, unambiguous JSON.");

        using (document)
        {
            return Read(document.RootElement);
        }
    }

    internal Result<NpcObjective> Read(JsonElement root)
    {
        if (!ComponentCodecJson.HasClosedProperties(root,
                ["kind", "habitId", "target", "durationTicks", "remainingTicks"]))
            return Invalid("The objective fields are required and unique.");

        if (!ComponentCodecJson.TryGetInt32(root, "kind", out var kind)
            || kind is < 0 or > byte.MaxValue
            || !Enum.IsDefined(typeof(NpcObjectiveKind), (byte)kind))
            return Invalid("The objective kind must be a defined integer.");

        root.TryGetProperty("habitId", out var habitElement);
        ContentId? habitId = null;
        if (habitElement.ValueKind != JsonValueKind.Null)
        {
            if (habitElement.ValueKind != JsonValueKind.String
                || !ContentId.TryParse(habitElement.GetString(), out var parsedId))
                return Invalid("The objective habitId must be a valid ContentId or null.");
            habitId = parsedId;
        }

        root.TryGetProperty("target", out var targetElement);
        WorldPosition? target = null;
        if (targetElement.ValueKind != JsonValueKind.Null)
        {
            if (targetElement.ValueKind != JsonValueKind.Object
                || !ComponentCodecJson.HasClosedProperties(targetElement, ["x", "y"])
                || !ComponentCodecJson.TryGetInt64(targetElement, "x", out var x)
                || !ComponentCodecJson.TryGetInt64(targetElement, "y", out var y))
                return Invalid("The objective target must contain only whole x and y values.");
            target = new WorldPosition(x, y);
        }

        if (!ComponentCodecJson.TryGetInt64(root, "durationTicks", out var duration)
            || !ComponentCodecJson.TryGetInt64(root, "remainingTicks", out var remaining))
            return Invalid("Objective durations must be whole logical ticks.");

        var objective = new NpcObjective(
            (NpcObjectiveKind)(byte)kind, habitId, target, duration, remaining);
        var valid = NpcObjectiveRules.ValidateObjective(objective);
        return valid.IsFailure
            ? Result<NpcObjective>.Failure(valid.Error!)
            : Result<NpcObjective>.Success(objective);
    }

    private static Result<NpcObjective> Invalid(string message)
        => Result<NpcObjective>.Failure(new Error(
            "ai.npc_objective_invalid", message, ErrorSeverity.Error));
}
