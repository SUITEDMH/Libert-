using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;

namespace Libert.Economy.Tests;

public sealed class InheritanceHardeningTests
{
    private static readonly ContentId Fruit =
        ContentId.Parse("prehistoire.item.fruit");
    private static readonly SimulationInstant BornAt = new(0);

    [Fact]
    public void Settlement_DefaultHistory_IsRefusedWithoutMutation()
    {
        var (store, _, owner, _, _) = FamilyCharacters();
        Assert.True(Stocks.Add(store, owner, Fruit, 3).IsSuccess);
        Die(store, owner);
        Assert.True(store.Set(owner, new LifeHistory(default)).IsSuccess);
        var before = store.Get<Stock>(owner).Value.Lines.ToArray();
        var version = store.StateVersion;

        var result = Inheritance.SettleOnDeath(store, owner, new SimulationInstant(10));

        Assert.True(result.IsFailure);
        Assert.Equal("character.history_invalid", result.Error?.Code);
        Assert.Equal(before, store.Get<Stock>(owner).Value.Lines.ToArray());
        Assert.Equal(version, store.StateVersion);
        Assert.Equal("entity.component_missing",
            store.Get<InheritanceSettlement>(owner).Error?.Code);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public void Settlement_InvalidVitals_AreRefusedWithoutMutation(int health)
    {
        var (store, family, owner, recipient, _) = FamilyCharacters();
        Assert.True(InheritancePlans.SetEqual(store, owner, [recipient], BornAt)
            .IsSuccess);
        Assert.True(Stocks.Add(store, owner, Fruit, 5).IsSuccess);
        Die(store, owner);
        Assert.True(store.Set(recipient, new VitalAttributes(health)).IsSuccess);
        var ownerBefore = store.Get<Stock>(owner).Value.Lines.ToArray();
        var version = store.StateVersion;

        var result = Inheritance.SettleOnDeath(store, owner, new SimulationInstant(10));

        Assert.True(result.IsFailure);
        Assert.Equal("character.vitals_invalid", result.Error?.Code);
        Assert.Equal(ownerBefore, store.Get<Stock>(owner).Value.Lines.ToArray());
        Assert.Equal(0, Stocks.Quantity(store, recipient, Fruit).Value);
        Assert.Equal(0, Stocks.Quantity(store, owner, family, Fruit).Value);
        Assert.Equal(version, store.StateVersion);
        Assert.Equal("entity.component_missing",
            store.Get<InheritanceSettlement>(owner).Error?.Code);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public void Plan_InvalidVitals_AreRefusedWithoutReplacement(int health)
    {
        var store = new EntityStore();
        var owner = CharacterFactory.Create(store, "Owner", BornAt).Value;
        var recipient = CharacterFactory.Create(store, "Recipient", BornAt).Value;
        Assert.True(store.Set(recipient, new VitalAttributes(health)).IsSuccess);
        var version = store.StateVersion;

        var result = InheritancePlans.SetEqual(store, owner, [recipient], BornAt);

        Assert.True(result.IsFailure);
        Assert.Equal("character.vitals_invalid", result.Error?.Code);
        Assert.Null(InheritancePlans.Get(store, owner).Value);
        Assert.Equal(version, store.StateVersion);
    }

    private static (EntityStore Store, EntityId Family, EntityId Owner,
        EntityId Recipient, EntityId Second) FamilyCharacters()
    {
        var store = new EntityStore();
        var owner = CharacterFactory.Create(store, "Owner", BornAt).Value;
        var recipient = CharacterFactory.Create(store, "Recipient", BornAt).Value;
        var second = CharacterFactory.Create(store, "Second", BornAt).Value;
        var family = Families.Create(store, "Dawn").Value;
        Assert.True(Families.Join(store, owner, family, FamilyRole.Head).IsSuccess);
        Assert.True(Families.Join(store, recipient, family).IsSuccess);
        Assert.True(Families.Join(store, second, family).IsSuccess);
        return (store, family, owner, recipient, second);
    }

    private static void Die(EntityStore store, EntityId character)
    {
        Assert.True(History.Add(store, character, new SimulationInstant(10),
            CharacterLife.DeathKind).IsSuccess);
        Assert.True(store.Set(character, new VitalAttributes(0)).IsSuccess);
    }
}
