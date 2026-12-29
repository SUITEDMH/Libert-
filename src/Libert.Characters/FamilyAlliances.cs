using System.Collections.Immutable;
using Libert.Core.Entities;

namespace Libert.Characters;

/// <summary>
/// Alliances formed by one family, in insertion order. A family can have
/// several allies; the service also reads incoming links so the alliance is
/// symmetric without storing the same fact twice.
/// </summary>
public sealed record FamilyAlliances(ImmutableArray<FamilyAllianceLink> Links)
    : IEntityComponent
{
    public static FamilyAlliances Empty { get; } = new([]);
}
