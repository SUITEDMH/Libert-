using System.Collections.Immutable;
using Libert.Characters;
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
/// A gatherable node declared by the world document. The item is an ordinary
/// content entry; the region and canonical position make its placement explicit.
/// Quantity is what is present at creation and capacity is what regrowth may restore.
/// </summary>
public sealed record WorldResourceDefinition(
    ContentId Id,
    ContentId Item,
    ContentId Region,
    WorldPosition Position,
    int Quantity,
    int Capacity)
{
    /// <summary>The same upper bound as the runtime resource-node codec.</summary>
    public const int MaxQuantity = 1000;
}

/// <summary>A social family and the non-player characters declared in it.</summary>
public sealed record WorldFamilyDefinition(
    ContentId Id,
    string Name,
    ImmutableArray<WorldCharacterDefinition> Members);

/// <summary>A character definition created with its family and initial location.</summary>
public sealed record WorldCharacterDefinition(
    ContentId Id,
    string Name,
    FamilyRole Role,
    WorldPosition Position,
    bool Walker);

/// <summary>
/// Optional world data in a version-1 content document. The ordinary contents
/// array and its categories are unchanged; old documents simply have no block.
/// Resources and Families are init-only additions so existing constructors and
/// legacy callers keep explicitly empty arrays rather than default immutable arrays.
/// </summary>
public sealed record WorldContentDefinitions(
    ImmutableArray<WorldScaleDefinition> Scales,
    ImmutableArray<WorldZoneDefinition> Zones,
    ImmutableArray<WorldRegionDefinition> Regions)
{
    public ImmutableArray<WorldResourceDefinition> Resources { get; init; }
        = ImmutableArray<WorldResourceDefinition>.Empty;

    public ImmutableArray<WorldFamilyDefinition> Families { get; init; }
        = ImmutableArray<WorldFamilyDefinition>.Empty;

    public ContentId? PlayerFamily { get; init; }

    public FamilyRole? PlayerRole { get; init; }
}
