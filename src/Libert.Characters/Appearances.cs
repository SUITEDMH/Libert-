using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Characters;

/// <summary>
/// Reads and changes the descriptive appearance of characters. Features
/// are keyed: recording a feature that already exists replaces its value,
/// so a key can never appear twice. Only characters exist as targets — an
/// unknown entity refuses before anything is written.
/// </summary>
public static class Appearances
{
    /// <summary>Features of a character, in insertion order.</summary>
    public static Result<ImmutableArray<AppearanceFeature>> FeaturesOf(
        EntityStore store, EntityId character)
    {
        ArgumentNullException.ThrowIfNull(store);

        var current = store.Get<Appearance>(character);
        if (current.IsSuccess)
            return Result<ImmutableArray<AppearanceFeature>>.Success(
                current.Value.Features);
        if (current.Error?.Code == "entity.component_missing")
            return Result<ImmutableArray<AppearanceFeature>>.Success(
                ImmutableArray<AppearanceFeature>.Empty);
        return Result<ImmutableArray<AppearanceFeature>>.Failure(
            current.Error!);
    }

    /// <summary>
    /// Records one feature, replacing the value if the key already exists.
    /// Refuses an unknown entity, an empty feature id and an empty value.
    /// </summary>
    public static Result Set(
        EntityStore store, EntityId character,
        ContentId feature, string value)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (!store.Contains(character))
            return Failure("entity.unknown",
                $"Entity '{character}' does not exist.");
        if (string.IsNullOrWhiteSpace(feature.Value))
            return Failure("appearance.invalid_feature",
                "A feature needs a non-empty content id.");
        if (string.IsNullOrWhiteSpace(value))
            return Failure("appearance.invalid_value",
                "A feature value cannot be empty.");
        value = value.Trim();

        var current = FeaturesOf(store, character);
        if (current.IsFailure)
            return Result.Failure(current.Error!);

        var features = current.Value;
        // Match by key: a record equality would compare the values too.
        var index = -1;
        for (var position = 0; position < features.Length; position++)
        {
            if (features[position].Feature == feature)
            {
                index = position;
                break;
            }
        }

        if (index >= 0)
            features = features.SetItem(index,
                new AppearanceFeature(feature, value));
        else
            features = features.Add(new AppearanceFeature(feature, value));

        return store.Set(character, new Appearance(features));
    }

    /// <summary>
    /// Forgets a feature. Refuses an unknown entity; a character without
    /// that feature is `appearance.missing`.
    /// </summary>
    public static Result Remove(
        EntityStore store, EntityId character, ContentId feature)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (!store.Contains(character))
            return Failure("entity.unknown",
                $"Entity '{character}' does not exist.");

        var current = FeaturesOf(store, character);
        if (current.IsFailure)
            return Result.Failure(current.Error!);
        var remaining = current.Value
            .Where(entry => entry.Feature != feature)
            .ToImmutableArray();
        if (remaining.Length == current.Value.Length)
            return Failure("appearance.missing",
                $"Feature '{feature}' is not recorded.");

        return store.Set(character, new Appearance(remaining));
    }

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));
}
