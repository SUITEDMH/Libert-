using Libert.Core.Entities;
using Libert.World;
using Xunit;

namespace Libert.World.Tests;

/// <summary>
/// Finding a zone by its name, for a resume that rebuilds the view from the
/// restored store rather than creating the map again. Same rule as anywhere else:
/// a name is a label, so a shared name is a refusal, not a choice.
/// </summary>
public sealed class ZonesNamedTests
{
    private static EntityStore StoreWithCamp()
    {
        var store = new EntityStore();
        var plain = Zones.Create(store, "plaine", new ZoneBounds(0, 0, 100, 100));
        Assert.True(plain.IsSuccess);
        Assert.True(Zones.Create(store, "camp", new ZoneBounds(10, 10, 40, 40),
            plain.Value).IsSuccess);
        return store;
    }

    [Fact]
    public void AZoneCarriedOnce_IsFoundWithItsBounds()
    {
        var store = StoreWithCamp();

        var found = Zones.Named(store, "camp");

        Assert.True(found.IsSuccess, found.Error?.Message);
        var zone = store.Get<Zone>(found.Value);
        Assert.True(zone.IsSuccess);
        Assert.Equal(new ZoneBounds(10, 10, 40, 40), zone.Value.Bounds);
    }

    [Fact]
    public void AZoneNameNobodyCarries_IsRefused()
    {
        var store = StoreWithCamp();

        var found = Zones.Named(store, "grotte");

        Assert.True(found.IsFailure);
        Assert.Equal("world.zone_not_found", found.Error?.Code);
    }

    /// <summary>
    /// Zones refuse overlapping siblings, so two zones with the same name cannot
    /// usually coexist; this pins the rule anyway, because the day a hierarchy
    /// allows it, the resume must not pick one at random.
    /// </summary>
    [Fact]
    public void AZoneNameCarriedTwice_IsRefused()
    {
        var store = new EntityStore();
        var plain = Zones.Create(store, "plaine", new ZoneBounds(0, 0, 100, 100));
        Assert.True(plain.IsSuccess);
        Assert.True(Zones.Create(store, "camp", new ZoneBounds(10, 10, 40, 40),
            plain.Value).IsSuccess);
        Assert.True(Zones.Create(store, "camp", new ZoneBounds(50, 50, 60, 60),
            plain.Value).IsSuccess);

        var found = Zones.Named(store, "camp");

        Assert.True(found.IsFailure);
        Assert.Equal("world.zone_name_ambiguous", found.Error?.Code);
    }

    [Fact]
    public void TheNameMustMatchExactly()
    {
        var store = StoreWithCamp();

        Assert.True(Zones.Named(store, "Camp").IsFailure);
        Assert.True(Zones.Named(store, "camp ").IsFailure);
    }

    [Fact]
    public void AnEntityWithoutAZone_IsNotACandidate()
    {
        var store = StoreWithCamp();
        Assert.True(store.Create().IsSuccess);

        var found = Zones.Named(store, "camp");

        Assert.True(found.IsSuccess, found.Error?.Message);
    }
}
