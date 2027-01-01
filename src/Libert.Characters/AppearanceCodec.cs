using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Characters;

/// <summary>
/// Serialization contract of <see cref="Appearance"/>: the stable key
/// "character.appearance". The strict reader validates every feature and
/// refuses duplicate keys, duplicate object fields and unknown fields.
/// </summary>
public sealed class AppearanceCodec : IComponentCodec<Appearance>
{
    public ContentId Key { get; } = ContentId.Parse("character.appearance");

    public string Write(Appearance component)
    {
        ArgumentNullException.ThrowIfNull(component);
        if (component.Features.IsDefault)
            throw new InvalidOperationException("The appearance features must be initialized.");

        var seen = new HashSet<ContentId>(component.Features.Length);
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
        if (!ComponentCodecJson.TryParse(json, out var document) || document is null)
            return Invalid("The appearance is not valid, unambiguous JSON.");

        using (document)
        {
            var root = document.RootElement;
            if (!ComponentCodecJson.HasClosedProperties(root, ["features"])
                || !root.TryGetProperty("features", out var featuresArray)
                || featuresArray.ValueKind != JsonValueKind.Array)
                return Invalid("The appearance must hold only a features array.");

            var features = ImmutableArray.CreateBuilder<AppearanceFeature>(
                featuresArray.GetArrayLength());
            var seen = new HashSet<ContentId>(featuresArray.GetArrayLength());
            foreach (var element in featuresArray.EnumerateArray())
            {
                if (!ComponentCodecJson.HasClosedProperties(element, ["feature", "value"])
                    || !ComponentCodecJson.TryGetString(element, "feature", out var featureText)
                    || featureText is null
                    || !ContentId.TryParse(featureText, out var feature)
                    || !ComponentCodecJson.TryGetString(element, "value", out var value)
                    || string.IsNullOrWhiteSpace(value)
                    || !seen.Add(feature))
                    return Invalid("Every appearance feature is invalid or ambiguous.");
                features.Add(new AppearanceFeature(feature, value));
            }

            return Result<Appearance>.Success(new Appearance(features.ToImmutable()));
        }
    }

    private static Result<Appearance> Invalid(string message)
        => Result<Appearance>.Failure(new Error(
            "character.appearance_invalid", message, ErrorSeverity.Error));
}
