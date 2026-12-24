using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.World;

namespace Libert.Robustness.Tests;

/// <summary>
/// Adversarial sequences against the zone hierarchy: extreme depth, points
/// far outside every zone, huge coordinates. The rules under test come
/// from Libert.World: children stay inside their parents, cycles are
/// refused, and At answers only when a zone contains the point.
/// </summary>
public sealed class AbsurdWorldTests
{
    [Fact]
    public void DeepChain_HundredLevels_AtReturnsTheDeepest()
    {
        var store = new EntityStore();
        var parent = default(EntityId?);
        var levels = 100;
        EntityId deepest = default;

        for (var level = 0; level < levels; level++)
        {
            // Each zone is one unit smaller on every side, always inside
            // its parent:100 levels of nesting without a single overlap.
            var inset = level;
            var bounds = new ZoneBounds(
                inset, inset, 1000 - inset, 1000 - inset);
            var created = parent is { } existing
                ? Zones.Create(store, $"zone.{level}", bounds, existing)
                : Zones.Create(store, $"zone.{level}", bounds);
            Assert.True(created.IsSuccess,
                $"niveau {level} : {created.Error?.Code}");
            parent = created.Value;
            deepest = created.Value;
        }

        Assert.Equal(levels, store.Count);
        Assert.True(Zones.At(
            store, new WorldPosition(500, 500)).IsSuccess);
        Assert.Equal(deepest, Zones.At(
            store, new WorldPosition(500, 500)).Value);

        var ancestors = Zones.Ancestors(store, deepest);
        Assert.True(ancestors.IsSuccess);
        Assert.Equal(levels - 1, ancestors.Value.Length);
    }

    [Fact]
    public void At_FarOutsideEveryZone_IsRefusedNotOverflowing()
    {
        var store = new EntityStore();
        Assert.True(Zones.Create(
            store, "plain", new ZoneBounds(0, 0, 100, 100)).IsSuccess);

        foreach (var (x, y) in new (long, long)[]
        {
            (-1, 0), (0, -1), (101, 50), (50, 101),
            (long.MinValue, 0), (0, long.MaxValue),
            (long.MaxValue, long.MaxValue), (long.MinValue, long.MinValue)
        })
        {
            var at = Zones.At(store, new WorldPosition(x, y));
            Assert.True(at.IsFailure, $"accepté : ({x}, {y})");
            Assert.False(string.IsNullOrEmpty(at.Error?.Code));
        }
    }

    [Fact]
    public void Create_InvertedBounds_AreRefused_EverythingElseSurvives()
    {
        var store = new EntityStore();

        foreach (var bounds in new[]
        {
            new ZoneBounds(10, 10, 5, 5),      // inverted
            new ZoneBounds(-1, -1, -5, -5),    // inverted negatives
        })
        {
            var created = Zones.Create(store, "junk", bounds);
            Assert.True(created.IsFailure);
            Assert.False(string.IsNullOrEmpty(created.Error?.Code));
        }

        // Inclusive edges: a single cell is a real zone. The whole long
        // range is non-inverted but its span would overflow, so the engine
        // refuses it instead of computing a negative width: no crash, a
        // proper error either way.
        Assert.True(Zones.Create(
            store, "cell", new ZoneBounds(10, 10, 10, 10)).IsSuccess);
        var everything = Zones.Create(store, "everything",
            new ZoneBounds(
                long.MinValue, long.MinValue,
                long.MaxValue, long.MaxValue));
        Assert.True(everything.IsFailure);
        Assert.False(string.IsNullOrEmpty(everything.Error?.Code));

        Assert.Equal(1, store.Count);
    }

    [Fact]
    public void Child_WithTheSameBoundsAsItsParent_IsAllowedByTheSubsetRule()
    {
        var store = new EntityStore();
        var parent = Zones.Create(
            store, "parent", new ZoneBounds(0, 0, 10, 10));
        Assert.True(parent.IsSuccess);

        // The documented rule is child inside parent (subset includes
        // equality): an equal-bounds child is accepted. At returns the
        // deepest zone containing the point, so the child wins over the
        // parent; the first-created tie-break only applies at equal depth.
        var child = Zones.Create(
            store, "child", new ZoneBounds(0, 0, 10, 10), parent.Value);
        Assert.True(child.IsSuccess);
        Assert.Equal(child.Value, Zones.At(
            store, new WorldPosition(5, 5)).Value);
    }

    [Fact]
    public void Create_ParentIsNotAZone_IsRefused()
    {
        var store = new EntityStore();
        var plainEntity = store.Create().Value;

        var created = Zones.Create(
            store, "stray", new ZoneBounds(0, 0, 10, 10), plainEntity);

        Assert.True(created.IsFailure);
    }
}
