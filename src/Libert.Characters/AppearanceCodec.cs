using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Characters;

/// <summary>
/// Serialization contract of <see cref="Appearance"/>: the stable key
/// "character.appearance" and a reader that re-checks every feature — a
/// valid id, a non-empty value and no duplicated key — so a tampered save
/// cannot carry a description the rules would not allow.
/// </summary>
public sealed class AppearanceCodec : IComponentCodec<Appearance>
{
    public ContentId Key { get; } = ContentId.Parse("character.appearance");

    public string Write(Appearance component)
    {
        var seen = new HashSet<ContentId>();
        var features = new JsonArray();
        foreach (var entry in component.Features)
        {
            if (string.IsNullOrWhiteSpace(entry.Feature.Value)
                || !ContentId.TryParse(entry.Feature.Value, out _))
                throw new InvalidOperationException(
                    $"Feature '{entry.Feature}' is not a valid content id.");
            if (string.IsNullOrWhiteSpace(entry.Value))
                throw new InvalidOperationException(
                    $"Feature '{entry.Feature}' has an empty value.");
            if (!seen.Add(entry.Feature))
                throw new InvalidOperationException(
                    $"Feature '{entry.Feature}' appears twice.");
            features.Add(new JsonObject
            {
                ["feature"] = entry.Feature.Value,
                ["value"] = entry.Value
            });
        }

        return new JsonObject { ["features"] = features }.ToJsonString();
    }

    public Result<Appearance> Read(string json)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return Invalid("The appearance is not valid JSON.");
        }

        if (node is not JsonObject obj)
            return Invalid("The appearance must be a JSON object.");
        if (obj["features"] is not JsonArray featuresArray)
            return Invalid("The appearance needs a features array.");

        var features = ImmutableArray.CreateBuilder<AppearanceFeature>();
        var seen = new HashSet<ContentId>();
        foreach (var element in featuresArray)
        {
            if (element is not JsonObject entry)
                return Invalid("Every feature must be an object.");
            if (entry["feature"] is not JsonValue featureValue
                || !featureValue.TryGetValue<string>(out var featureText)
                || !ContentId.TryParse(featureText, out var feature))
                return Invalid("Every feature needs a valid content id.");
            if (entry["value"] is not JsonValue valueValue
                || !valueValue.TryGetValue<string>(out var value)
                || string.IsNullOrWhiteSpace(value))
                return Invalid(
                    $"Feature '{feature}' needs a non-empty value.");
            if (!seen.Add(feature))
                return Invalid($"Feature '{feature}' appears twice.");
            features.Add(new AppearanceFeature(feature, value));
        }

        return Result<Appearance>.Success(new Appearance(
            features.ToImmutable()));
    }

    private static Result<Appearance> Invalid(string message)
        => Result<Appearance>.Failure(new Error(
            "character.appearance_invalid", message, ErrorSeverity.Error));
}
