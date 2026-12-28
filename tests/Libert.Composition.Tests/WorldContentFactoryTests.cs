using System.Collections.Immutable;
using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;
using Libert.World;

namespace Libert.Composition.Tests;

public sealed class WorldContentFactoryTests
{
    [Fact]
    public void Materialize_ResolvesParentsScalesAndRegionState()
    {
        var catalog = ContentCatalog.Load("""
            {
              "version": 1, "date": "2026-12-23", "contents": [],
              "world": {
                "scales": [
                  { "id": "test.scale.base", "world_units_per_cell": { "value": 1 } },
                  { "id": "test.scale.fine", "world_units_per_cell": { "value": 0.5 } }
                ],
                "zones": [
                  { "id": "test.zone.child", "name": "child", "parent": "test.zone.root",
                    "scale": "test.scale.fine",
                    "bounds": { "min_x": 10, "min_y": 10, "max_x": 20, "max_y": 20 } },
                  { "id": "test.zone.root", "name": "root", "scale": "test.scale.base",
                    "bounds": { "min_x": 0, "min_y": 0, "max_x": 100, "max_y": 100 } }
                ],
                "regions": [
                  { "id": "test.region.base", "name": "base",
                    "bounds": { "min_x": 0, "min_y": 0, "max_x": 100, "max_y": 100 },
                    "zones": [ "test.zone.child" ],
                    "initial_simulation": { "last_completed_instant_ticks": 8, "random_state": 3 } }
                ]
              }
            }
            """);
        Assert.True(catalog.IsSuccess, catalog.Error?.Message);
        var store = new EntityStore();

        var result = WorldContentFactory.Materialize(store, catalog.Value.WorldContent);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(3, store.Count);
        var root = result.Value.Zones[ContentId.Parse("test.zone.root")];
        var child = result.Value.Zones[ContentId.Parse("test.zone.child")];
        var region = result.Value.Regions[ContentId.Parse("test.region.base")];
        Assert.Equal(root, store.Get<Zone>(child).Value.Parent);
        Assert.Equal(ContentId.Parse("test.zone.child"),
            store.GetEntity(child).Value.DefinitionId);
        Assert.Equal(1, store.GetEntity(child).Value.DefinitionVersion);
        Assert.Equal(ContentId.Parse("test.region.base"),
            store.GetEntity(region).Value.DefinitionId);
        Assert.Equal(1, store.GetEntity(region).Value.DefinitionVersion);
        Assert.Equal(0.5m, store.Get<Zone>(child).Value.Scale.WorldUnitsPerCell);
        Assert.Equal(new[] { child }, store.Get<WorldRegion>(region).Value.Zones.ToArray());
        Assert.Equal(new RegionSimulationState(new SimulationInstant(8), 3),
            Regions.GetSimulationState(store, region).Value);
        Assert.Equal(child, Zones.At(store, new WorldPosition(15, 15)).Value);
    }

    [Fact]
    public void Materialize_ReusesStampedEntitiesWithoutCreatingCopies()
    {
        var catalog = ContentCatalog.Load("""
            {
              "version": 1, "date": "2026-12-23", "contents": [],
              "world": {
                "scales": [ { "id": "test.scale.base",
                  "world_units_per_cell": { "value": 1 } } ],
                "zones": [ { "id": "test.zone.root", "name": "root",
                  "scale": "test.scale.base",
                  "bounds": { "min_x": 0, "min_y": 0, "max_x": 100, "max_y": 100 } } ],
                "regions": [ { "id": "test.region.base", "name": "base",
                  "bounds": { "min_x": 0, "min_y": 0, "max_x": 100, "max_y": 100 },
                  "zones": [ "test.zone.root" ] } ]
              }
            }
            """);
        Assert.True(catalog.IsSuccess, catalog.Error?.Message);
        var store = new EntityStore();
        var zoneId = ContentId.Parse("test.zone.root");
        var regionId = ContentId.Parse("test.region.base");
        var zone = Zones.Create(store, "root", new ZoneBounds(0, 0, 100, 100),
            scale: ZoneScale.Identity, definitionId: zoneId, definitionVersion: 1).Value;
        var region = Regions.Create(store, "base", new ZoneBounds(0, 0, 100, 100),
            zones: [zone], definitionId: regionId, definitionVersion: 1).Value;

        var result = WorldContentFactory.Materialize(store, catalog.Value.WorldContent);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(2, store.Count);
        Assert.Equal(zone, result.Value.Zones[zoneId]);
        Assert.Equal(region, result.Value.Regions[regionId]);
        Assert.Equal(zone, store.Get<WorldRegion>(region).Value.Zones.Single());
    }

