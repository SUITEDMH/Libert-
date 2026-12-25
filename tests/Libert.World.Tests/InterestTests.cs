using Libert.Core.Entities;
using Libert.Core.Identity;

namespace Libert.World;

/// <summary>
/// The focus filter of ARCH-007 §3.3: Chebyshev distance around a
/// readable focus, inclusive border, and a fail-open world when no
/// focus can be read.
/// </summary>
public sealed class InterestTests
{
    [Fact]
    public void IsNear_WithNoFocus_KeepsEverything()
    {
        var store = new EntityStore();

        Assert.True(Interest.IsNear(store, null,
            new WorldPosition(999, 999), radiusCells: 5));
    }

    [Fact]
    public void IsNear_MeasuresTheChebyshevDistanceInclusively()
    {
        var store = new EntityStore();
        var focus = store.Create().Value;
        Assert.True(store.Set(focus, new Location(
            new WorldPosition(10, 10))).IsSuccess);

        Assert.True(Interest.IsNear(store, focus,
            new WorldPosition(15, 12), radiusCells: 5));
        Assert.True(Interest.IsNear(store, focus,
            new WorldPosition(15, 15), radiusCells: 5));
        Assert.False(Interest.IsNear(store, focus,
            new WorldPosition(16, 10), radiusCells: 5));
        Assert.False(Interest.IsNear(store, focus,
            new WorldPosition(4, 4), radiusCells: 5));
    }

    [Fact]
    public void IsNear_WithAnUnreadableFocus_FailsOpen()
    {
        var store = new EntityStore();
        var ghost = store.Create().Value;

        Assert.True(Interest.IsNear(store, ghost,
            new WorldPosition(500, 500), radiusCells: 1));
    }

    [Fact]
    public void IsNear_WithANegativeRadius_KeepsOnlyTheFocusCell()
    {
        var store = new EntityStore();
        var focus = store.Create().Value;
        Assert.True(store.Set(focus, new Location(
            new WorldPosition(10, 10))).IsSuccess);

        Assert.True(Interest.IsNear(store, focus,
            new WorldPosition(10, 10), radiusCells: -3));
        Assert.False(Interest.IsNear(store, focus,
            new WorldPosition(11, 10), radiusCells: -3));
    }
}

public sealed class InterestExtremeTests
{
    [Fact]
    public void IsNear_WithExtremeLongValues_DoesNotOverflow()
    {
        var store = new EntityStore();
        var focus = store.Create().Value;
        Assert.True(store.Set(focus, new Location(new WorldPosition(
            long.MinValue, long.MaxValue))).IsSuccess);

        // Far outside any radius, and measured without an exception.
        Assert.False(Interest.IsNear(store, focus,
            new WorldPosition(long.MaxValue, long.MinValue),
            radiusCells: 10));
        Assert.True(Interest.IsNear(store, focus,
            new WorldPosition(long.MinValue, long.MaxValue),
            radiusCells: 0));
    }
}
