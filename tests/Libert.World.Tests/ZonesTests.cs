using Libert.Core.Entities;
using Libert.Core.Identity;

namespace Libert.World.Tests;

public sealed class ZonesTests
{
    [Fact]
    public void Create_MakesAZoneWithNameAndBounds()
    {
        var store = new EntityStore();

        var zone = Zones.Create(store, "  The Valley  ",
            new ZoneBounds(0, 0, 100, 100));

        Assert.True(zone.IsSuccess);
        var info = store.Get<Zone>(zone.Value).Value;
        Assert.Equal("The Valley", info.Name);
        Assert.Equal(new ZoneBounds(0, 0, 100, 100), info.Bounds);
        Assert.Null(info.Parent);
    }

    [Fact]
    public void Create_RefusesInvalidZones()
    {
        var store = new EntityStore();
        var root = Zones.Create(store, "Root",
            new ZoneBounds(0, 0, 100, 100)).Value;
        var bare = store.Create().Value;

        Assert.Equal("world.invalid_name",
            Zones.Create(store, "   ", new ZoneBounds(0, 0, 1, 1)).Error?.Code);
        Assert.Equal("world.invalid_bounds",
            Zones.Create(store, "Bad", new ZoneBounds(10, 0, 0, 1)).Error?.Code);
        Assert.Equal("entity.unknown",
            Zones.Create(store, "Orphan", new ZoneBounds(0, 0, 1, 1),
                new EntityId(Guid.NewGuid())).Error?.Code);
        Assert.Equal("world.parent_not_a_zone",
            Zones.Create(store, "Weird", new ZoneBounds(0, 0, 1, 1),
                bare).Error?.Code);
        Assert.Equal("world.child_outside_parent",
            Zones.Create(store, "Outside", new ZoneBounds(0, 0, 200, 200),
                root).Error?.Code);
        Assert.Equal(2, store.Count);
    }

    [Fact]
    public void Create_AllowsZonesThatOnlyShareABorder()
    {
        var store = new EntityStore();

        var left = Zones.Create(store, "Left",
            new ZoneBounds(0, 0, 10, 10)).Value;
        var right = Zones.Create(store, "Right",
            new ZoneBounds(10, 0, 20, 10)).Value;

        Assert.True(store.Contains(left));
        Assert.True(store.Contains(right));
    }

    [Fact]
    public void Create_AllowsNestedZonesInsideTheirAncestors()
    {
        var store = new EntityStore();
        var root = Zones.Create(store, "Root",
            new ZoneBounds(0, 0, 100, 100)).Value;
        var child = Zones.Create(store, "Child",
            new ZoneBounds(0, 0, 50, 50), root).Value;
        var grandchild = Zones.Create(store, "Grandchild",
            new ZoneBounds(10, 10, 20, 20), child).Value;

        Assert.Equal(new[] { child, root },
            Zones.Ancestors(store, grandchild).Value.ToArray());
    }

    [Fact]
    public void Create_RefusesOverlapsOutsideTheAncestorChain()
    {
        var store = new EntityStore();
        var root = Zones.Create(store, "Root",
            new ZoneBounds(0, 0, 100, 100)).Value;
        var left = Zones.Create(store, "Left",
            new ZoneBounds(0, 0, 50, 50), root).Value;
        _ = Zones.Create(store, "Right",
            new ZoneBounds(50, 0, 100, 50), root).Value;

        // Inside the root but overlapping the left sibling: refused.
        var result = Zones.Create(store, "Straddle",
            new ZoneBounds(25, 0, 75, 50), root);

        Assert.Equal("world.overlapping_zone", result.Error?.Code);
        Assert.Equal(3, store.Count);
        Assert.True(store.Contains(left));
    }

    [Fact]
    public void Ancestors_WalkNearestFirstAndRefuseNonZones()
    {
        var store = new EntityStore();
        var root = Zones.Create(store, "Root",
            new ZoneBounds(0, 0, 100, 100)).Value;
        var child = Zones.Create(store, "Child",
            new ZoneBounds(0, 0, 50, 50), root).Value;
        var bare = store.Create().Value;

        Assert.Empty(Zones.Ancestors(store, root).Value);
        Assert.Equal(new[] { root },
            Zones.Ancestors(store, child).Value.ToArray());
        Assert.Equal("world.not_a_zone",
            Zones.Ancestors(store, bare).Error?.Code);
        Assert.Equal("entity.unknown",
            Zones.Ancestors(store, new EntityId(Guid.NewGuid())).Error?.Code);
    }

    [Fact]
    public void At_ReturnsTheDeepestZoneContainingThePoint()
    {
        var store = new EntityStore();
        var root = Zones.Create(store, "Root",
            new ZoneBounds(0, 0, 100, 100)).Value;
        var child = Zones.Create(store, "Child",
            new ZoneBounds(0, 0, 50, 50), root).Value;

        Assert.Equal(child, Zones.At(store, new WorldPosition(10, 10)).Value);
        Assert.Equal(root, Zones.At(store, new WorldPosition(75, 75)).Value);
        Assert.Equal("world.no_zone",
            Zones.At(store, new WorldPosition(-1, -1)).Error?.Code);
    }

