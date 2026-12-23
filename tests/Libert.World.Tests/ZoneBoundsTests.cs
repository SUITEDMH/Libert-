namespace Libert.World.Tests;

public sealed class ZoneBoundsTests
{
    [Fact]
    public void Contains_IsInclusiveOnEveryEdge()
    {
        var bounds = new ZoneBounds(0, 0, 10, 20);

        Assert.True(bounds.Contains(new WorldPosition(0, 0)));
        Assert.True(bounds.Contains(new WorldPosition(10, 20)));
        Assert.True(bounds.Contains(new WorldPosition(5, 10)));
        Assert.False(bounds.Contains(new WorldPosition(-1, 5)));
        Assert.False(bounds.Contains(new WorldPosition(5, 21)));
    }

    [Fact]
    public void Overlaps_RequiresIntersectingInteriors()
    {
        var left = new ZoneBounds(0, 0, 10, 10);

        // Shared border or shared corner: no overlap.
        Assert.False(left.Overlaps(new ZoneBounds(10, 0, 20, 10)));
        Assert.False(left.Overlaps(new ZoneBounds(10, 10, 20, 20)));
        // Interiors that actually meet: overlap.
        Assert.True(left.Overlaps(new ZoneBounds(9, 0, 20, 10)));
        // Overlap on X but only touching on Y: still no overlap.
        Assert.False(left.Overlaps(new ZoneBounds(5, 10, 15, 20)));
        // Overlap is symmetric.
        Assert.Equal(
            left.Overlaps(new ZoneBounds(9, 9, 15, 15)),
            new ZoneBounds(9, 9, 15, 15).Overlaps(left));
    }

    [Fact]
    public void IsValid_RequiresOrderedBounds()
    {
        Assert.True(new ZoneBounds(0, 0, 1, 1).IsValid);
        Assert.True(new ZoneBounds(5, 5, 5, 5).IsValid);
        Assert.False(new ZoneBounds(1, 0, 0, 1).IsValid);
        Assert.False(new ZoneBounds(0, 1, 1, 0).IsValid);
    }
}
