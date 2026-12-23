using System.Collections.Immutable;
using Libert.Core.Entities;

namespace Libert.Characters;

/// <summary>
/// Outgoing relations of one character, in insertion order. Immutable: the
/// service replaces the whole component, so a capture always sees one
/// consistent value. A character with no component simply has no relations.
/// Record equality compares <see cref="Links"/> by backing array: compare
/// the links element-wise, not the record.
/// </summary>
public sealed record SocialRelations(ImmutableArray<RelationLink> Links)
    : IEntityComponent
{
    public static SocialRelations Empty { get; } = new([]);
}
