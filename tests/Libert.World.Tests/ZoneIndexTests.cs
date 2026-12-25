using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.World.Tests;

/// <summary>
/// The zone index is the same rule as <see cref="Zones.At"/> and
/// <see cref="Zones.IsBlocked"/>, read once instead of once per point. These
/// facts do not fuzz: they compare the two implementations on every cell of a
/// small map, so a disagreement cannot hide between two random draws.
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
    public void DeepestAt_AgreesWithZonesAt_OnEveryCell()
    {
        var store = BuildMap(out _, out _, out _);
        var index = ZoneIndex.Read(store).Value;

        foreach (var position in EveryCell())
        {
            var expected = Zones.At(store, position);
            var actual = index.DeepestAt(position);

            if (expected.IsFailure)
            {
                Assert.Equal("world.no_zone", expected.Error?.Code);
                Assert.Null(actual);
                continue;
            }

            Assert.Equal(expected.Value, actual);
        }
    }

    [Fact]
    public void IsBlocked_AgreesWithZonesIsBlocked_OnEveryCell()
    {
        var store = BuildMap(out _, out _, out _);
        var index = ZoneIndex.Read(store).Value;

        foreach (var position in EveryCell())
            Assert.Equal(Zones.IsBlocked(store, position).Value,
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
}
