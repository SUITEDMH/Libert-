using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;

namespace Libert.AI.Tests;

public sealed class NpcRelationBonusTests
{
    [Fact]
    public void Calculate_ReevaluatesATargetThatBecomesAmbiguousThenUniqueAgain()
    {
        var store = new EntityStore();
        var definition = ContentId.Parse("test.relation_target");
        var npc = store.Create().Value;
        var target = store.Create(definition).Value;
        Assert.True(store.Set(npc, new SocialRelations(
        [
            new RelationLink(target, RelationKind.Friend, 80),
        ])).IsSuccess);
        var habit = new NpcHabit(
            ContentId.Parse("npc.habit.relation"), NpcObjectiveKind.Wander,
            60, null, 0, 0, RelationTarget: definition,
            RelationKind: RelationKind.Friend, RelationWeight: 100);

        Assert.Equal(80, NpcRelationBonus.Calculate(store, npc, habit));

        var duplicate = store.Create(definition).Value;
        Assert.Equal(0, NpcRelationBonus.Calculate(store, npc, habit));

        Assert.True(store.Remove(duplicate).IsSuccess);
        Assert.Equal(80, NpcRelationBonus.Calculate(store, npc, habit));
    }

    [Fact]
    public void Calculate_DefaultRelations_ReturnsNoBonus()
    {
        var store = new EntityStore();
        var definition = ContentId.Parse("test.relation_target");
        var npc = store.Create().Value;
        var target = store.Create(definition).Value;
        Assert.True(store.Set(npc, new SocialRelations(default)).IsSuccess);
        var habit = new NpcHabit(
            ContentId.Parse("npc.habit.relation"), NpcObjectiveKind.Wander,
            60, null, 0, 0, RelationTarget: definition,
            RelationKind: RelationKind.Friend, RelationWeight: 100);

        Assert.Equal(0, NpcRelationBonus.Calculate(store, npc, habit));
        Assert.Equal(0, NpcRelationBonus.Calculate(
            new SocialRelations(default), target, habit, _ => definition));
    }
}
