using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Characters;

/// <summary>
/// Serialization contract of <see cref="Personality"/>: the stable key
/// "character.personality" and a reader that re-checks every trait id and
/// refuses duplicates, so a tampered save cannot carry a trait set the
/// rules would not allow.
/// </summary>
public sealed class PersonalityCodec : IComponentCodec<Personality>
{
    public ContentId Key { get; } = ContentId.Parse("character.personality");

    public string Write(Personality component)
    {
        var seen = new HashSet<ContentId>();
        var traits = new JsonArray();
        foreach (var trait in component.Traits)
        {
            if (string.IsNullOrWhiteSpace(trait.Value)
                || !ContentId.TryParse(trait.Value, out _))
                throw new InvalidOperationException(
                    $"Trait '{trait}' is not a valid content id.");
            if (!seen.Add(trait))
                throw new InvalidOperationException(
                    $"Trait '{trait}' appears twice.");
            traits.Add(trait.Value);
        }

        return new JsonObject { ["traits"] = traits }.ToJsonString();
    }

    public Result<Personality> Read(string json)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return Invalid("The personality is not valid JSON.");
        }

        if (node is not JsonObject obj)
            return Invalid("The personality must be a JSON object.");
        if (obj["traits"] is not JsonArray traitsArray)
            return Invalid("The personality needs a traits array.");

        var traits = ImmutableArray.CreateBuilder<ContentId>();
        var seen = new HashSet<ContentId>();
        foreach (var element in traitsArray)
        {
            if (element is not JsonValue value
                || !value.TryGetValue<string>(out var traitText)
                || !ContentId.TryParse(traitText, out var trait))
                return Invalid("Every trait must be a valid content id.");
            if (!seen.Add(trait))
                return Invalid($"Trait '{trait}' appears twice.");
            traits.Add(trait);
        }

        return Result<Personality>.Success(new Personality(
            traits.ToImmutable()));
    }

    private static Result<Personality> Invalid(string message)
        => Result<Personality>.Failure(new Error(
            "character.personality_invalid", message, ErrorSeverity.Error));
}
