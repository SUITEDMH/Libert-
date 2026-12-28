using System.Collections.Immutable;
using Libert.Core.Identity;
using Libert.World;

namespace Libert.Content;

/// <summary>A stable scale definition in the optional world content block.</summary>
public sealed record WorldScaleDefinition(ContentId Id, ZoneScale Scale);

/// <summary>A zone definition; references point to other world definitions.</summary>
public sealed record WorldZoneDefinition(
    ContentId Id,
    string Name,
    ZoneBounds Bounds,
    ContentId? Parent,
    ContentId? Scale,
    bool BlocksMovement,
    TerrainKind Terrain);

/// <summary>A logical region and its initial private simulation state.</summary>
public sealed record WorldRegionDefinition(
    ContentId Id,
    string Name,
    ZoneBounds Bounds,
    ContentId? Parent,
    ImmutableArray<ContentId> Zones,
    RegionSimulationState InitialSimulation);

/// <summary>
/// Optional world data in a version-1 content document. The ordinary contents
/// array and its categories are unchanged; old documents simply have no block.
/// </summary>
public sealed record WorldContentDefinitions(
    ImmutableArray<WorldScaleDefinition> Scales,
    ImmutableArray<WorldZoneDefinition> Zones,
    ImmutableArray<WorldRegionDefinition> Regions);
