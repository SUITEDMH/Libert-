using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.World.Tests;

/// <summary>
/// The zone index is the same rule as <see cref="Zones.At"/> and
/// <see cref="Zones.IsBlocked"/>, read once instead of once per point. These
/// facts do not fuzz: they compare the spatial tree with an independent linear
/// reference on every cell of a small map, so a disagreement cannot hide
/// between two random draws.
/// </summary>
public sealed class ZoneIndexTests
{
    /// <summary>Plain over the whole map, camp inside it, water inside the
    /// camp, and a hut inside the camp: enough depth to exercise the "deepest
    /// zone wins" rule and the collision flag at two levels.</summary>
    private static EntityStore BuildMap(
        out EntityId camp, out EntityId water, out EntityId hut)
    {
        var store = new EntityStore();
        var plain = Zones.Create(store, "plaine",
            new ZoneBounds(0, 0, 20, 20)).Value;
        camp = Zones.Create(store, "camp",
            new ZoneBounds(4, 4, 12, 12), plain).Value;
        water = Zones.Create(store, "eau",
            new ZoneBounds(9, 4, 11, 6), camp, blocksMovement: true).Value;
        hut = Zones.Create(store, "hutte",
            new ZoneBounds(5, 5, 7, 7), camp).Value;
        return store;
    }

    private static IEnumerable<WorldPosition> EveryCell()
    {
        for (var x = -2; x <= 22; x++)
        {
            for (var y = -2; y <= 22; y++)
                yield return new WorldPosition(x, y);
        }
    }

    [Fact]
    public void DeepestAt_MatchesLinearReference_OnEveryCell()
    {
        var store = BuildMap(out _, out _, out _);
        var index = ZoneIndex.Read(store).Value;

        foreach (var position in EveryCell())
        {
            var expected = LinearDeepestAt(store, position);
            var actual = index.DeepestAt(position);
            Assert.Equal(expected, actual);
        }
    }

    [Fact]
    public void IsBlocked_MatchesLinearReference_OnEveryCell()
    {
        var store = BuildMap(out _, out _, out _);
        var index = ZoneIndex.Read(store).Value;

        foreach (var position in EveryCell())
            Assert.Equal(LinearIsBlocked(store, position),
                index.IsBlocked(position));
    }

    [Fact]
    public void IsBlocked_DeeperWalkableZoneInsideWater_IsWalkable()
    {
        // The deepest zone decides, not any zone: the rule the index must keep.
        var store = BuildMap(out _, out var water, out _);
        var pond = Zones.Create(store, "radeau",
            new ZoneBounds(9, 4, 10, 5), water).Value;
        var index = ZoneIndex.Read(store).Value;
        var position = new WorldPosition(9, 4);

        Assert.Equal(pond, index.DeepestAt(position));
        Assert.False(index.IsBlocked(position));
        Assert.True(index.IsBlocked(new WorldPosition(11, 6)));
    }

    [Fact]
    public void Read_ABrokenHierarchy_IsRefusedLikeZonesAt()
    {
        // A tampered save can point a zone at itself. Zones.At refuses it, and
        // the index has to refuse it too, not answer with a half-read map.
        var store = BuildMap(out var camp, out _, out _);
        var zone = store.Get<Zone>(camp).Value;
        Assert.True(store.Set(camp, zone with { Parent = camp }).IsSuccess);

        var read = ZoneIndex.Read(store);

        Assert.True(read.IsFailure);
        Assert.Equal(Zones.At(store, new WorldPosition(5, 5)).Error?.Code,
            read.Error?.Code);
    }

    [Fact]
    public void Read_CountsTheZonesAndKeepsTheirOrder()
    {
        var store = BuildMap(out var camp, out var water, out _);
        var index = ZoneIndex.Read(store).Value;

        Assert.Equal(store.With<Zone>().Length, index.Count);
        // (8, 8) is the camp and nothing deeper: the hut covers (5,5)-(7,7)
        // and the water (9,4)-(11,6), so the hut used to win the tie here.
        Assert.Equal(camp, index.DeepestAt(new WorldPosition(8, 8)));
        Assert.Equal(water, index.DeepestAt(new WorldPosition(10, 5)));
    }

    [Fact]
    public void Read_OnAnEmptyStore_BlocksNothing()
    {
        // No zones means nothing contains anything, which Zones.At reports as
        // a failure: the index says it by answering null, not by failing.
        var index = ZoneIndex.Read(new EntityStore()).Value;

        Assert.Equal(0, index.Count);
        Assert.Null(index.DeepestAt(new WorldPosition(0, 0)));
        Assert.False(index.IsBlocked(new WorldPosition(0, 0)));
    }

