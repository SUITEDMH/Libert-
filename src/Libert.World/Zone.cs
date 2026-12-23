using Libert.Core.Entities;
using Libert.Core.Identity;

namespace Libert.World;

/// <summary>
/// A named region of the world, stored as a plain entity so it is captured
/// and restored with everything else. The optional parent forms a hierarchy:
/// a child is always created inside its parent, which makes cycles
/// impossible by construction. Cross-zone rules — containment, overlap —
/// are enforced when zones are created, not re-derived from the data.
/// </summary>
public sealed record Zone(
    string Name, ZoneBounds Bounds, EntityId? Parent) : IEntityComponent;
