using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;

namespace Libert.World;

/// <summary>
/// A logical container for several existing zones. Bounds remain in canonical
/// world units; membership stores references, never copies of zone entities.
/// The region also carries its own simulation state, so grouping zones does
/// not make the session simulate those entities a second time.
/// </summary>
public sealed record WorldRegion(
    string Name,
    ZoneBounds Bounds,
    EntityId? Parent = null) : IEntityComponent
{
    /// <summary>Zone entity ids in deterministic creation order.</summary>
    public ImmutableArray<EntityId> Zones { get; init; } = [];

    /// <summary>Simulation cursor and random state private to this region.</summary>
    public RegionSimulationState Simulation { get; init; }
        = RegionSimulationState.Initial;
}