    [Fact]
    public void Read_InvalidatesAfterAZoneComponentChanges()
    {
        var store = BuildMap(out _, out var water, out _);
        var position = new WorldPosition(10, 5);
        var before = ZoneIndex.Read(store).Value;
        Assert.True(before.IsBlocked(position));

        var zone = store.Get<Zone>(water).Value;
        Assert.True(store.Set(water, zone with { BlocksMovement = false }).IsSuccess);

        var after = ZoneIndex.Read(store).Value;
        Assert.NotSame(before, after);
        Assert.False(after.IsBlocked(position));
        Assert.False(Zones.IsBlocked(store, position).Value);
    }

    [Fact]
    public void At_InvalidatesWhenZonesAreCreatedAndRemoved()
    {
        var store = new EntityStore();
        var root = Zones.Create(store, "root",
            new ZoneBounds(0, 0, 100, 100)).Value;
        var position = new WorldPosition(10, 10);
        Assert.Equal(root, Zones.At(store, position).Value);

        var child = Zones.Create(store, "child",
            new ZoneBounds(0, 0, 50, 50), root).Value;
        Assert.Equal(child, Zones.At(store, position).Value);

        Assert.True(store.Remove(child).IsSuccess);
        Assert.Equal(root, Zones.At(store, position).Value);
    }

    [Fact]
    public void At_InvalidatesWhenCreationOrderChanges()
    {
        var store = new EntityStore();
        var left = Zones.Create(store, "left",
            new ZoneBounds(0, 0, 50, 50)).Value;
        var right = Zones.Create(store, "right",
            new ZoneBounds(50, 0, 100, 50)).Value;
        var border = new WorldPosition(50, 25);
        Assert.Equal(left, Zones.At(store, border).Value);

        Assert.True(store.ReorderCreation(new[] { right, left }).IsSuccess);
        Assert.Equal(right, Zones.At(store, border).Value);
    }

    [Fact]
    public void Read_KeepsTheSnapshotWhenOnlyNonZoneDataChanges()
    {
        var store = BuildMap(out _, out _, out _);
        var npc = store.Create().Value;
        Assert.True(store.Set(npc,
            new Location(new WorldPosition(1, 1))).IsSuccess);
        var before = ZoneIndex.Read(store).Value;

        Assert.True(store.Set(npc,
            new Location(new WorldPosition(2, 2))).IsSuccess);

        Assert.Same(before, ZoneIndex.Read(store).Value);

        var unrelated = store.Create().Value;
        Assert.Same(before, ZoneIndex.Read(store).Value);
        Assert.True(store.Remove(unrelated).IsSuccess);
        Assert.Same(before, ZoneIndex.Read(store).Value);
    }

    [Fact]
    public void At_FallsBackWhenAnUnrelatedHierarchyIsBroken()
    {
        var store = BuildMap(out var camp, out _, out _);
        var broken = Zones.Create(store, "broken",
            new ZoneBounds(100, 100, 110, 110)).Value;
        var zone = store.Get<Zone>(broken).Value;
        Assert.True(store.Set(broken, zone with { Parent = broken }).IsSuccess);

        // The old per-point rule did not inspect an unrelated broken chain.
        Assert.Equal(camp, Zones.At(store, new WorldPosition(8, 8)).Value);
        Assert.Equal("world.broken_hierarchy",
            Zones.At(store, new WorldPosition(105, 105)).Error?.Code);
    }

    [Fact]
    public void SpatialTree_HandlesExtremeCoordinatesWithoutOverflow()
    {
        var store = new EntityStore();
        var root = Zones.Create(store, "root", new ZoneBounds(
            long.MinValue, long.MinValue, long.MaxValue, long.MaxValue)).Value;
        var low = Zones.Create(store, "low", new ZoneBounds(
            long.MinValue, long.MinValue,
            long.MinValue + 10, long.MinValue + 10), root).Value;
        var high = Zones.Create(store, "high", new ZoneBounds(
            long.MaxValue - 10, long.MaxValue - 10,
            long.MaxValue, long.MaxValue), root).Value;
        var index = ZoneIndex.Read(store).Value;

        Assert.Equal(low, index.DeepestAt(
            new WorldPosition(long.MinValue, long.MinValue)));
        Assert.Equal(high, index.DeepestAt(
            new WorldPosition(long.MaxValue, long.MaxValue)));
        Assert.Equal(root, index.DeepestAt(new WorldPosition(0, 0)));
    }

    private static EntityId? LinearDeepestAt(
        EntityStore store, WorldPosition position)
    {
        EntityId? best = null;
        var bestDepth = -1;
        foreach (var id in store.With<Zone>())
        {
            var zone = store.Get<Zone>(id);
            Assert.True(zone.IsSuccess);
            if (!zone.Value.Bounds.Contains(position))
                continue;

            var ancestors = Zones.Ancestors(store, id);
            Assert.True(ancestors.IsSuccess);
            if (ancestors.Value.Length > bestDepth)
            {
                best = id;
                bestDepth = ancestors.Value.Length;
            }
        }
        return best;
    }

    private static bool LinearIsBlocked(
        EntityStore store, WorldPosition position)
        => LinearDeepestAt(store, position) is { } id
            && store.Get<Zone>(id).Value.BlocksMovement;
}
