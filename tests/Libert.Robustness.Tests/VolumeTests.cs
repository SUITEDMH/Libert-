using Libert.AI;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.World;

namespace Libert.Robustness.Tests;

/// <summary>
/// Volume abuse: thousands of entities, a thousand-level zone chain, a big
/// capture round-trip, and a herd of wanderers. The contract: counts stay
/// exact, At keeps answering, restores keep every entity, and wanderers
/// never leave the zone they were given.
/// </summary>
public sealed class VolumeTests
{
    [Fact]
    public void TenThousandEntities_QueriesStayExact()
    {
        var store = new EntityStore();
        for (var i = 0; i < 10_000; i++)
        {
            var id = store.Create().Value;
            Assert.True(store.Set(id, new Location(
                new WorldPosition(i % 100, i / 100))).IsSuccess);
        }

        Assert.Equal(10_000, store.Count);
        Assert.Equal(10_000, store.With<Location>().Length);
        Assert.Equal(10_000, store.All().Distinct().Count());

        for (var i = 0; i < 5_000; i++)
            Assert.True(store.Remove(store.All()[i]).IsSuccess);

        Assert.Equal(5_000, store.Count);
        Assert.Equal(5_000, store.With<Location>().Length);
    }

    [Fact]
    public void ThousandLevelZoneChain_AtStillAnswers()
    {
        var store = new EntityStore();
        var parent = default(EntityId?);
        EntityId deepest = default;

        for (var level = 0; level < 1_000; level++)
        {
            var inset = level;
            var bounds = new ZoneBounds(
                inset, inset, 5_000 - inset, 5_000 - inset);
            var created = parent is { } existing
                ? Zones.Create(store, $"deep.{level}", bounds, existing)
                : Zones.Create(store, $"deep.{level}", bounds);
            Assert.True(created.IsSuccess, $"niveau {level}");
            parent = created.Value;
            deepest = created.Value;
        }

        var at = Zones.At(store, new WorldPosition(2_500, 2_500));
        Assert.True(at.IsSuccess);
        Assert.Equal(deepest, at.Value);

        var ancestors = Zones.Ancestors(store, deepest);
        Assert.True(ancestors.IsSuccess);
        Assert.Equal(999, ancestors.Value.Length);
    }

    [Fact]
    public async Task BigCapture_RestoresEveryEntity()
    {
        var world = new TestWorld(seed: 21ul);
        await world.InitializeAsync();
        for (var i = 0; i < 2_000; i++)
        {
            var id = world.Store.Create().Value;
            Assert.True(world.Store.Set(id, new Needs(
                i % 101, (i * 7) % 101)).IsSuccess);
        }

        Assert.True((await world.Session.SaveAsync()).IsSuccess);
        Assert.True((await world.Session.StopAsync()).IsSuccess);
        await world.RestoreFromLastCaptureAsync();

        Assert.Equal(2_000, world.Store.Count);
        Assert.Equal(2_000, world.Store.With<Needs>().Length);
        Assert.True((await world.Session.ResumeAsync()).IsSuccess);
        Assert.True(world.Session.Update(TimeSpan.FromSeconds(1)).IsSuccess);
    }

    [Fact]
    public async Task Wanderers_NeverLeaveThePlain()
    {
        var world = new TestWorld(seed: 22ul);
        await world.InitializeAsync();
        Assert.True(Zones.Create(world.Store, "plain",
            new ZoneBounds(0, 0, 100, 100)).IsSuccess);

        var rng = new Random(22);
        var ids = new List<EntityId>();
        for (var i = 0; i < 100; i++)
        {
            var id = world.Store.Create().Value;
            var start = new WorldPosition(
                rng.Next(0, 101), rng.Next(0, 101));
            Assert.True(world.Store.Set(id, new Location(start)).IsSuccess);
            Assert.True(world.Store.Set(id, new Walker(
                start, SpeedPerSecond: 8, CarryUnitTicks: 0)).IsSuccess);
            ids.Add(id);
        }

        for (var tick = 0; tick < 100; tick++)
        {
            Assert.True(
                world.Session.Update(TimeSpan.FromSeconds(1)).IsSuccess);
            foreach (var id in ids)
            {
                var position = world.Store.Get<Location>(id).Value.Position;
                Assert.InRange(position.X, 0, 100);
                Assert.InRange(position.Y, 0, 100);
            }
        }
    }
}
