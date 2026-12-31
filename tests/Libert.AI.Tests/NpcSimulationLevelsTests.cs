using Libert.AI;
using Libert.World;

namespace Libert.AI.Tests;

public sealed class NpcSimulationLevelsTests
{
    [Theory]
    [InlineData(0, 100)]
    [InlineData(70, 30)]
    [InlineData(70, 100)]
    [InlineData(0, 30)]
    public void AllLevels_HaveTheSameLogicalStateAfterTheSameDuration(int hunger, int energy)
    {
        var catalog = NpcHabitCatalog.Default;
        var initial = NpcObjectiveState.Initial(new Needs(hunger, energy));
        const int totalTicks = 240; // four simulated seconds at 60 Hz

        var detailed = initial;
        for (var tick = 0; tick < totalTicks; tick++)
            detailed = Advance(NpcSimulationLevels.Detailed(detailed, catalog));

        var intermediate = initial;
        for (var batch = 0; batch < totalTicks / 4; batch++)
            intermediate = Advance(NpcSimulationLevels.Intermediate(intermediate, catalog));

        var aggregated = initial;
        for (var batch = 0; batch < totalTicks / 60; batch++)
            aggregated = Advance(NpcSimulationLevels.Aggregated(aggregated, catalog));

        Assert.Equal(detailed, intermediate);
        Assert.Equal(detailed, aggregated);
    }

    [Fact]
    public void FrozenAdvance_ReturnsTheInputAndDoesNotCreateCatchUp()
    {
        var catalog = NpcHabitCatalog.Default;
        var initial = NpcObjectiveState.Initial(new Needs(70, 30));

        var frozen = NpcSimulationLevels.Aggregated(initial, catalog, isProjected: false);

        Assert.True(frozen.IsSuccess);
        Assert.True(frozen.Value.IsFrozen);
        Assert.Equal(0, frozen.Value.ConsumedTicks);
        Assert.Equal(initial, frozen.Value.State);

        var direct = NpcSimulationLevels.Aggregated(initial, catalog);
        var afterFrozen = NpcSimulationLevels.Aggregated(frozen.Value.State, catalog);
        Assert.Equal(direct.Value.State, afterFrozen.Value.State);
    }

    [Fact]
    public void Projection_UsesInterestAndNoFocusFailsOpen()
    {
        var catalog = NpcHabitCatalog.Default;
        var initial = NpcObjectiveState.Initial(Needs.Fresh);
        var focus = new WorldPosition(0, 0);
        var outside = new WorldPosition(5, 5);

        var frozen = NpcSimulationLevels.AdvanceWithProjection(
            initial, NpcSimulationLevel.Detailed, catalog, focus, outside, radiusCells: 4);
        var projected = NpcSimulationLevels.AdvanceWithProjection(
            initial, NpcSimulationLevel.Detailed, catalog, focus, outside, radiusCells: 5);
        var noFocus = NpcSimulationLevels.AdvanceWithProjection(
            initial, NpcSimulationLevel.Detailed, catalog, null, outside, radiusCells: 0);

        Assert.True(frozen.Value.IsFrozen);
        Assert.False(projected.Value.IsFrozen);
        Assert.False(noFocus.Value.IsFrozen);
    }

    private static NpcObjectiveState Advance(
        Libert.Core.Results.Result<NpcSimulationResult> result)
    {
        Assert.True(result.IsSuccess);
        Assert.False(result.Value.IsFrozen);
        return result.Value.State;
    }
}
