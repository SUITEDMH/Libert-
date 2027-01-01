using System.Collections.Immutable;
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
        ArgumentNullException.ThrowIfNull(component);
        if (component.Entries.IsDefault)
            throw new InvalidOperationException("The history entries must be initialized.");
        var sourceEntries = component.Entries;
        var entries = new JsonArray();
        foreach (var entry in sourceEntries)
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
        if (!ComponentCodecJson.TryParse(json, out var document) || document is null)
            return Invalid("The history is not valid, unambiguous JSON.");

        using (document)
        {
            var root = document.RootElement;
            if (!ComponentCodecJson.HasClosedProperties(root, ["entries"])
                || !root.TryGetProperty("entries", out var entriesArray)
                || entriesArray.ValueKind != System.Text.Json.JsonValueKind.Array)
                return Invalid("The history needs only an entries array.");

            var entries = ImmutableArray.CreateBuilder<HistoryEntry>(
                entriesArray.GetArrayLength());
            foreach (var element in entriesArray.EnumerateArray())
            {
                if (!ComponentCodecJson.HasClosedProperties(element, ["when", "kind"])
                    || !ComponentCodecJson.TryGetInt64(element, "when", out var when)
                    || when < 0
                    || !ComponentCodecJson.TryGetString(element, "kind", out var kindText)
                    || !ContentId.TryParse(kindText, out var kind))
                    return Invalid("A history fact is invalid or ambiguous.");

                entries.Add(new HistoryEntry(new SimulationInstant(when), kind));
            }

            return Result<LifeHistory>.Success(new LifeHistory(entries.ToImmutable()));
        }
    }

    private static Result<LifeHistory> Invalid(string message)
        => Result<LifeHistory>.Failure(new Error(
            "character.history_invalid", message, ErrorSeverity.Error));
}
