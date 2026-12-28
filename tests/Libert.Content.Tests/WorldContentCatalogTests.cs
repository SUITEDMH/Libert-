using Libert.Core.Identity;
using Libert.Core.Time;
using Libert.World;

namespace Libert.Content.Tests;

public sealed class WorldContentCatalogTests
{
    [Fact]
    public void LegacyDocument_HasNoWorldBlockAndKeepsVersionOne()
    {
        var result = ContentCatalog.Load("""
            { "version": 1, "date": "2026-12-23", "contents": [] }
            """);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(1, result.Value.Version);
        Assert.Null(result.Value.WorldContent);
    }

    [Fact]
    public void ValidWorldBlock_LoadsTypedScalesZonesAndRegions()
    {
        var result = ContentCatalog.Load(Document("""
            {
              "scales": [
                { "id": "test.scale.base", "world_units_per_cell": { "value": 1, "min": 0.5, "max": 2 } },
                { "id": "test.scale.fine", "world_units_per_cell": { "value": 0.5 } }
              ],
              "zones": [
                { "id": "test.zone.root", "name": "root", "scale": "test.scale.base",
                  "bounds": { "min_x": 0, "min_y": 0, "max_x": 100, "max_y": 100 } },
                { "id": "test.zone.child", "name": "child", "parent": "test.zone.root",
                  "scale": "test.scale.fine", "blocks_movement": true, "terrain": "water",
                  "bounds": { "min_x": 10, "min_y": 10, "max_x": 20, "max_y": 20 } }
              ],
              "regions": [
                { "id": "test.region.base", "name": "base",
                  "bounds": { "min_x": 0, "min_y": 0, "max_x": 100, "max_y": 100 },
                  "zones": [ "test.zone.child" ],
                  "initial_simulation": { "last_completed_instant_ticks": 12, "random_state": -4 } }
              ]
            }
            """));

        Assert.True(result.IsSuccess, result.Error?.Message);
        var world = result.Value.WorldContent;
        Assert.NotNull(world);
        Assert.Equal(2, world.Scales.Length);
        Assert.Equal(0.5m, world.Scales[1].Scale.WorldUnitsPerCell);
        var child = world.Zones.Single(zone => zone.Id == ContentId.Parse("test.zone.child"));
        Assert.Equal(ContentId.Parse("test.scale.fine"), child.Scale);
        Assert.Equal(TerrainKind.Water, child.Terrain);
        Assert.True(child.BlocksMovement);
        var region = Assert.Single(world.Regions);
        Assert.Equal([ContentId.Parse("test.zone.child")], region.Zones.ToArray());
        Assert.Equal(new RegionSimulationState(new SimulationInstant(12), -4),
            region.InitialSimulation);
        Assert.Equal(1, result.Value.DefinitionVersions[world.Scales[0].Id]);
        Assert.Equal(1, result.Value.DefinitionVersions[child.Id]);
        Assert.Equal(1, result.Value.DefinitionVersions[region.Id]);
    }

    [Fact]
    public void OptionalWorldFields_UseExplicitLegacyDefaults()
    {
        var result = ContentCatalog.Load(Document("""
            {
              "zones": [
                { "id": "test.zone.plain", "name": "plain",
                  "bounds": { "min_x": 0, "min_y": 0, "max_x": 10, "max_y": 10 } }
              ],
              "regions": [
                { "id": "test.region.empty", "name": "empty",
                  "bounds": { "min_x": 0, "min_y": 0, "max_x": 10, "max_y": 10 },
                  "zones": [] }
              ]
            }
            """));

        Assert.True(result.IsSuccess, result.Error?.Message);
        var world = result.Value.WorldContent!;
        var zone = Assert.Single(world.Zones);
        Assert.Null(zone.Parent);
        Assert.Null(zone.Scale);
        Assert.False(zone.BlocksMovement);
        Assert.Equal(TerrainKind.Plain, zone.Terrain);
        Assert.Equal(RegionSimulationState.Initial,
            Assert.Single(world.Regions).InitialSimulation);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("\"2\"")]
    [InlineData("1e1000")]
    public void InvalidScaleValues_AreRefused(string value)
    {
        var result = ContentCatalog.Load(Document($$"""
            { "scales": [ { "id": "test.scale.bad",
              "world_units_per_cell": { "value": {{value}} } } ] }
            """));

        Assert.True(result.IsFailure, value);
        Assert.Equal("content.out_of_range", result.Error?.Code);
    }

