using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;

namespace Libert.Economy.Tests;

public sealed class PatrimonyAdversarialTests
{
    private static readonly ContentId Fruit =
        ContentId.Parse("prehistoire.item.fruit");
    private static readonly SimulationInstant BornAt = new(0);

    [Fact]
    public void MixedPlan_IncludesTheFamilyAndConservesTheRemainderInPlanOrder()
    {
        var store = new EntityStore();
        var owner = CharacterFactory.Create(store, "Owner", BornAt).Value;
        var first = CharacterFactory.Create(store, "First", BornAt).Value;
        var second = CharacterFactory.Create(store, "Second", BornAt).Value;
        var family = Families.Create(store, "Dawn").Value;
        Assert.True(Families.Join(store, owner, family, FamilyRole.Head).IsSuccess);
        Assert.True(Families.Join(store, first, family).IsSuccess);
        Assert.True(Families.Join(store, second, family).IsSuccess);
        Assert.True(InheritancePlans.SetWeighted(store, owner,
            [new InheritanceBeneficiary(family, 1),
             new InheritanceBeneficiary(first, 1),
             new InheritanceBeneficiary(second, 2)], BornAt).IsSuccess);
        Assert.True(Stocks.Add(store, owner, Fruit, 10).IsSuccess);
        Die(store, owner);

        var settled = Inheritance.SettleOnDeath(store, owner,
            new SimulationInstant(10));

        Assert.True(settled.IsSuccess, settled.Error?.Message);
        Assert.Equal(3, RawQuantity(store, family, Fruit));
        Assert.Equal(2, RawQuantity(store, first, Fruit));
        Assert.Equal(5, RawQuantity(store, second, Fruit));
        Assert.Equal(10, RawQuantity(store, family, Fruit)
            + RawQuantity(store, first, Fruit)
            + RawQuantity(store, second, Fruit));
        Assert.Equal(0, RawQuantity(store, owner, Fruit));
    }

    [Fact]
    public void MixedPlan_RemainderTieFollowsTheTestamentOrder()
    {
        var store = new EntityStore();
        var owner = CharacterFactory.Create(store, "Owner", BornAt).Value;
        var person = CharacterFactory.Create(store, "Person", BornAt).Value;
        var family = Families.Create(store, "Dawn").Value;
        Assert.True(Families.Join(store, owner, family, FamilyRole.Head).IsSuccess);
        Assert.True(Families.Join(store, person, family).IsSuccess);
        Assert.True(InheritancePlans.SetWeighted(store, owner,
            [new InheritanceBeneficiary(person, 1),
             new InheritanceBeneficiary(family, 1)], BornAt).IsSuccess);
        Assert.True(Stocks.Add(store, owner, Fruit, 3).IsSuccess);
        Die(store, owner);

        var settled = Inheritance.SettleOnDeath(store, owner,
            new SimulationInstant(10));

        Assert.True(settled.IsSuccess, settled.Error?.Message);
        Assert.Equal(2, RawQuantity(store, person, Fruit));
        Assert.Equal(1, RawQuantity(store, family, Fruit));
    }

    [Fact]
    public void FamilyStock_CannotBeAddedWithoutAnAuthorizedActor()
    {
        var store = new EntityStore();
        var family = Families.Create(store, "Dawn").Value;

        var refused = Stocks.Add(store, family, Fruit, 1);

        Assert.Equal("family.patrimony_write_denied", refused.Error?.Code);
        Assert.Equal("entity.component_missing",
            store.Get<Stock>(family).Error?.Code);
    }

    [Fact]
    public void FamilyStock_CannotBeReadWithoutAnAuthorizedViewer()
    {
        var store = new EntityStore();
        var family = Families.Create(store, "Dawn").Value;
        Assert.True(store.Set(family, new Stock(
            [new StockLine(Fruit, 2)])).IsSuccess);

        var refused = Stocks.Quantity(store, family, Fruit);

        Assert.Equal("family.patrimony_read_denied", refused.Error?.Code);
    }

    [Fact]
    public void FamilyTransfer_CannotBypassHeadAuthorization()
    {
        var store = new EntityStore();
        var family = Families.Create(store, "Dawn").Value;
        var recipient = CharacterFactory.Create(store, "Recipient", BornAt).Value;
        Assert.True(store.Set(family, new Stock(
            [new StockLine(Fruit, 2)])).IsSuccess);
        var version = store.StateVersion;

        var refused = Trades.Give(store, family, recipient, Fruit, 1);

        Assert.Equal("family.patrimony_write_denied", refused.Error?.Code);
        Assert.Equal(2, RawQuantity(store, family, Fruit));
        Assert.Equal(0, RawQuantity(store, recipient, Fruit));
        Assert.Equal(version, store.StateVersion);
    }

