using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.AI;

/// <summary>Session codec for the runtime objective and its exact time state.</summary>
public sealed class NpcObjectiveRuntimeStateCodec : IComponentCodec<NpcObjectiveRuntimeState>
{
    private readonly NpcObjectiveCodec _objectiveCodec = new();

    public ContentId Key { get; } = ContentId.Parse("ai.npc_objective_runtime");

    public string Write(NpcObjectiveRuntimeState component)
    {
        var valid = NpcObjectiveRuntimeStateRules.Validate(component);
        if (valid.IsFailure)
            throw new InvalidOperationException(valid.Error!.Message);

        JsonNode? objective = component.Objective is { } value
            ? JsonNode.Parse(_objectiveCodec.Write(value))
            : null;
        return new JsonObject
        {
            ["objective"] = objective,
            ["level"] = (int)component.Level,
            ["pendingTicks"] = component.PendingTicks,
            ["engineRemainder"] = component.EngineRemainder
        }.ToJsonString();
    }

    public Result<NpcObjectiveRuntimeState> Read(string json)
    {
        JsonNode? node;
        try
        {
            using var document = JsonDocument.Parse(json,
                new JsonDocumentOptions { AllowDuplicateProperties = false });
            node = JsonNode.Parse(document.RootElement.GetRawText());
        }
        catch (JsonException exception)
        {
            return Invalid(exception.Message);
        }
        catch (ArgumentNullException)
        {
            return Invalid("The runtime state JSON cannot be null.");
        }

        if (node is not JsonObject obj || obj.Count != 4
            || !obj.ContainsKey("objective")
            || !obj.ContainsKey("level")
            || !obj.ContainsKey("pendingTicks")
            || !obj.ContainsKey("engineRemainder"))
            return Invalid("The runtime state fields are required and unique.");

        NpcObjective? objective = null;
        if (obj["objective"] is not null)
        {
            if (obj["objective"] is not JsonObject objectiveObject
                || !HasOnlyFields(objectiveObject,
                    "kind", "habitId", "target", "durationTicks", "remainingTicks")
                || (objectiveObject["target"] is JsonObject targetObject
                && !HasOnlyFields(targetObject, "x", "y")))
                return Invalid("The nested objective fields are required and unique.");

            var read = _objectiveCodec.Read(objectiveObject.ToJsonString());
            if (read.IsFailure)
                return Result<NpcObjectiveRuntimeState>.Failure(read.Error!);
            objective = read.Value;
        }

        if (obj["level"] is not JsonValue levelValue
            || !levelValue.TryGetValue<int>(out var level)
            || level is < 0 or > byte.MaxValue
            || !Enum.IsDefined(typeof(NpcSimulationLevel), (byte)level)
            || !TryInt64(obj["pendingTicks"], out var pending)
            || !TryInt64(obj["engineRemainder"], out var remainder))
            return Invalid("The runtime level or time fields are invalid.");

        var state = new NpcObjectiveRuntimeState(
            objective, (NpcSimulationLevel)(byte)level, pending, remainder);
        var valid = NpcObjectiveRuntimeStateRules.Validate(state);
        return valid.IsFailure
            ? Result<NpcObjectiveRuntimeState>.Failure(valid.Error!)
            : Result<NpcObjectiveRuntimeState>.Success(state);
    }

    private static bool HasOnlyFields(JsonObject value, params string[] fields)
        => value.Count == fields.Length
            && fields.All(field => value.ContainsKey(field));

    private static bool TryInt64(JsonNode? node, out long value)
    {
        value = 0;
        return node is JsonValue jsonValue && jsonValue.TryGetValue<long>(out value);
    }

    private static Result<NpcObjectiveRuntimeState> Invalid(string message)
        => Result<NpcObjectiveRuntimeState>.Failure(new Error(
            "ai.npc_objective_runtime_invalid", message, ErrorSeverity.Error));
}