    [Fact]
    public void MissingReferencesAndDuplicateIds_AreRefused()
    {
        var missingScale = ContentCatalog.Load(Document("""
            { "zones": [ { "id": "test.zone.x", "name": "x", "scale": "test.scale.absent",
              "bounds": { "min_x": 0, "min_y": 0, "max_x": 1, "max_y": 1 } } ] }
            """));
        Assert.Equal("content.missing_reference", missingScale.Error?.Code);

        var missingZone = ContentCatalog.Load(Document("""
            { "regions": [ { "id": "test.region.x", "name": "x",
              "bounds": { "min_x": 0, "min_y": 0, "max_x": 1, "max_y": 1 },
              "zones": [ "test.zone.absent" ] } ] }
            """));
        Assert.Equal("content.missing_reference", missingZone.Error?.Code);

        var duplicate = ContentCatalog.Load(Document("""
            { "scales": [
              { "id": "test.scale.same", "world_units_per_cell": { "value": 1 } },
              { "id": "test.scale.same", "world_units_per_cell": { "value": 2 } }
            ] }
            """));
        Assert.Equal("content.duplicate_id", duplicate.Error?.Code);
    }

    [Fact]
    public void ParentCycles_AreRefusedBeforeGeometryValidation()
    {
        var zones = ContentCatalog.Load(Document("""
            { "zones": [
              { "id": "test.zone.a", "name": "a", "parent": "test.zone.b",
                "bounds": { "min_x": 0, "min_y": 0, "max_x": 1, "max_y": 1 } },
              { "id": "test.zone.b", "name": "b", "parent": "test.zone.a",
                "bounds": { "min_x": 0, "min_y": 0, "max_x": 1, "max_y": 1 } }
            ] }
            """));
        Assert.Equal("content.cycle", zones.Error?.Code);

        var regions = ContentCatalog.Load(Document("""
            { "regions": [
              { "id": "test.region.a", "name": "a", "parent": "test.region.b", "zones": [],
                "bounds": { "min_x": 0, "min_y": 0, "max_x": 1, "max_y": 1 } },
              { "id": "test.region.b", "name": "b", "parent": "test.region.a", "zones": [],
                "bounds": { "min_x": 0, "min_y": 0, "max_x": 1, "max_y": 1 } }
            ] }
            """));
        Assert.Equal("content.cycle", regions.Error?.Code);
    }

    [Fact]
    public void InvalidShapesAndExplicitNulls_AreRefusedWithoutThrowing()
    {
        var cases = new (string World, string Code)[]
        {
            ("{ \"unknown\": [] }", "content.invalid_document"),
            ("{ \"zones\": [ { \"id\": \"test.zone.x\", \"name\": \"x\", \"scale\": null, \"bounds\": { \"min_x\": 0, \"min_y\": 0, \"max_x\": 1, \"max_y\": 1 } } ] }", "content.invalid_id"),
            ("{ \"zones\": [ { \"id\": \"test.zone.x\", \"name\": \"x\", \"blocks_movement\": null, \"bounds\": { \"min_x\": 0, \"min_y\": 0, \"max_x\": 1, \"max_y\": 1 } } ] }", "content.invalid_parameter"),
            ("{ \"zones\": [ { \"id\": \"test.zone.x\", \"name\": \"x\", \"terrain\": \"lava\", \"bounds\": { \"min_x\": 0, \"min_y\": 0, \"max_x\": 1, \"max_y\": 1 } } ] }", "content.invalid_parameter"),
            ("{ \"regions\": [ { \"id\": \"test.region.x\", \"name\": \"x\", \"zones\": [], \"initial_simulation\": null, \"bounds\": { \"min_x\": 0, \"min_y\": 0, \"max_x\": 1, \"max_y\": 1 } } ] }", "content.invalid_document"),
            ("{ \"zones\": [ { \"id\": \"test.zone.x\", \"name\": \"x\", \"bounds\": { \"min_x\": 2, \"min_y\": 0, \"max_x\": 1, \"max_y\": 1 } } ] }", "content.out_of_range")
        };

        foreach (var (world, code) in cases)
        {
            var result = ContentCatalog.Load(Document(world));
            Assert.True(result.IsFailure, world);
            Assert.Equal(code, result.Error?.Code);
        }
    }

