using System.Collections.Immutable;
using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Simulation.Entities;
using Libert.World;

namespace Libert.Composition.Tests;

public sealed class WorldContentRegionLoaderTests
{
    private sealed record UnregisteredComponent : IEntityComponent;

    [Fact]
    public void MaterializeFresh_RestoresRegionsAndKeepsUnrelatedLocatedEntity()
    {
        var world = World(
            Zone("test.zone.a", new ZoneBounds(0, 0, 10, 10), "test.scale.base"),
            Zone("test.zone.b", new ZoneBounds(20, 20, 30, 30), "test.scale.fine"));
        world = world with
        {
            Regions =
            [
                Region("test.region.a", new ZoneBounds(0, 0, 10, 10), "test.zone.a"),
                Region("test.region.b", new ZoneBounds(20, 20, 30, 30), "test.zone.b")
            ]
        };
        var target = new EntityStore();
        var sentinel = target.Create().Value;
        var sentinelPosition = new WorldPosition(5, 5);
        Assert.True(target.Set(sentinel, new Location(sentinelPosition)).IsSuccess);

        var result = WorldContentRegionLoader.MaterializeFresh(target, world);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(5, target.Count);
        var zoneA = result.Value.Zones[Id("test.zone.a")];
        var zoneB = result.Value.Zones[Id("test.zone.b")];
        var regionA = result.Value.Regions[Id("test.region.a")];
        var regionB = result.Value.Regions[Id("test.region.b")];
        Assert.True(target.Contains(zoneA));
        Assert.True(target.Contains(zoneB));
        Assert.True(target.Contains(regionA));
        Assert.True(target.Contains(regionB));
        Assert.Equal(zoneA, Zones.At(target, new WorldPosition(5, 5)).Value);
        Assert.Equal(zoneB, Zones.At(target, new WorldPosition(25, 25)).Value);
        Assert.Equal([zoneA], target.Get<WorldRegion>(regionA).Value.Zones.ToArray());
        Assert.Equal([zoneB], target.Get<WorldRegion>(regionB).Value.Zones.ToArray());
        Assert.Equal(0.5m, target.Get<Zone>(zoneB).Value.Scale.WorldUnitsPerCell);
        Assert.Equal(sentinelPosition, target.Get<Location>(sentinel).Value.Position);
        Assert.Single(target.All().Where(id =>
            target.GetEntity(id).Value.DefinitionId == Id("test.zone.a")));
        Assert.Single(target.All().Where(id =>
            target.GetEntity(id).Value.DefinitionId == Id("test.region.b")));
    }

    [Fact]
    public void MaterializeFresh_WithAnUnregisteredTargetComponent_ReturnsFailureWithoutMutation()
    {
        var world = World(
            Zone("test.zone.a", new ZoneBounds(0, 0, 10, 10), "test.scale.base"));
        world = world with
        {
            Regions =
            [
                Region("test.region.a", new ZoneBounds(0, 0, 10, 10), "test.zone.a")
            ]
        };
        var target = new EntityStore();
        var sentinel = target.Create().Value;
        Assert.True(target.Add(sentinel, new UnregisteredComponent()).IsSuccess);

        var result = WorldContentRegionLoader.MaterializeFresh(target, world);

        Assert.True(result.IsFailure);
        Assert.Equal("entity.capture_unknown_component", result.Error?.Code);
        Assert.Equal([sentinel], target.All().ToArray());
        Assert.True(target.Get<UnregisteredComponent>(sentinel).IsSuccess);
        Assert.Empty(target.With<Zone>());
        Assert.Empty(target.With<WorldRegion>());
    }

    [Fact]
    public void MaterializeFresh_RefusalLeavesRealTargetUnchanged()
    {
        var world = World(
            Zone("test.zone.bad", new ZoneBounds(10, 10, 20, 20), "test.scale.base"));
        world = world with
        {
            Regions =
            [
                Region("test.region.bad", new ZoneBounds(0, 0, 5, 5), "test.zone.bad")
            ]
        };
        var target = new EntityStore();
        var sentinel = target.Create().Value;
        Assert.True(target.Set(sentinel, new Location(new WorldPosition(50, 50))).IsSuccess);
        var codecs = SessionCodecs.Build();
        var before = new EntityStoreSystem(target, codecs).CaptureState();

        var result = WorldContentRegionLoader.MaterializeFresh(target, world);

        Assert.True(result.IsFailure);
        Assert.Equal("world.region_zone_outside", result.Error?.Code);
        Assert.Equal(before, new EntityStoreSystem(target, codecs).CaptureState());
        Assert.True(target.Contains(sentinel));
        Assert.Empty(target.With<Zone>());
        Assert.Empty(target.With<WorldRegion>());
    }

    private static WorldContentDefinitions World(params WorldZoneDefinition[] zones)
        => new(
            ImmutableArray.Create(
                new WorldScaleDefinition(Id("test.scale.base"), ZoneScale.Identity),
                new WorldScaleDefinition(Id("test.scale.fine"), ZoneScale.Create(0.5m).Value)),
            ImmutableArray.Create(zones),
            ImmutableArray<WorldRegionDefinition>.Empty);

    private static WorldZoneDefinition Zone(
        string id, ZoneBounds bounds, string scale)
        => new(Id(id), id, bounds, null, Id(scale), false, TerrainKind.Plain);

    private static WorldRegionDefinition Region(
        string id, ZoneBounds bounds, string zone)
        => new(Id(id), id, bounds, null, [Id(zone)], RegionSimulationState.Initial);

    private static ContentId Id(string value) => ContentId.Parse(value);
}
