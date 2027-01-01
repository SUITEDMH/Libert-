using System.Collections.Immutable;
using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Economy;
using Libert.Simulation.Entities;
using Libert.World;

namespace Libert.Composition.Tests;

public sealed class WorldResourceFactoryTests
{
    [Fact]
    public void Materialize_CreatesResourceWithDefinitionLocationAndNode()
    {
        var store = new EntityStore();
        var world = World(Resource("test.resource.flint", new WorldPosition(4, 5), 2, 4));

        var result = WorldContentFactory.Materialize(store, world);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(3, store.Count);
        var id = result.Value.Resources[Id("test.resource.flint")];
        Assert.Equal(new Location(new WorldPosition(4, 5)), store.Get<Location>(id).Value);
        Assert.Equal(new ResourceNode(Id("test.item.flint"), 2, 4),
            store.Get<ResourceNode>(id).Value);
        Assert.Equal(Id("test.resource.flint"), store.GetEntity(id).Value.DefinitionId);
        Assert.Equal(1, store.GetEntity(id).Value.DefinitionVersion);
        Assert.Equal(id, Assert.Single(store.With<ResourceNode>()));
    }

    [Fact]
    public void Materialize_PreservesResourceDocumentOrder()
    {
        var store = new EntityStore();
        var world = World(
            Resource("test.resource.second", new WorldPosition(6, 6), 1, 1),
            Resource("test.resource.first", new WorldPosition(4, 4), 1, 1));

        var result = WorldContentFactory.Materialize(store, world);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(
            new[] { result.Value.Resources[Id("test.resource.second")],
                    result.Value.Resources[Id("test.resource.first")] },
            store.With<ResourceNode>().ToArray());
    }

    [Fact]
    public void Materialize_InvalidResourceRollsBackEverythingAndPreservesSentinel()
    {
        var store = new EntityStore();
        var sentinel = store.Create().Value;
        Assert.True(store.Set(sentinel, new Location(new WorldPosition(50, 50))).IsSuccess);
        var codecs = SessionCodecs.Build();
        var before = new EntityStoreSystem(store, codecs).CaptureState();
        var world = World(
            Resource("test.resource.ok", new WorldPosition(4, 4), 2, 4),
            Resource("test.resource.bad", new WorldPosition(50, 50), 2, 4));

        var result = WorldContentFactory.Materialize(store, world);

        Assert.True(result.IsFailure);
        Assert.Equal("content.incompatible_content", result.Error?.Code);
        Assert.Equal(before, new EntityStoreSystem(store, codecs).CaptureState());
        Assert.True(store.Contains(sentinel));
        Assert.Empty(store.With<Zone>());
        Assert.Empty(store.With<WorldRegion>());
        Assert.Empty(store.With<ResourceNode>());
    }

    [Fact]
    public void Materialize_ReusesMatchingResourceWithoutCreatingACopy()
    {
        var store = new EntityStore();
        var world = World(Resource("test.resource.flint", new WorldPosition(4, 5), 2, 4));
        var first = WorldContentFactory.Materialize(store, world);
        Assert.True(first.IsSuccess, first.Error?.Message);
        var id = first.Value.Resources[Id("test.resource.flint")];
        var before = new EntityStoreSystem(store, SessionCodecs.Build()).CaptureState();

        var second = WorldContentFactory.Materialize(store, world);

        Assert.True(second.IsSuccess, second.Error?.Message);
        Assert.Equal(id, second.Value.Resources[Id("test.resource.flint")]);
        Assert.Equal(before, new EntityStoreSystem(store, SessionCodecs.Build()).CaptureState());
        Assert.Single(store.With<ResourceNode>());
    }

    [Fact]
    public void Materialize_ReusesHarvestedResourceWithoutRefillingIt()
    {
        var store = new EntityStore();
        var definition = Id("test.resource.flint");
        var world = World(Resource("test.resource.flint", new WorldPosition(4, 5), 2, 4));
        var first = WorldContentFactory.Materialize(store, world);
        Assert.True(first.IsSuccess, first.Error?.Message);
        var existing = first.Value.Resources[definition];
        Assert.True(store.Set(existing, new ResourceNode(Id("test.item.flint"), 1, 4)).IsSuccess);
        var before = new EntityStoreSystem(store, SessionCodecs.Build()).CaptureState();

        var result = WorldContentFactory.Materialize(store, world);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(existing, result.Value.Resources[definition]);
        Assert.Equal(before, new EntityStoreSystem(store, SessionCodecs.Build()).CaptureState());
        Assert.Equal(1, store.Get<ResourceNode>(existing).Value.Quantity);
    }

    [Fact]
    public void Materialize_InvalidReusedResource_IsRefusedWithoutOverwritingIt()
    {
        var store = new EntityStore();
        var definition = Id("test.resource.flint");
        var existing = store.Create(definition, 1).Value;
        Assert.True(store.Set(existing, new Location(new WorldPosition(4, 5))).IsSuccess);
        var invalid = new ResourceNode(Id("test.item.flint"), 2, -1);
        Assert.True(store.Set(existing, invalid).IsSuccess);
        var beforeEntities = store.All().ToArray();
        var world = World(Resource("test.resource.flint", new WorldPosition(4, 5), 2, 2));

        var result = WorldContentFactory.Materialize(store, world);

        Assert.True(result.IsFailure);
        Assert.Equal("content.incompatible_content", result.Error?.Code);
        Assert.Equal(beforeEntities, store.All().ToArray());
        Assert.Equal(invalid, store.Get<ResourceNode>(existing).Value);
        Assert.Empty(store.With<Zone>());
        Assert.Empty(store.With<WorldRegion>());
    }

    [Fact]
    public void Materialize_ConflictingReusedResource_IsRefusedWithoutOverwritingIt()
    {
        var store = new EntityStore();
        var definition = Id("test.resource.flint");
        var existing = store.Create(definition, 1).Value;
        Assert.True(store.Set(existing, new Location(new WorldPosition(4, 5))).IsSuccess);
        Assert.True(store.Set(existing, new ResourceNode(Id("test.item.other"), 1, 1)).IsSuccess);
        var before = new EntityStoreSystem(store, SessionCodecs.Build()).CaptureState();
        var world = World(Resource("test.resource.flint", new WorldPosition(4, 5), 2, 4));

        var result = WorldContentFactory.Materialize(store, world);

        Assert.True(result.IsFailure);
        Assert.Equal("content.incompatible_content", result.Error?.Code);
        Assert.Equal(before, new EntityStoreSystem(store, SessionCodecs.Build()).CaptureState());
        Assert.Equal(new ResourceNode(Id("test.item.other"), 1, 1),
            store.Get<ResourceNode>(existing).Value);
    }

    private static WorldContentDefinitions World(params WorldResourceDefinition[] resources)
        => new(
            ImmutableArray<WorldScaleDefinition>.Empty,
            ImmutableArray.Create(new WorldZoneDefinition(
                Id("test.zone.root"), "root", new ZoneBounds(0, 0, 10, 10),
                null, null, false, TerrainKind.Plain)),
            ImmutableArray.Create(new WorldRegionDefinition(
                Id("test.region.base"), "base", new ZoneBounds(0, 0, 10, 10),
                null, [Id("test.zone.root")], RegionSimulationState.Initial)))
        {
            Resources = resources.ToImmutableArray()
        };

    private static WorldResourceDefinition Resource(
        string id, WorldPosition position, int quantity, int capacity)
        => new(Id(id), Id("test.item.flint"), Id("test.region.base"), position, quantity, capacity);

    private static ContentId Id(string value) => ContentId.Parse(value);
}
