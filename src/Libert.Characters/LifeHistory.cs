using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;

namespace Libert.Characters;

/// <summary>One selected fact of a character's life, with its kind and date.</summary>
public readonly record struct HistoryEntry(
    SimulationInstant When,
    ContentId Kind);

/// <summary>
/// Selected history of one character: the facts of the life the character
/// actually carries, in the order they were recorded — a curated subset,
/// not every event of the simulation (ARCH-001 §9). Immutable and
/// append-only: the service replaces the whole component, so a capture
/// always sees one consistent value. A character with no component has no
/// recorded history yet. Record equality compares <see cref="Entries"/>
/// by backing array: compare the entries element-wise, not the record.
/// </summary>
public sealed record LifeHistory(ImmutableArray<HistoryEntry> Entries)
    : IEntityComponent
{
    public static LifeHistory Empty { get; } = new([]);
}
