using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;
using Libert.Simulation.Entities;

namespace Libert.World.Tests;

public sealed class RegionsTests
{
    [Fact]
    public void Create_GroupsExistingZonesWithoutDuplicatingThem()
    {
        var store = new EntityStore();
        var root = Zone(store, "root", new ZoneBounds(0, 0, 100, 100));
        var first = Zone(store, "first", new ZoneBounds(10, 10, 20, 20), root);
        var second = Zone(store, "second", new ZoneBounds(30, 30, 40, 40), root);
        var before = store.Count;

        var created = Regions.Create(store, "base",
            new ZoneBounds(0, 0, 100, 100), zones: [first, second]);

        Assert.True(created.IsSuccess, created.Error?.Message);
        Assert.Equal(before + 1, store.Count);
        var region = store.Get<WorldRegion>(created.Value).Value;
        Assert.Equal(new[] { first, second }, region.Zones.ToArray());
        Assert.Equal(first, Zones.At(store, new WorldPosition(15, 15)).Value);
        Assert.Equal(second, Zones.At(store, new WorldPosition(35, 35)).Value);
    }

    [Fact]
    public void Create_RefusesMissingForeignDuplicateAndOutsideZones()
    {
        var store = new EntityStore();
        var root = Zone(store, "root", new ZoneBounds(0, 0, 100, 100));
        var inside = Zone(store, "inside", new ZoneBounds(10, 10, 20, 20), root);
        var outside = Zone(store, "outside", new ZoneBounds(200, 200, 210, 210));
        var plainEntity = store.Create().Value;
        var before = store.Count;

        Assert.Equal("world.region_zone_not_found", Regions.Create(store, "bad",
            new ZoneBounds(0, 0, 100, 100), zones: [EntityId.New()]).Error?.Code);
        Assert.Equal("world.region_zone_not_a_zone", Regions.Create(store, "bad",
            new ZoneBounds(0, 0, 100, 100), zones: [plainEntity]).Error?.Code);
        Assert.Equal("world.region_duplicate_zone", Regions.Create(store, "bad",
            new ZoneBounds(0, 0, 100, 100), zones: [inside, inside]).Error?.Code);
        Assert.Equal("world.region_zone_outside", Regions.Create(store, "bad",
            new ZoneBounds(0, 0, 100, 100), zones: [outside]).Error?.Code);
        Assert.Equal(before, store.Count);

        var region = Regions.Create(store, "base",
            new ZoneBounds(0, 0, 100, 100), zones: [inside]).Value;
        Assert.Equal("world.zone_already_in_region", Regions.Create(store, "other",
            new ZoneBounds(0, 0, 100, 100), zones: [inside]).Error?.Code);
        Assert.Equal(before + 1, store.Count);
        Assert.Equal(new[] { inside }, store.Get<WorldRegion>(region).Value.Zones.ToArray());
    }

    [Fact]
    public void Create_ValidatesParentBoundsAndSimulationState()
    {
        var store = new EntityStore();
        var parent = Regions.Create(store, "parent",
            new ZoneBounds(0, 0, 100, 100)).Value;
        var before = store.Count;

        Assert.Equal("world.region_outside_parent", Regions.Create(store, "child",
            new ZoneBounds(90, 90, 110, 110), parent).Error?.Code);
        Assert.Equal("world.region_invalid_simulation", Regions.Create(store, "child",
            new ZoneBounds(10, 10, 20, 20), parent,
            simulation: new RegionSimulationState(new SimulationInstant(-1), 0))
            .Error?.Code);
        Assert.Equal(before, store.Count);
    }

    [Fact]
    public void AddZone_ChecksMembershipAndKeepsSimulationState()
    {
        var store = new EntityStore();
        var root = Zone(store, "root", new ZoneBounds(0, 0, 100, 100));
        var first = Zone(store, "first", new ZoneBounds(10, 10, 20, 20), root);
        var second = Zone(store, "second", new ZoneBounds(30, 30, 40, 40), root);
        var region = Regions.Create(store, "base",
            new ZoneBounds(0, 0, 100, 100), zones: [first]).Value;
        var state = new RegionSimulationState(new SimulationInstant(123), -42);
        Assert.True(Regions.SetSimulationState(store, region, state).IsSuccess);

        Assert.True(Regions.AddZone(store, region, second).IsSuccess);
        Assert.Equal(new[] { first, second },
            store.Get<WorldRegion>(region).Value.Zones.ToArray());
        Assert.Equal(state, Regions.GetSimulationState(store, region).Value);
        Assert.Equal("world.region_duplicate_zone",
            Regions.AddZone(store, region, second).Error?.Code);
    }

