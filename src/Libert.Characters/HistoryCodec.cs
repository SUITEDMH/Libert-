using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Characters;

/// <summary>
/// Serialization contract of <see cref="LifeHistory"/>: the stable key
/// "character.history" and a reader that re-checks every entry — a
/// non-negative date and a valid kind — so a tampered save cannot carry
/// facts the rules would not allow.
/// </summary>
public sealed class HistoryCodec : IComponentCodec<LifeHistory>
{
    public ContentId Key { get; } = ContentId.Parse("character.history");

    public string Write(LifeHistory component)
    {
        var entries = new JsonArray();
        foreach (var entry in component.Entries)
        {
            if (entry.When.Ticks < 0)
                throw new InvalidOperationException(
                    $"A history fact cannot be dated {entry.When.Ticks}.");
            if (string.IsNullOrWhiteSpace(entry.Kind.Value)
                || !ContentId.TryParse(entry.Kind.Value, out _))
                throw new InvalidOperationException(
                    $"History kind '{entry.Kind}' is not a valid content id.");
            entries.Add(new JsonObject
            {
                ["when"] = entry.When.Ticks,
                ["kind"] = entry.Kind.Value
            });
        }

        return new JsonObject { ["entries"] = entries }.ToJsonString();
    }

    public Result<LifeHistory> Read(string json)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return Invalid("The history is not valid JSON.");
        }

        if (node is not JsonObject obj)
            return Invalid("The history must be a JSON object.");
        if (obj["entries"] is not JsonArray entriesArray)
            return Invalid("The history needs an entries array.");

        var entries = ImmutableArray.CreateBuilder<HistoryEntry>();
        foreach (var element in entriesArray)
        {
            if (element is not JsonObject entry)
                return Invalid("Every history fact must be an object.");
            if (entry["when"] is not JsonValue whenValue
                || !whenValue.TryGetValue<long>(out var when)
                || when < 0)
                return Invalid(
                    "A history fact needs a non-negative date.");
            if (entry["kind"] is not JsonValue kindValue
                || !kindValue.TryGetValue<string>(out var kindText)
                || !ContentId.TryParse(kindText, out var kind))
                return Invalid(
                    "A history fact needs a valid content id kind.");
            entries.Add(new HistoryEntry(new SimulationInstant(when), kind));
        }

        return Result<LifeHistory>.Success(new LifeHistory(
            entries.ToImmutable()));
    }

    private static Result<LifeHistory> Invalid(string message)
        => Result<LifeHistory>.Failure(new Error(
            "character.history_invalid", message, ErrorSeverity.Error));
}
