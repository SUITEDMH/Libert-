using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.AI;

/// <summary>
/// Strict autonomous codec for the logical state compared between levels.
/// It does not modify the session codec registry.
/// </summary>
public sealed class NpcObjectiveStateCodec
{
    private readonly NpcObjectiveCodec _objectiveCodec = new();
    private readonly NeedsCodec _needsCodec = new();

    public ContentId Key { get; } = ContentId.Parse("ai.npc_objective_state");

    public string Write(NpcObjectiveState component)
    {
        var valid = NpcObjectiveRules.ValidateState(component);
        if (valid.IsFailure)
            throw new InvalidOperationException(valid.Error!.Message);

        JsonNode? objective = component.Objective is { } value
            ? _objectiveCodec.WriteObject(value)
            : null;
        return new JsonObject
        {
            ["needs"] = _needsCodec.WriteObject(component.Needs),
            ["objective"] = objective
        }.ToJsonString();
    }

    public Result<NpcObjectiveState> Read(string json)
    {
        if (!ComponentCodecJson.TryParse(json, out var document) || document is null)
            return Invalid("The objective state JSON is not valid, unambiguous JSON.");

        using (document)
        {
            var root = document.RootElement;
            if (!ComponentCodecJson.HasClosedProperties(root, ["needs", "objective"]))
                return Invalid("The state needs and objective fields are required and unique.");

            root.TryGetProperty("needs", out var needsElement);
            var needs = _needsCodec.Read(needsElement);
            if (needs.IsFailure)
                return Result<NpcObjectiveState>.Failure(needs.Error!);

            root.TryGetProperty("objective", out var objectiveElement);
            NpcObjective? objective = null;
            if (objectiveElement.ValueKind != System.Text.Json.JsonValueKind.Null)
            {
                var readObjective = _objectiveCodec.Read(objectiveElement);
                if (readObjective.IsFailure)
                    return Result<NpcObjectiveState>.Failure(readObjective.Error!);
                objective = readObjective.Value;
            }

            var state = new NpcObjectiveState(needs.Value, objective);
            var valid = NpcObjectiveRules.ValidateState(state);
            return valid.IsFailure
                ? Result<NpcObjectiveState>.Failure(valid.Error!)
                : Result<NpcObjectiveState>.Success(state);
        }
    }

    private static Result<NpcObjectiveState> Invalid(string message)
        => Result<NpcObjectiveState>.Failure(new Error(
            "ai.npc_objective_state_invalid", message, ErrorSeverity.Error));
}
