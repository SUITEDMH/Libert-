using Libert.AI;
using Libert.Core.Identity;

namespace Libert.AI.Tests;

public sealed class NpcHabitCatalogTests
{
    [Fact]
    public void DefaultCatalog_HasTheValidatedMinimalContent()
    {
        var catalog = NpcHabitCatalog.Default;

        Assert.Equal(3, catalog.Habits.Count);
        Assert.Equal("npc.habit.eat", catalog.First.GetValueOrDefault().Id.ToString());
        Assert.Equal(60, catalog.Habits.Single(h => h.Kind == NpcObjectiveKind.Eat).DurationTicks);
        Assert.Equal(60, catalog.Habits.Single(h => h.Kind == NpcObjectiveKind.Rest).DurationTicks);
        Assert.Equal(4, catalog.Habits.Single(h => h.Kind == NpcObjectiveKind.Wander).DurationTicks);
        Assert.Equal(-50, catalog.Habits.Single(h => h.Kind == NpcObjectiveKind.Eat).HungerDelta);
        Assert.Equal(50, catalog.Habits.Single(h => h.Kind == NpcObjectiveKind.Rest).EnergyDelta);
    }

    [Fact]
    public void Catalog_SortsByContentIdRegardlessOfInputOrder()
    {
        var created = NpcHabitCatalog.TryCreate(NpcHabitCatalog.Default.Habits.Reverse());

        Assert.True(created.IsSuccess);
        Assert.Equal(NpcHabitCatalog.Default.Habits, created.Value.Habits);
    }

    [Fact]
    public void InvalidHabits_AreRefusedWithoutACatalog()
    {
        var valid = NpcHabitCatalog.Default.Habits[0];
        var cases = new[]
        {
            valid with { Id = default(ContentId) },
            valid with { Kind = (NpcObjectiveKind)99 },
            valid with { DurationTicks = 0 },
            valid with { HungerDelta = 101 },
            valid with { EnergyDelta = -101 }
        };

        foreach (var habit in cases)
        {
            var result = NpcHabitCatalog.TryCreate([habit]);
            Assert.True(result.IsFailure);
        }

        var duplicate = NpcHabitCatalog.TryCreate([valid, valid]);
        Assert.True(duplicate.IsFailure);
        Assert.Equal("ai.npc_habit_duplicate", duplicate.Error?.Code);
    }
}
