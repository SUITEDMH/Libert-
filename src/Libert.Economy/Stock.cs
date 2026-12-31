using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;

namespace Libert.Economy;

/// <summary>One resource line of a stock: which content and how many.</summary>
public readonly record struct StockLine(ContentId Resource, long Quantity);

/// <summary>
/// Resources held by one entity, in insertion order and one line per
/// resource: the service merges and removes lines, a capture always sees
/// one consistent value. A character with no component holds nothing.
/// Record equality compares <see cref="Lines"/> by backing array: compare
/// the lines element-wise, not the record. Production, markets and inheritance
/// share this base (ARCH-001 §7); the same component also represents a
/// family patrimony when attached to a family entity.
/// </summary>
public sealed record Stock(ImmutableArray<StockLine> Lines)
    : IEntityComponent
{
    public static Stock Empty { get; } = new([]);
}
