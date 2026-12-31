using Libert.World;

namespace Libert.World.Tests;

public sealed class PresentationDetailTests
{
    [Fact]
    public void Detail_UsesChebyshevDistanceAndIncludesTheBoundary()
    {
        var focus = new WorldPosition(10, 10);

        Assert.Equal(PresentationDetail.Detailed,
            PresentationDetailRules.For(focus, new WorldPosition(13, 12), 3));
        Assert.Equal(PresentationDetail.Simple,
            PresentationDetailRules.For(focus, new WorldPosition(14, 10), 3));
        Assert.Equal(PresentationDetail.Simple,
            PresentationDetailRules.For(focus, new WorldPosition(10, 14), 3));
    }

    [Fact]
    public void Detail_AndCulling_FailOpenWithoutAReadableFocus()
    {
        var point = new WorldPosition(long.MaxValue, long.MinValue);

        Assert.Equal(PresentationDetail.Detailed,
            PresentationDetailRules.For(null, point, 0));
        Assert.True(PresentationDetailRules.IsVisible(null, point, 0));
    }

    [Fact]
    public void Culling_DoesNotChangeTheSuppliedPoints()
    {
        var focus = new WorldPosition(0, 0);
        var near = new WorldPosition(4, -4);
        var far = new WorldPosition(5, 0);

        Assert.True(PresentationDetailRules.IsVisible(focus, near, 4));
        Assert.False(PresentationDetailRules.IsVisible(focus, far, 4));
        Assert.Equal(new WorldPosition(4, -4), near);
        Assert.Equal(new WorldPosition(5, 0), far);
    }

    [Fact]
    public void Distance_UsesDecimalArithmeticForExtremeCoordinates()
    {
        var focus = new WorldPosition(long.MinValue, long.MinValue);
        var point = new WorldPosition(long.MaxValue, long.MaxValue);

        Assert.Equal(PresentationDetail.Simple,
            PresentationDetailRules.For(focus, point, long.MaxValue - 1));
    }
}
