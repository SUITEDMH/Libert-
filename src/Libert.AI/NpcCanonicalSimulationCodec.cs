using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.AI;

/// <summary>Strict codec for the canonical NPC clock and opt-in marker.</summary>
public sealed class NpcCanonicalSimulationCodec : IComponentCodec<NpcCanonicalSimulation>
{
    public ContentId Key { get; } = ContentId.Parse("ai.npc_canonical_simulation");

    public string Write(NpcCanonicalSimulation component)
    {
        if (component.LogicalTicks < 0)
            throw new InvalidOperationException("The canonical NPC clock cannot be negative.");
        return new JsonObject
        {
            ["version"] = NpcCanonicalSimulation.Version,
            ["logicalTicks"] = component.LogicalTicks
        }.ToJsonString();
    }

    public Result<NpcCanonicalSimulation> Read(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json,
                new JsonDocumentOptions { AllowDuplicateProperties = false });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || root.EnumerateObject().Count() != 2
                || !root.TryGetProperty("version", out var version)
                || version.ValueKind != JsonValueKind.Number
                || !version.TryGetInt32(out var versionNumber)
                || versionNumber != NpcCanonicalSimulation.Version
                || !root.TryGetProperty("logicalTicks", out var ticks)
                || ticks.ValueKind != JsonValueKind.Number
                || !ticks.TryGetInt64(out var logicalTicks) || logicalTicks < 0)
                return Invalid("The canonical NPC clock is invalid.");
            return Result<NpcCanonicalSimulation>.Success(
                new NpcCanonicalSimulation(logicalTicks));
        }
        catch (Exception exception) when (exception is JsonException
            or ArgumentNullException or InvalidOperationException)
        {
            return Invalid(exception.Message);
        }
    }

    private static Result<NpcCanonicalSimulation> Invalid(string message)
        => Result<NpcCanonicalSimulation>.Failure(new Error(
            "ai.npc_canonical_simulation_invalid", message, ErrorSeverity.Error));
}