    [Fact]
    public void Materialize_RollsBackZonesWhenOneCreationFails()
    {
        var store = new EntityStore();
        Assert.True(Zones.Create(store, "existing", new ZoneBounds(0, 0, 10, 10)).IsSuccess);
        var world = new WorldContentDefinitions(
            ImmutableArray<WorldScaleDefinition>.Empty,
            ImmutableArray.Create(
                Zone("test.zone.ok", new ZoneBounds(20, 20, 30, 30)),
                Zone("test.zone.bad", new ZoneBounds(0, 0, 10, 10))),
            ImmutableArray<WorldRegionDefinition>.Empty);

        var result = WorldContentFactory.Materialize(store, world);

        Assert.True(result.IsFailure);
        Assert.Equal("world.overlapping_zone", result.Error?.Code);
        Assert.Equal(1, store.Count);
    }

    [Fact]
    public void Materialize_RollsBackZonesWhenRegionCreationFails()
    {
        var store = new EntityStore();
        var world = new WorldContentDefinitions(
            ImmutableArray<WorldScaleDefinition>.Empty,
            ImmutableArray.Create(Zone("test.zone.x", new ZoneBounds(10, 10, 20, 20))),
            ImmutableArray.Create(new WorldRegionDefinition(
                Id("test.region.bad"), "bad", new ZoneBounds(0, 0, 5, 5), null,
                [Id("test.zone.x")], RegionSimulationState.Initial)));

        var result = WorldContentFactory.Materialize(store, world);

        Assert.True(result.IsFailure);
        Assert.Equal("world.region_zone_outside", result.Error?.Code);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void Materialize_RollbackPreservesReusedEntitiesAndRemovesNewOnes()
    {
        var store = new EntityStore();
        var reusedDefinition = Id("test.zone.reused");
        var reused = Zones.Create(store, "test.zone.reused",
            new ZoneBounds(0, 0, 10, 10), definitionId: reusedDefinition,
            definitionVersion: 1).Value;
        var world = new WorldContentDefinitions(
            ImmutableArray<WorldScaleDefinition>.Empty,
            ImmutableArray.Create(
                Zone("test.zone.new", new ZoneBounds(20, 20, 30, 30)),
                Zone("test.zone.reused", new ZoneBounds(0, 0, 10, 10)),
                Zone("test.zone.bad", new ZoneBounds(5, 5, 15, 15))),
            ImmutableArray<WorldRegionDefinition>.Empty);

        var result = WorldContentFactory.Materialize(store, world);

        Assert.True(result.IsFailure);
        Assert.Equal("world.overlapping_zone", result.Error?.Code);
        Assert.Equal(1, store.Count);
        Assert.True(store.Contains(reused));
    }

    [Fact]
    public void Materialize_RefusesDuplicateIdsAcrossWorldCategories()
    {
        var store = new EntityStore();
        var world = new WorldContentDefinitions(
            ImmutableArray.Create(new WorldScaleDefinition(
                Id("test.same"), ZoneScale.Identity)),
            ImmutableArray.Create(Zone("test.same", new ZoneBounds(0, 0, 1, 1))),
            ImmutableArray<WorldRegionDefinition>.Empty);

        var result = WorldContentFactory.Materialize(store, world);

        Assert.True(result.IsFailure);
        Assert.Equal("content.duplicate_id", result.Error?.Code);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void Materialize_NullWorldDoesNotTouchTheStore()
    {
        var store = new EntityStore();
        var result = WorldContentFactory.Materialize(store, null);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Empty(result.Value.Zones);
        Assert.Empty(result.Value.Regions);
        Assert.Equal(0, store.Count);
    }

    private static WorldZoneDefinition Zone(string id, ZoneBounds bounds)
        => new(Id(id), id, bounds, null, null, false, TerrainKind.Plain);

    private static ContentId Id(string value) => ContentId.Parse(value);
}