    [Fact]
    public void SimulationState_IsPrivateToEachRegion()
    {
        var store = new EntityStore();
        var firstZone = Zone(store, "first", new ZoneBounds(0, 0, 10, 10));
        var secondZone = Zone(store, "second", new ZoneBounds(20, 20, 30, 30));
        var first = Regions.Create(store, "first region",
            new ZoneBounds(0, 0, 10, 10), zones: [firstZone]).Value;
        var second = Regions.Create(store, "second region",
            new ZoneBounds(20, 20, 30, 30), zones: [secondZone]).Value;
        var state = new RegionSimulationState(new SimulationInstant(99), 7);

        Assert.True(Regions.SetSimulationState(store, first, state).IsSuccess);

        Assert.Equal(state, Regions.GetSimulationState(store, first).Value);
        Assert.Equal(RegionSimulationState.Initial,
            Regions.GetSimulationState(store, second).Value);
        Assert.Equal(4, store.Count);
    }

    [Fact]
    public void Codec_RoundTripsMembershipAndSimulationState()
    {
        var codec = new WorldRegionCodec();
        var zone = EntityId.New();
        var region = new WorldRegion("base", new ZoneBounds(0, 0, 10, 10))
        {
            Zones = [zone],
            Simulation = new RegionSimulationState(new SimulationInstant(456), -9)
        };

        var json = codec.Write(region);
        var read = codec.Read(json);

        Assert.True(read.IsSuccess, read.Error?.Message);
        Assert.Equal(region.Name, read.Value.Name);
        Assert.Equal(region.Bounds, read.Value.Bounds);
        Assert.Equal(region.Zones.ToArray(), read.Value.Zones.ToArray());
        Assert.Equal(region.Simulation, read.Value.Simulation);
        Assert.Equal(zone.Value.ToString("D"),
            JsonNode.Parse(json)!["zones"]![0]!.GetValue<string>());
    }

    [Fact]
    public void Codec_RefusesAmbiguousOrInvalidRegionShapes()
    {
        var codec = new WorldRegionCodec();
        var valid = JsonNode.Parse(codec.Write(new WorldRegion(
            "base", new ZoneBounds(0, 0, 10, 10))))!.AsObject();
        var mutations = new Action<JsonObject>[]
        {
            obj => obj.Remove("zones"),
            obj => obj["zones"] = new JsonArray("not-an-id"),
            obj => obj["simulation"] = new JsonObject
            {
                ["lastCompletedInstantTicks"] = -1,
                ["randomState"] = 0
            },
            obj => obj["simulation"] = new JsonObject
            {
                ["lastCompletedInstantTicks"] = 0,
                ["randomState"] = "not-a-number"
            },
            obj => obj["parent"] = Guid.Empty.ToString()
        };

        foreach (var mutate in mutations)
        {
            var candidate = (JsonObject)valid.DeepClone();
            mutate(candidate);
            var result = codec.Read(candidate.ToJsonString());
            Assert.True(result.IsFailure, candidate.ToJsonString());
            Assert.Equal("world.region_invalid", result.Error?.Code);
        }

        var duplicate = codec.Read(codec.Write(new WorldRegion(
            "base", new ZoneBounds(0, 0, 10, 10))).Replace(
                "\"name\":\"base\"", "\"name\":\"base\",\"name\":\"other\""));
        Assert.True(duplicate.IsFailure, duplicate.Error?.Message);
        Assert.Equal("world.region_invalid", duplicate.Error?.Code);
    }

    [Fact]
    public void StoreCapture_RestoresRegionWithoutRecreatingZones()
    {
        var codecs = new ComponentCodecRegistry();
        Assert.True(codecs.Register(new ZoneCodec()).IsSuccess);
        Assert.True(codecs.Register(new WorldRegionCodec()).IsSuccess);
        var source = new EntityStore();
        var zone = Zone(source, "zone", new ZoneBounds(0, 0, 10, 10));
        var region = Regions.Create(source, "base",
            new ZoneBounds(0, 0, 10, 10), zones: [zone]).Value;
        var state = new RegionSimulationState(new SimulationInstant(77), 11);
        Assert.True(Regions.SetSimulationState(source, region, state).IsSuccess);
        var capture = new EntityStoreSystem(source, codecs).CaptureState();
        Assert.NotNull(capture);

        var target = new EntityStore();
        var restoredSystem = new EntityStoreSystem(target, codecs);
        var restored = restoredSystem.RestoreState(capture);

        Assert.True(restored.IsSuccess, restored.Error?.Message);
        Assert.Equal(2, target.Count);
        Assert.Equal(zone, target.With<Zone>().Single());
        Assert.Equal(region, target.With<WorldRegion>().Single());
        Assert.Equal(state, Regions.GetSimulationState(target, region).Value);
        Assert.Equal(new[] { zone },
            target.Get<WorldRegion>(region).Value.Zones.ToArray());
    }

    private static EntityId Zone(
        EntityStore store, string name, ZoneBounds bounds, EntityId? parent = null)
    {
        var result = Zones.Create(store, name, bounds, parent);
        Assert.True(result.IsSuccess, result.Error?.Message);
        return result.Value;
    }
}
