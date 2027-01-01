using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.AI;

/// <summary>Versioned, strict session codec for <see cref="NpcMemory"/>.</summary>
public sealed class NpcMemoryCodec : IComponentCodec<NpcMemory>
{
    public ContentId Key { get; } = ContentId.Parse("ai.npc_memory");

    public string Write(NpcMemory component)
    {
        var valid = component.Validate();
        if (valid.IsFailure)
            throw new InvalidOperationException(valid.Error!.Message);

        var entries = new JsonArray();
        foreach (var entry in component.Entries.IsDefaultOrEmpty
                     ? System.Collections.Immutable.ImmutableArray<NpcMemoryEntry>.Empty
                     : component.Entries)
        {
            entries.Add(new JsonObject
            {
                ["habit_id"] = entry.HabitId.Value,
                ["importance"] = entry.Importance,
                ["utility"] = entry.Utility,
                ["recorded_at_ticks"] = entry.RecordedAtTicks,
                ["sequence"] = entry.Sequence
            });
        }
        return new JsonObject { ["version"] = 1, ["entries"] = entries }.ToJsonString();
    }

    public Result<NpcMemory> Read(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json,
                new JsonDocumentOptions { AllowDuplicateProperties = false });
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return Invalid("The memory must be a JSON object.");
            var root = document.RootElement;
            if (root.EnumerateObject().Count() != 2
                || !root.TryGetProperty("version", out var version)
                || version.ValueKind != JsonValueKind.Number
                || !version.TryGetInt32(out var versionNumber) || versionNumber != 1
                || !root.TryGetProperty("entries", out var entries)
                || entries.ValueKind != JsonValueKind.Array)
                return Invalid("The memory fields are invalid.");

            var values = System.Collections.Immutable.ImmutableArray.CreateBuilder<NpcMemoryEntry>();
            foreach (var element in entries.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object
                    || element.EnumerateObject().Count() != 5
                    || !element.TryGetProperty("habit_id", out var habit)
                    || habit.ValueKind != JsonValueKind.String
                    || !ContentId.TryParse(habit.GetString(), out var habitId)
                    || !ReadInt32(element, "importance", out var importance)
                    || !ReadInt32(element, "utility", out var utility)
                    || !ReadInt64(element, "recorded_at_ticks", out var recordedAt)
                    || !ReadInt64(element, "sequence", out var sequence))
                    return Invalid("A memory entry is invalid.");
                values.Add(new NpcMemoryEntry(habitId, importance, utility, recordedAt, sequence));
            }

            var memory = new NpcMemory(values.ToImmutable());
            var valid = memory.Validate();
            return valid.IsFailure
                ? Result<NpcMemory>.Failure(valid.Error!)
                : Result<NpcMemory>.Success(memory);
        }
        catch (Exception exception) when (exception is JsonException
            or ArgumentNullException or FormatException or InvalidOperationException)
        {
            return Invalid(exception.Message);
        }
    }

    private static bool ReadInt32(JsonElement element, string name, out int value)
    {
        value = 0;
        return element.TryGetProperty(name, out var raw)
            && raw.ValueKind == JsonValueKind.Number && raw.TryGetInt32(out value);
    }

    private static bool ReadInt64(JsonElement element, string name, out long value)
    {
        value = 0;
        return element.TryGetProperty(name, out var raw)
            && raw.ValueKind == JsonValueKind.Number && raw.TryGetInt64(out value);
    }

    private static Result<NpcMemory> Invalid(string message)
        => Result<NpcMemory>.Failure(new Error(
            "ai.npc_memory_invalid", message, ErrorSeverity.Error));
}
