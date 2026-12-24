using Libert.Core.Entities;
using Libert.World;

namespace Libert.Robustness.Tests;

/// <summary>
/// Second robustness wave, world angle: shared borders, zero-area zones and
/// points on a parent edge. Bounds are inclusive for containment, so a
/// shared border belongs to both siblings; At must pick the first created.
/// </summary>
public sealed class WorldBorderTests
{
    [Fact]
    public void SharedBorder_BelongsToBothSiblings_AndAtPicksTheFirstCreated()
    {
        var store = new EntityStore();
        var west = Zones.Create(store, "ouest", new ZoneBounds(0, 0, 50, 100));
        var east = Zones.Create(store, "est", new ZoneBounds(50, 0, 100, 100));

        Assert.True(west.IsSuccess);
        Assert.True(east.IsSuccess);

        var atBorder = Zones.At(store, new WorldPosition(50, 50));
        Assert.True(atBorder.IsSuccess);
        Assert.Equal(west.Value, atBorder.Value);
        Assert.Equal("ouest", store.Get<Zone>(atBorder.Value).Value.Name);

        Assert.Equal(east.Value,
            Zones.At(store, new WorldPosition(51, 50)).Value);
    }

    [Fact]
    public void ZeroAreaZone_IsCreatedAndFoundAtItsSinglePoint()
    {
        var store = new EntityStore();
        var point = Zones.Create(store, "borne", new ZoneBounds(10, 10, 10, 10));

        Assert.True(point.IsSuccess);
        Assert.Equal(point.Value, Zones.At(store, new WorldPosition(10, 10)).Value);
        Assert.True(Zones.At(store, new WorldPosition(11, 10)).IsFailure);
    }

    [Fact]
    public void PointOnParentEdge_OutsideTheChild_ReturnsTheParent()
    {
        var store = new EntityStore();
        var parent = Zones.Create(store, "plaine", new ZoneBounds(0, 0, 100, 100));
        var child = Zones.Create(store, "camp", new ZoneBounds(10, 10, 40, 40), parent.Value);

        Assert.True(parent.IsSuccess);
        Assert.True(child.IsSuccess);

        Assert.Equal(parent.Value, Zones.At(store, new WorldPosition(0, 0)).Value);
        Assert.Equal(child.Value, Zones.At(store, new WorldPosition(10, 10)).Value);
        Assert.Equal(parent.Value, Zones.At(store, new WorldPosition(41, 41)).Value);
    }

    [Fact]
    public void OverlappingInterior_IsStillRefusedEvenWhenOneZoneIsSmaller()
    {
        var store = new EntityStore();
        Assert.True(Zones.Create(store, "grande", new ZoneBounds(0, 0, 100, 100)).IsSuccess);

        var inside = Zones.Create(store, "dedans", new ZoneBounds(20, 20, 30, 30));

        Assert.True(inside.IsFailure);
        Assert.Equal("world.overlapping_zone", inside.Error?.Code);
    }
}
