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
            ? _objectiveCodec.WriteObject(value)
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
        if (!ComponentCodecJson.TryParse(json, out var document) || document is null)
            return Invalid("The runtime state JSON is not valid, unambiguous JSON.");

        using (document)
        {
            var root = document.RootElement;
            if (!ComponentCodecJson.HasClosedProperties(root,
                    ["objective", "level", "pendingTicks", "engineRemainder"]))
                return Invalid("The runtime state fields are required and unique.");

            if (!ComponentCodecJson.TryGetInt32(root, "level", out var level)
                || level is < 0 or > byte.MaxValue
                || !Enum.IsDefined(typeof(NpcSimulationLevel), (byte)level))
                return Invalid("The runtime level is invalid.");

            if (!ComponentCodecJson.TryGetInt64(root, "pendingTicks", out var pending)
                || !ComponentCodecJson.TryGetInt64(root, "engineRemainder", out var remainder))
                return Invalid("The runtime time fields must be whole logical ticks.");

            root.TryGetProperty("objective", out var objectiveElement);
            NpcObjective? objective = null;
            if (objectiveElement.ValueKind != JsonValueKind.Null)
            {
                var read = _objectiveCodec.Read(objectiveElement);
                if (read.IsFailure)
                    return Result<NpcObjectiveRuntimeState>.Failure(read.Error!);
                objective = read.Value;
            }

            var state = new NpcObjectiveRuntimeState(
                objective, (NpcSimulationLevel)(byte)level, pending, remainder);
            var valid = NpcObjectiveRuntimeStateRules.Validate(state);
            return valid.IsFailure
                ? Result<NpcObjectiveRuntimeState>.Failure(valid.Error!)
                : Result<NpcObjectiveRuntimeState>.Success(state);
        }
    }

    private static Result<NpcObjectiveRuntimeState> Invalid(string message)
        => Result<NpcObjectiveRuntimeState>.Failure(new Error(
            "ai.npc_objective_runtime_invalid", message, ErrorSeverity.Error));
}
