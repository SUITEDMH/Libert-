using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;

namespace Libert.Characters;

/// <summary>One skill and the level the character holds in it.</summary>
public readonly record struct SkillLevel(ContentId Skill, int Level);

/// <summary>
/// Trained skills of one character: which skill at which level, in
/// insertion order. Levels run from 0 (untrained) to <see cref="MaxLevel"/>
/// on the same scale the rest of the engine uses; skill keys are content
/// ids, whose definitions belong to the content system, which does not
/// exist yet. Experience curves and how levels are earned belong to the
/// activity systems, not here. Immutable: the service replaces the whole
/// component, so a capture always sees one consistent value. A character
/// with no component simply has no trained skill. Record equality
/// compares <see cref="Levels"/> by backing array: compare the entries
/// element-wise, not the record.
/// </summary>
public sealed record SkillSet(ImmutableArray<SkillLevel> Levels)
    : IEntityComponent
{
    public const int MaxLevel = 100;

    public static SkillSet Empty { get; } = new([]);
}
