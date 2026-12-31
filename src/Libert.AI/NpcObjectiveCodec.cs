using System.Text.Json;
using System.Text.Json.Nodes;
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
        }.ToJsonString();
    }

    public Result<NpcObjective> Read(string json)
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
        catch (ArgumentNullException)
        {
            return Invalid("The objective JSON cannot be null.");
        }

        if (node is not JsonObject obj)
            return Invalid("The objective must be a JSON object.");
        if (!obj.ContainsKey("kind")
            || obj["kind"] is not JsonValue kindValue
            || !kindValue.TryGetValue<int>(out var kind)
            || kind is < 0 or > byte.MaxValue
            || !Enum.IsDefined(typeof(NpcObjectiveKind), (byte)kind))
            return Invalid("The objective kind must be a defined integer.");
        if (!obj.ContainsKey("habitId"))
            return Invalid("The objective habitId field is required.");

        ContentId? habitId = null;
        if (obj["habitId"] is not null)
        {
            if (obj["habitId"] is not JsonValue habitValue
                || !habitValue.TryGetValue<string>(out var habitText)
                || !ContentId.TryParse(habitText, out var parsedId))
                return Invalid("The objective habitId must be a valid ContentId or null.");
            habitId = parsedId;
        }

        if (!obj.ContainsKey("target"))
            return Invalid("The objective target field is required.");
        WorldPosition? target = null;
        if (obj["target"] is not null)
        {
            if (obj["target"] is not JsonObject targetObject
                || !TryInt64(targetObject["x"], out var x)
                || !TryInt64(targetObject["y"], out var y))
                return Invalid("The objective target must contain whole x and y values.");
            target = new WorldPosition(x, y);
        }

        if (!TryInt64(obj["durationTicks"], out var duration)
            || !TryInt64(obj["remainingTicks"], out var remaining))
            return Invalid("Objective durations must be whole logical ticks.");

        var objective = new NpcObjective(
            (NpcObjectiveKind)(byte)kind, habitId, target, duration, remaining);
        var valid = NpcObjectiveRules.ValidateObjective(objective);
        return valid.IsFailure
            ? Result<NpcObjective>.Failure(valid.Error!)
            : Result<NpcObjective>.Success(objective);
    }

    private static bool TryInt64(JsonNode? node, out long value)
    {
        value = 0;
        return node is JsonValue jsonValue && jsonValue.TryGetValue<long>(out value);
    }

    private static Result<NpcObjective> Invalid(string message)
        => Result<NpcObjective>.Failure(new Error(
            "ai.npc_objective_invalid", message, ErrorSeverity.Error));
}
