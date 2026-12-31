using System.Text.Json;
using System.Text.Json.Nodes;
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
            ? JsonNode.Parse(_objectiveCodec.Write(value))
            : null;
        return new JsonObject
        {
            ["needs"] = JsonNode.Parse(_needsCodec.Write(component.Needs)),
            ["objective"] = objective
        }.ToJsonString();
    }

    public Result<NpcObjectiveState> Read(string json)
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
            return Invalid("The objective state JSON cannot be null.");
        }

        if (node is not JsonObject obj
            || !obj.ContainsKey("needs")
            || !obj.ContainsKey("objective"))
            return Invalid("The state needs and objective fields are required.");

        var needs = _needsCodec.Read(obj["needs"]?.ToJsonString() ?? "null");
        if (needs.IsFailure)
            return Result<NpcObjectiveState>.Failure(needs.Error!);

        NpcObjective? objective = null;
        if (obj["objective"] is not null)
        {
            var readObjective = _objectiveCodec.Read(obj["objective"]!.ToJsonString());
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

    private static Result<NpcObjectiveState> Invalid(string message)
        => Result<NpcObjectiveState>.Failure(new Error(
            "ai.npc_objective_state_invalid", message, ErrorSeverity.Error));
}
