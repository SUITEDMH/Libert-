using Libert.AI;

namespace Libert.AI.Tests;

public sealed class NpcObjectivePlannerTests
{
    [Fact]
    public void Thresholds_AreInclusiveAndEnergyWinsSimultaneously()
    {
        Assert.Equal(NpcObjectiveKind.Eat,
            NpcObjectiveRules.PriorityKind(new Needs(70, 31)));
        Assert.Null(NpcObjectiveRules.PriorityKind(new Needs(69, 31)));
        Assert.Equal(NpcObjectiveKind.Rest,
            NpcObjectiveRules.PriorityKind(new Needs(0, 30)));
        Assert.Null(NpcObjectiveRules.PriorityKind(new Needs(0, 31)));
        Assert.Equal(NpcObjectiveKind.Rest,
            NpcObjectiveRules.PriorityKind(new Needs(70, 30)));
    }

    [Fact]
    public void WithoutNeeds_TheFirstCatalogEntryIsSelectedDeterministically()
    {
        var catalog = NpcHabitCatalog.Default;
        var selected = NpcObjectivePlanner.Select(
            Needs.Fresh, current: null, catalog);

        Assert.True(selected.IsSuccess);
        Assert.Equal(catalog.First.GetValueOrDefault().Id, selected.Value.GetValueOrDefault().HabitId);
    }

    [Fact]
    public void ActiveHabit_ContinuesWithoutResettingItsRemainingTime()
    {
        var catalog = NpcHabitCatalog.Default;
        var wander = catalog.Habits.Single(habit => habit.Kind == NpcObjectiveKind.Wander);
        var current = NpcObjectivePlanner.FromHabit(wander) with { RemainingTicks = 2 };

        var selected = NpcObjectivePlanner.Select(Needs.Fresh, current, catalog);

        Assert.True(selected.IsSuccess);
        Assert.Equal(current, selected.Value.GetValueOrDefault());
    }

    [Fact]
    public void NeedsObjective_InterruptsAnActiveHabit()
    {
        var catalog = NpcHabitCatalog.Default;
        var wander = catalog.Habits.Single(habit => habit.Kind == NpcObjectiveKind.Wander);
        var current = NpcObjectivePlanner.FromHabit(wander);

        var selected = NpcObjectivePlanner.Select(new Needs(0, 30), current, catalog);

        Assert.True(selected.IsSuccess);
        var objective = selected.Value.GetValueOrDefault();
        Assert.Equal(NpcObjectiveKind.Rest, objective.Kind);
        Assert.Null(objective.HabitId);
    }

    [Fact]
    public void UnknownOrMismatchedHabit_IsRefused()
    {
        var catalog = NpcHabitCatalog.Default;
        var unknown = new NpcHabit(
            Libert.Core.Identity.ContentId.Parse("npc.habit.missing"),
            NpcObjectiveKind.Wander, 4, null, 0, 0);
        var unknownResult = NpcObjectivePlanner.Select(
            Needs.Fresh, NpcObjectivePlanner.FromHabit(unknown), catalog);
        Assert.True(unknownResult.IsFailure);
        Assert.Equal("ai.npc_habit_unknown", unknownResult.Error?.Code);

        var eat = catalog.Habits.Single(habit => habit.Kind == NpcObjectiveKind.Eat);
        var mismatched = NpcObjectivePlanner.FromHabit(eat) with
        {
            DurationTicks = eat.DurationTicks + 1,
            RemainingTicks = eat.DurationTicks + 1
        };
        var mismatchResult = NpcObjectivePlanner.Select(Needs.Fresh, mismatched, catalog);
        Assert.True(mismatchResult.IsFailure);
        Assert.Equal("ai.npc_habit_mismatch", mismatchResult.Error?.Code);
    }
}
