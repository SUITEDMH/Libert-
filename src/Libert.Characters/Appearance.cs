using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;

namespace Libert.Characters;

/// <summary>One descriptive feature of a character's appearance.</summary>
public readonly record struct AppearanceFeature(
    ContentId Feature,
    string Value);

/// <summary>
/// Descriptive appearance of one character: which feature says what, in
/// insertion order — a stable, key-valued description a later renderer or
/// interface can read (ARCH-001 §9, apparence logique). Feature keys are
/// content ids; their definitions belong to the content system, which does
/// not exist yet. Immutable: the service replaces the whole component, so
/// a capture always sees one consistent value. A character with no
/// component simply has no recorded feature. Record equality compares
/// <see cref="Features"/> by backing array: compare the features
/// element-wise, not the record.
/// </summary>
public sealed record Appearance(ImmutableArray<AppearanceFeature> Features)
    : IEntityComponent
{
    public static Appearance Empty { get; } = new([]);
}