    [Fact]
    public void At_TieOnASharedBorderGoesToTheFirstZone()
    {
        var store = new EntityStore();
        var root = Zones.Create(store, "Root",
            new ZoneBounds(0, 0, 100, 100)).Value;
        var left = Zones.Create(store, "Left",
            new ZoneBounds(0, 0, 50, 50), root).Value;
        _ = Zones.Create(store, "Right",
            new ZoneBounds(50, 0, 100, 50), root).Value;

        Assert.Equal(left, Zones.At(store, new WorldPosition(50, 25)).Value);
    }

    [Fact]
    public void At_WithNoZones_IsRefused()
    {
        Assert.Equal("world.no_zone",
            Zones.At(new EntityStore(), new WorldPosition(0, 0)).Error?.Code);
    }

    [Fact]
    public void Location_LivesOnAnyEntity()
    {
        var store = new EntityStore();
        var id = store.Create().Value;

        Assert.True(store.Set(id,
            new Location(new WorldPosition(3, -7))).IsSuccess);

        Assert.Equal(new WorldPosition(3, -7),
            store.Get<Location>(id).Value.Position);
        Assert.Equal("entity.component_missing",
            store.Get<Location>(store.Create().Value).Error?.Code);
    }

    [Fact]
    public void Ancestors_DetectsATamperedCycle()
    {
        var store = StoreWithTamperedCycle(out var root, out var child);

        Assert.Equal("world.broken_hierarchy",
            Zones.Ancestors(store, root).Error?.Code);
        Assert.Equal("world.broken_hierarchy",
            Zones.Ancestors(store, child).Error?.Code);
    }

    [Fact]
    public void Create_RefusesWhenTheAncestorChainIsCyclic()
    {
        var store = StoreWithTamperedCycle(out _, out var child);

        var created = Zones.Create(store, "Grandchild",
            new ZoneBounds(0, 0, 25, 25), child);

        Assert.Equal("world.broken_hierarchy", created.Error?.Code);
        Assert.Equal(2, store.Count);
    }

    [Fact]
    public void At_RefusesWhenAnAncestorChainIsCyclic()
    {
        var store = StoreWithTamperedCycle(out _, out _);

        Assert.Equal("world.broken_hierarchy",
            Zones.At(store, new WorldPosition(10, 10)).Error?.Code);
    }

    [Fact]
    public void Create_KeepsTheCollisionFlag()
    {
        var store = new EntityStore();
        var plain = Zones.Create(store, "plaine",
            new ZoneBounds(0, 0, 100, 100)).Value;
        var water = Zones.Create(store, "eau",
            new ZoneBounds(10, 10, 20, 20), plain, blocksMovement: true);

        Assert.True(water.IsSuccess);
        Assert.True(store.Get<Zone>(water.Value).Value.BlocksMovement);
        Assert.False(store.Get<Zone>(plain).Value.BlocksMovement);
    }

    [Fact]
    public void IsBlocked_TheDeepestZoneAtThePointDecides()
    {
        var store = new EntityStore();
        var plain = Zones.Create(store, "plaine",
            new ZoneBounds(0, 0, 100, 100)).Value;
        var water = Zones.Create(store, "eau",
            new ZoneBounds(10, 10, 20, 20), plain, blocksMovement: true).Value;
        Assert.True(Zones.Create(store, "rocher",
            new ZoneBounds(12, 12, 14, 14), water).IsSuccess);

        Assert.True(Zones.IsBlocked(
            store, new WorldPosition(15, 15)).Value);
        Assert.False(Zones.IsBlocked(
            store, new WorldPosition(50, 50)).Value);
        // The island sits inside the water but stays walkable: the
        // deepest zone at the point is the one that decides.
        Assert.False(Zones.IsBlocked(
            store, new WorldPosition(13, 13)).Value);
    }

    [Fact]
    public void IsBlocked_APointOutsideEveryZone_IsWalkable()
    {
        var store = new EntityStore();
        Assert.True(Zones.Create(store, "plaine",
            new ZoneBounds(0, 0, 10, 10)).IsSuccess);

        Assert.False(Zones.IsBlocked(
            store, new WorldPosition(50, 50)).Value);
    }

    [Fact]
    public void IsBlocked_OnATamperedHierarchy_IsRefused()
    {
        var store = StoreWithTamperedCycle(out _, out _);

        Assert.Equal("world.broken_hierarchy",
            Zones.IsBlocked(store, new WorldPosition(10, 10)).Error?.Code);
    }

    /// <summary>
    /// A root and its child, then the root's parent rewritten to point at the
    /// child — the cycle only creation forbids, so only a tampered store
    /// (the kind a crafted save could restore) can hold one.
    /// </summary>
    private static EntityStore StoreWithTamperedCycle(
        out EntityId root, out EntityId child)
    {
        var store = new EntityStore();
        root = Zones.Create(store, "Root",
            new ZoneBounds(0, 0, 100, 100)).Value;
        child = Zones.Create(store, "Child",
            new ZoneBounds(0, 0, 50, 50), root).Value;
        Assert.True(store.Set(root,
            new Zone("Root", new ZoneBounds(0, 0, 100, 100), child)).IsSuccess);
        return store;
    }
}