    [Fact]
    public void FamilyAccess_AllowsEveryMemberToReadButOnlyHeadToMutate()
    {
        var store = new EntityStore();
        var head = CharacterFactory.Create(store, "Head", BornAt).Value;
        var member = CharacterFactory.Create(store, "Member", BornAt).Value;
        var guardian = CharacterFactory.Create(store, "Guardian", BornAt).Value;
        var outsider = CharacterFactory.Create(store, "Outsider", BornAt).Value;
        var family = Families.Create(store, "Dawn").Value;
        Assert.True(Families.Join(store, head, family, FamilyRole.Head).IsSuccess);
        Assert.True(Families.Join(store, member, family).IsSuccess);
        Assert.True(Families.Join(store, guardian, family, FamilyRole.Guardian).IsSuccess);
        Assert.True(FamilyPatrimony.Add(store, head, family, Fruit, 5).IsSuccess);

        Assert.Equal(5, Stocks.Quantity(store, member, family, Fruit).Value);
        var read = FamilyPatrimony.Read(store, guardian, family);
        Assert.True(read.IsSuccess, read.Error?.Message);
        Assert.Equal(5, read.Value.Lines.Single(line => line.Resource == Fruit).Quantity);
        Assert.Equal("family.patrimony_read_denied",
            Stocks.Quantity(store, outsider, family, Fruit).Error?.Code);
        Assert.Equal("family.patrimony_read_denied",
            FamilyPatrimony.Read(store, outsider, family).Error?.Code);

        var version = store.StateVersion;
        Assert.Equal("family.patrimony_write_denied",
            FamilyPatrimony.Add(store, member, family, Fruit, 1).Error?.Code);
        Assert.Equal("family.patrimony_write_denied",
            FamilyPatrimony.Remove(store, guardian, family, Fruit, 1).Error?.Code);
        Assert.Equal(version, store.StateVersion);
        Assert.True(FamilyPatrimony.Remove(store, head, family, Fruit, 2).IsSuccess);
        Assert.Equal(3, FamilyPatrimony.Quantity(store, member, family, Fruit).Value);
    }

    [Fact]
    public void FamilyTransfer_RequiresHeadAndPreservesUnitsOnRefusal()
    {
        var store = new EntityStore();
        var head = CharacterFactory.Create(store, "Head", BornAt).Value;
        var member = CharacterFactory.Create(store, "Member", BornAt).Value;
        var recipient = CharacterFactory.Create(store, "Recipient", BornAt).Value;
        var family = Families.Create(store, "Dawn").Value;
        Assert.True(Families.Join(store, head, family, FamilyRole.Head).IsSuccess);
        Assert.True(Families.Join(store, member, family).IsSuccess);
        Assert.True(Stocks.Add(store, head, family, Fruit, 4).IsSuccess);
        var version = store.StateVersion;

        var refused = Trades.Give(store, member, family, recipient, Fruit, 1);

        Assert.Equal("family.patrimony_write_denied", refused.Error?.Code);
        Assert.Equal(4, RawQuantity(store, family, Fruit));
        Assert.Equal(0, RawQuantity(store, recipient, Fruit));
        Assert.Equal(version, store.StateVersion);
        Assert.True(FamilyPatrimony.Transfer(
            store, head, family, recipient, Fruit, 3).IsSuccess);
        Assert.Equal(1, RawQuantity(store, family, Fruit));
        Assert.Equal(3, RawQuantity(store, recipient, Fruit));
    }

    [Fact]
    public void EqualPlan_CanIncludeTheFamilyAndDistributeTheRemainder()
    {
        var store = new EntityStore();
        var owner = CharacterFactory.Create(store, "Owner", BornAt).Value;
        var first = CharacterFactory.Create(store, "First", BornAt).Value;
        var second = CharacterFactory.Create(store, "Second", BornAt).Value;
        var family = Families.Create(store, "Dawn").Value;
        Assert.True(Families.Join(store, owner, family, FamilyRole.Head).IsSuccess);
        Assert.True(InheritancePlans.SetEqual(store, owner,
            [family, first, second], BornAt).IsSuccess);
        Assert.True(Stocks.Add(store, owner, Fruit, 8).IsSuccess);
        Die(store, owner);

        var settled = Inheritance.SettleOnDeath(store, owner,
            new SimulationInstant(10));

        Assert.True(settled.IsSuccess, settled.Error?.Message);
        Assert.Equal(3, RawQuantity(store, family, Fruit));
        Assert.Equal(3, RawQuantity(store, first, Fruit));
        Assert.Equal(2, RawQuantity(store, second, Fruit));
    }

    [Fact]
    public void MixedPlan_KeepsFamilyEligibleWhenAllPeopleAreDead()
    {
        var store = new EntityStore();
        var owner = CharacterFactory.Create(store, "Owner", BornAt).Value;
        var first = CharacterFactory.Create(store, "First", BornAt).Value;
        var second = CharacterFactory.Create(store, "Second", BornAt).Value;
        var family = Families.Create(store, "Dawn").Value;
        Assert.True(Families.Join(store, owner, family, FamilyRole.Head).IsSuccess);
        Assert.True(InheritancePlans.SetWeighted(store, owner,
            [new InheritanceBeneficiary(family, 1),
             new InheritanceBeneficiary(first, 2),
             new InheritanceBeneficiary(second, 3)], BornAt).IsSuccess);
        Assert.True(Stocks.Add(store, owner, Fruit, 7).IsSuccess);
        Die(store, first);
        Die(store, second);
        Die(store, owner);

        var settled = Inheritance.SettleOnDeath(store, owner,
            new SimulationInstant(10));

        Assert.True(settled.IsSuccess, settled.Error?.Message);
        Assert.Equal(7, RawQuantity(store, family, Fruit));
        Assert.Equal(0, RawQuantity(store, first, Fruit));
        Assert.Equal(0, RawQuantity(store, second, Fruit));
    }

    private static long RawQuantity(
        EntityStore store, EntityId holder, ContentId resource)
    {
        var stock = store.Get<Stock>(holder);
        if (stock.IsFailure && stock.Error?.Code == "entity.component_missing")
            return 0;
        Assert.True(stock.IsSuccess, stock.Error?.Message);
        return stock.Value.Lines
            .Where(line => line.Resource == resource)
            .Sum(line => line.Quantity);
    }

    private static void Die(EntityStore store, EntityId character)
    {
        Assert.True(History.Add(store, character, new SimulationInstant(10),
            CharacterLife.DeathKind).IsSuccess);
        Assert.True(store.Set(character, new VitalAttributes(0)).IsSuccess);
    }
}
