using Libert.World;

namespace Libert.AI.Tests;

public sealed class NpcSimulationLevelPolicyTests
{
    private static readonly WorldPosition Focus = new(0, 0);

    [Theory]
    [InlineData(0, NpcSimulationLevel.Detailed)]
    [InlineData(4, NpcSimulationLevel.Detailed)]
    [InlineData(5, NpcSimulationLevel.Intermediate)]
    [InlineData(8, NpcSimulationLevel.Intermediate)]
    [InlineData(9, NpcSimulationLevel.Aggregated)]
    [InlineData(12, NpcSimulationLevel.Aggregated)]
    public void Select_UsesValidatedDistanceBands(long distance, NpcSimulationLevel expected)
    {
        var actual = NpcSimulationLevelPolicy.Select(
            Focus, new WorldPosition(distance, 0), radiusCells: 12);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(4, 4, NpcSimulationLevel.Detailed)]
    [InlineData(5, 5, NpcSimulationLevel.Intermediate)]
    [InlineData(8, 8, NpcSimulationLevel.Intermediate)]
    [InlineData(9, 9, NpcSimulationLevel.Aggregated)]
    [InlineData(12, 12, NpcSimulationLevel.Aggregated)]
    public void Select_UsesChebyshevDistance(
        long x, long y, NpcSimulationLevel expected)
    {
        var actual = NpcSimulationLevelPolicy.Select(
            Focus, new WorldPosition(x, y), radiusCells: 12);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Select_DoesNotExpandBandsForALargerProjection()
    {
        var actual = NpcSimulationLevelPolicy.Select(
            Focus, new WorldPosition(13, 0), radiusCells: 14);

        Assert.Equal(NpcSimulationLevel.Aggregated, actual);
        Assert.Equal(12, NpcSimulationLevelPolicy.ProjectionRadiusCells);
    }

    [Fact]
    public void Select_DoesNotExpandBandsForASmallerProjection()
    {
        Assert.Equal(NpcSimulationLevel.Detailed,
            NpcSimulationLevelPolicy.Select(Focus, new WorldPosition(4, 0), radiusCells: 4));
        Assert.Equal(NpcSimulationLevel.Intermediate,
            NpcSimulationLevelPolicy.Select(Focus, new WorldPosition(5, 0), radiusCells: 5));
        Assert.Equal(NpcSimulationLevel.Aggregated,
            NpcSimulationLevelPolicy.Select(Focus, new WorldPosition(9, 0), radiusCells: 9));
    }

    [Fact]
    public void Select_HandlesExtremeCoordinatesWithoutOverflow()
    {
        var actual = NpcSimulationLevelPolicy.Select(
            new WorldPosition(long.MinValue, long.MinValue),
            new WorldPosition(long.MaxValue, long.MaxValue),
            radiusCells: long.MaxValue);

        Assert.Equal(NpcSimulationLevel.Aggregated, actual);
    }
}
