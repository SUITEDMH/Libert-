using System.Collections.Immutable;
using Libert.Core.Entities;

namespace Libert.Characters;

/// <summary>
/// Active conflicts formed by one family, in insertion order. As for
/// alliances, reads also inspect incoming links to preserve symmetry without
/// storing the same conflict twice.
/// </summary>
public sealed record FamilyConflicts(ImmutableArray<FamilyConflictLink> Links)
    : IEntityComponent
{
    public static FamilyConflicts Empty { get; } = new([]);
}
