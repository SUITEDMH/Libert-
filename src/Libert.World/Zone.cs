using Libert.Core.Entities;
using Libert.Core.Identity;

namespace Libert.World;

/// <summary>
/// A named region of the world, stored as a plain entity so it is captured
/// and restored with everything else. The optional parent forms a hierarchy:
/// a child is always created inside its parent, which makes cycles
/// impossible by construction. Cross-zone rules — containment, overlap —
/// are enforced when zones are created, not re-derived from the data.
/// The collision flag marks a zone nothing may step into: water, walls,
/// any forbidden ground. It defaults to false, so zones saved before the
/// flag existed stay walkable. The terrain says what the ground is made of,
/// and defaults to plain for the same reason. The scale describes the local
/// projection only: bounds and positions remain in canonical world units. It
/// defaults to the identity scale, including when reading a legacy zone.
/// </summary>
public sealed record Zone(
    string Name,
    ZoneBounds Bounds,
    EntityId? Parent,
    bool BlocksMovement = false,
    TerrainKind Terrain = TerrainKind.Plain) : IEntityComponent
{
    public ZoneScale Scale { get; init; } = ZoneScale.Identity;
}