    [Fact]
    public void RegionReferences_MustBeContainedAndUnique()
    {
        var outside = ContentCatalog.Load(Document("""
            {
              "zones": [ { "id": "test.zone.x", "name": "x",
                "bounds": { "min_x": 20, "min_y": 20, "max_x": 30, "max_y": 30 } } ],
              "regions": [ { "id": "test.region.x", "name": "x", "zones": [ "test.zone.x" ],
                "bounds": { "min_x": 0, "min_y": 0, "max_x": 10, "max_y": 10 } } ]
            }
            """));
        Assert.Equal("content.incompatible_content", outside.Error?.Code);

        var shared = ContentCatalog.Load(Document("""
            {
              "zones": [ { "id": "test.zone.x", "name": "x",
                "bounds": { "min_x": 0, "min_y": 0, "max_x": 10, "max_y": 10 } } ],
              "regions": [
                { "id": "test.region.a", "name": "a", "zones": [ "test.zone.x" ],
                  "bounds": { "min_x": 0, "min_y": 0, "max_x": 10, "max_y": 10 } },
                { "id": "test.region.b", "name": "b", "zones": [ "test.zone.x" ],
                  "bounds": { "min_x": 0, "min_y": 0, "max_x": 10, "max_y": 10 } }
              ]
            }
            """));
        Assert.Equal("content.incompatible_content", shared.Error?.Code);

        var overlapping = ContentCatalog.Load(Document("""
            { "zones": [
              { "id": "test.zone.a", "name": "a",
                "bounds": { "min_x": 0, "min_y": 0, "max_x": 10, "max_y": 10 } },
              { "id": "test.zone.b", "name": "b",
                "bounds": { "min_x": 5, "min_y": 5, "max_x": 15, "max_y": 15 } }
            ] }
            """));
        Assert.Equal("content.incompatible_content", overlapping.Error?.Code);
    }

    [Fact]
    public void DuplicateAndUnknownWorldFields_AreRefused()
    {
        var cases = new[]
        {
            """
            { "zones": [], "zones": [] }
            """,
            """
            { "zones": [ { "id": "test.zone.x", "name": "x", "name": "y",
              "bounds": { "min_x": 0, "min_y": 0, "max_x": 1, "max_y": 1 } } ] }
            """,
            """
            { "scales": [ { "id": "test.scale.x",
              "world_units_per_cell": { "value": 1 }, "unknown": true } ] }
            """,
            """
            { "zones": [ { "id": "test.zone.x", "name": "x",
              "bounds": { "min_x": 0, "min_y": 0, "max_x": 1, "max_y": 1, "unknown": 0 } } ] }
            """,
            """
            { "regions": [ { "id": "test.region.x", "name": "x", "zones": [],
              "bounds": { "min_x": 0, "min_y": 0, "max_x": 1, "max_y": 1 },
              "initial_simulation": { "last_completed_instant_ticks": 0,
                "random_state": 0, "unknown": 0 } } ] }
            """
        };

        foreach (var world in cases)
        {
            var result = ContentCatalog.Load(Document(world));
            Assert.True(result.IsFailure, world);
        }
    }

    [Fact]
    public void WorldIdsCannotCollideWithOrdinaryContentIds()
    {
        var result = ContentCatalog.Load("""
            {
              "version": 1, "date": "2026-12-23",
              "contents": [ { "id": "test.zone.x", "category": "item" } ],
              "world": {
                "zones": [ { "id": "test.zone.x", "name": "x",
                  "bounds": { "min_x": 0, "min_y": 0, "max_x": 1, "max_y": 1 } } ]
              }
            }
            """);

        Assert.True(result.IsFailure);
        Assert.Equal("content.duplicate_id", result.Error?.Code);
    }

    private static string Document(string world)
        => $$"""
            {
              "version": 1,
              "date": "2026-12-23",
              "contents": [],
              "world": {{world}}
            }
            """;
}
