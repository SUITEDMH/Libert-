using Libert.Core.Entities;
using Libert.Core.Time;

namespace Libert.Economy;

/// <summary>
/// Marks the one-time settlement of a deceased character's personal stock.
/// Keeping the marker makes repeated death passes and restored saves safe.
/// </summary>
public sealed record InheritanceSettlement(SimulationInstant SettledAt)
    : IEntityComponent;
