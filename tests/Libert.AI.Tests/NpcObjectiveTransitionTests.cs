using Libert.AI;
using Libert.Core.Identity;

namespace Libert.AI.Tests;

public sealed class NpcObjectiveTransitionTests
{
    [Fact]
    public void Eating_AppliesItsEffectAndThenReevaluatesNeeds()
    {
        var initial = NpcObjectiveState.Initial(new Needs(70, 100));

        var advanced = NpcObjectiveTransition.Advance(
            initial, NpcSimulationCadence.TicksPerSecond, NpcHabitCatalog.Default);

        Assert.True(advanced.IsSuccess);
        Assert.Equal(20, advanced.Value.Needs.Hunger);
        Assert.Equal(100, advanced.Value.Needs.Energy);
        Assert.Equal(NpcHabitCatalog.Default.First.GetValueOrDefault().Id,
            advanced.Value.Objective.GetValueOrDefault().HabitId);
    }

    [Fact]
    public void RestingFirst_WhenBothNeedsAreActive()
    {
        var initial = NpcObjectiveState.Initial(new Needs(70, 30));

        var advanced = NpcObjectiveTransition.Advance(
            initial, NpcSimulationCadence.TicksPerSecond, NpcHabitCatalog.Default);

        Assert.True(advanced.IsSuccess);
        Assert.Equal(new Needs(70, 80), advanced.Value.Needs);
        var next = advanced.Value.Objective.GetValueOrDefault();
        Assert.Equal(NpcObjectiveKind.Eat, next.Kind);
        Assert.Null(next.HabitId);
    }

    [Fact]
    public void CompletedHabit_SelectsTheFirstHabitNotTheNextInACycle()
    {
        var catalog = NpcHabitCatalog.Default;
        var wander = catalog.Habits.Single(h => h.Kind == NpcObjectiveKind.Wander);
        var current = NpcObjectivePlanner.FromHabit(wander) with { RemainingTicks = 1 };
        var initial = new NpcObjectiveState(Needs.Fresh, current);

        var advanced = NpcObjectiveTransition.Advance(initial, 1, catalog);

        Assert.True(advanced.IsSuccess);
        Assert.Equal(catalog.First.GetValueOrDefault().Id,
            advanced.Value.Objective.GetValueOrDefault().HabitId);
        Assert.Equal(Needs.Fresh, advanced.Value.Needs);
    }

    [Fact]
    public void SegmentedAdvance_MatchesEverySingleTickPrefix()
    {
        var catalog = NpcHabitCatalog.Default;
        var initial = NpcObjectiveState.Initial(new Needs(70, 100));
        var expected = initial;

        for (var elapsed = 0; elapsed <= 1_100; elapsed++)
        {
            var actual = NpcObjectiveTransition.Advance(initial, elapsed, catalog);
            Assert.True(actual.IsSuccess);
            Assert.Equal(expected, actual.Value);

            var oneTick = NpcSimulationLevels.Detailed(expected, catalog);
            Assert.True(oneTick.IsSuccess);
            expected = oneTick.Value.State;
        }
    }

    [Fact]
    public void ExtremelyLongAdvance_TerminatesAtARepeatedCycle()
    {
        var advanced = NpcObjectiveTransition.Advance(
            NpcObjectiveState.Initial(Needs.Fresh), long.MaxValue,
            NpcHabitCatalog.Default);

        Assert.True(advanced.IsSuccess);
        Assert.True(NpcObjectiveRules.ValidateState(advanced.Value).IsSuccess);
    }

    [Fact]
    public void NegativeTimeAndUnknownHabits_AreRefused()
    {
        var initial = NpcObjectiveState.Initial(Needs.Fresh);
        var negative = NpcObjectiveTransition.Advance(
            initial, -1, NpcHabitCatalog.Default);
        Assert.True(negative.IsFailure);
        Assert.Equal("ai.npc_duration_negative", negative.Error?.Code);

        var unknown = new NpcHabit(
            ContentId.Parse("npc.habit.missing"), NpcObjectiveKind.Wander,
            4, null, 0, 0);
        var state = new NpcObjectiveState(
            Needs.Fresh, NpcObjectivePlanner.FromHabit(unknown));
        var unknownResult = NpcObjectiveTransition.Advance(
            state, 1, NpcHabitCatalog.Default);
        Assert.True(unknownResult.IsFailure);
        Assert.Equal("ai.npc_habit_unknown", unknownResult.Error?.Code);
        Assert.True(NpcObjectiveTransition.Advance(
            state, 0, NpcHabitCatalog.Default).IsFailure);
    }
}
