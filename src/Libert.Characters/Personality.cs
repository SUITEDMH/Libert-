using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;

namespace Libert.Characters;

/// <summary>
/// Personality traits of one character: which traits the character carries,
/// in insertion order — not their strength. Trait definitions and weights
/// belong to the content system, which does not exist yet; this is the
/// stable set a decision system can read (ARCH-001 §9). Immutable: the
/// service replaces the whole component, so a capture always sees one
/// consistent value. A character with no component simply has no traits.
/// Record equality compares <see cref="Traits"/> by backing array: compare
/// the traits element-wise, not the record.
/// </summary>
public sealed record Personality(ImmutableArray<ContentId> Traits)
    : IEntityComponent
{
    public static Personality Empty { get; } = new([]);
}
