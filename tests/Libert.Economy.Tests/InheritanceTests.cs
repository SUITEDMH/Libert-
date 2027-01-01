using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;

namespace Libert.Economy.Tests;

public sealed class InheritanceTests
{
    private static readonly ContentId Fruit =
        ContentId.Parse("prehistoire.item.fruit");
    private static readonly ContentId Meat =
        ContentId.Parse("prehistoire.item.meat");
    private static readonly SimulationInstant BornAt = new(0);

    [Fact]
    public void DefaultWithoutPlan_TransfersEverythingToTheFamilyPatrimonyOnce()
    {
        var (store, family, owner, _, _) = FamilyCharacters();
        Assert.True(Stocks.Add(store, owner, family, Fruit, 4).IsSuccess);
        Assert.True(Stocks.Add(store, owner, Fruit, 5).IsSuccess);
        Assert.True(Stocks.Add(store, owner, Meat, 2).IsSuccess);
        Die(store, owner, new SimulationInstant(10));

        var settled = Inheritance.SettleOnDeath(store, owner,
            new SimulationInstant(10));

        Assert.True(settled.IsSuccess, settled.Error?.Message);
        Assert.Equal(0, Stocks.Quantity(store, owner, Fruit).Value);
        Assert.Equal(0, Stocks.Quantity(store, owner, Meat).Value);
        Assert.Equal(9, Stocks.Quantity(store, owner, family, Fruit).Value);
        Assert.Equal(2, Stocks.Quantity(store, owner, family, Meat).Value);
        Assert.Equal(new SimulationInstant(10),
            store.Get<InheritanceSettlement>(owner).Value.SettledAt);
        var version = store.StateVersion;
        Assert.True(Inheritance.SettleOnDeath(store, owner,
            new SimulationInstant(11)).IsSuccess);
        Assert.Equal(version, store.StateVersion);
        Assert.Equal(9, Stocks.Quantity(store, owner, family, Fruit).Value);
    }

    [Fact]
    public void EqualPlan_SharesEachResourceAndDistributesTheRemainder()
    {
        var (store, family, owner, first, second) = FamilyCharacters();
        var third = CharacterFactory.Create(store, "Third", BornAt).Value;
        Assert.True(InheritancePlans.SetEqual(store, owner,
            [first, second, third], BornAt).IsSuccess);
        Assert.True(Stocks.Add(store, owner, Fruit, 10).IsSuccess);
        Assert.True(Stocks.Add(store, owner, Meat, 2).IsSuccess);
        Die(store, owner, new SimulationInstant(10));

        var settled = Inheritance.SettleOnDeath(store, owner,
            new SimulationInstant(10));

        Assert.True(settled.IsSuccess, settled.Error?.Message);
        Assert.Equal(new long[] { 4, 3, 3 }, new[]
        {
            Stocks.Quantity(store, first, Fruit).Value,
            Stocks.Quantity(store, second, Fruit).Value,
            Stocks.Quantity(store, third, Fruit).Value,
        });
        Assert.Equal(new long[] { 1, 1, 0 }, new[]
        {
            Stocks.Quantity(store, first, Meat).Value,
            Stocks.Quantity(store, second, Meat).Value,
            Stocks.Quantity(store, third, Meat).Value,
        });
        Assert.Equal(0, Stocks.Quantity(store, owner, family, Fruit).Value);
        Assert.Equal(0, Stocks.Quantity(store, owner, Fruit).Value);
    }

    [Fact]
    public void WeightedPlan_UsesCustomWeightsAndConservesUnits()
    {
        var (store, _, owner, first, second) = FamilyCharacters();
        Assert.True(InheritancePlans.SetWeighted(store, owner,
            [new InheritanceBeneficiary(first, 1),
             new InheritanceBeneficiary(second, 2)], BornAt).IsSuccess);
        Assert.True(Stocks.Add(store, owner, Fruit, 10).IsSuccess);
        Assert.True(Stocks.Add(store, owner, Meat, 1).IsSuccess);
        Die(store, owner, new SimulationInstant(10));

        var settled = Inheritance.SettleOnDeath(store, owner,
            new SimulationInstant(10));

        Assert.True(settled.IsSuccess, settled.Error?.Message);
        Assert.Equal(3, Stocks.Quantity(store, first, Fruit).Value);
        Assert.Equal(7, Stocks.Quantity(store, second, Fruit).Value);
        Assert.Equal(0, Stocks.Quantity(store, first, Meat).Value);
        Assert.Equal(1, Stocks.Quantity(store, second, Meat).Value);
        Assert.Equal(10, Stocks.Quantity(store, first, Fruit).Value
            + Stocks.Quantity(store, second, Fruit).Value);
    }

    [Fact]
    public void Plan_SkipsADeadBeneficiaryAndSharesWithTheSurvivor()
    {
        var (store, family, owner, first, second) = FamilyCharacters();
        Assert.True(InheritancePlans.SetEqual(store, owner,
            [first, second], BornAt).IsSuccess);
        Die(store, first, new SimulationInstant(5));
        Assert.True(Stocks.Add(store, owner, Fruit, 7).IsSuccess);
        Die(store, owner, new SimulationInstant(10));

        var settled = Inheritance.SettleOnDeath(store, owner,
            new SimulationInstant(10));

        Assert.True(settled.IsSuccess, settled.Error?.Message);
        Assert.Equal(0, Stocks.Quantity(store, first, Fruit).Value);
        Assert.Equal(7, Stocks.Quantity(store, second, Fruit).Value);
        Assert.Equal(0, Stocks.Quantity(store, owner, family, Fruit).Value);
    }

    [Fact]
    public void PlanWithoutALivingBeneficiary_FallsBackToTheFamilyPatrimony()
    {
        var (store, family, owner, first, second) = FamilyCharacters();
        Assert.True(InheritancePlans.SetEqual(store, owner,
            [first, second], BornAt).IsSuccess);
        Die(store, first, new SimulationInstant(5));
        Die(store, second, new SimulationInstant(5));
        Assert.True(Stocks.Add(store, owner, Fruit, 7).IsSuccess);
        Die(store, owner, new SimulationInstant(10));

        var settled = Inheritance.SettleOnDeath(store, owner,
            new SimulationInstant(10));

        Assert.True(settled.IsSuccess, settled.Error?.Message);
        Assert.Equal(7, Stocks.Quantity(store, owner, family, Fruit).Value);
        Assert.Equal(0, Stocks.Quantity(store, owner, Fruit).Value);
    }

    [Fact]
    public void DestinationOverflow_RefusesTheWholeSettlementWithoutMutation()
    {
        var (store, _, owner, first, _) = FamilyCharacters();
        Assert.True(InheritancePlans.SetEqual(store, owner, [first], BornAt)
            .IsSuccess);
        Assert.True(Stocks.Add(store, owner, Fruit, 5).IsSuccess);
        Assert.True(store.Set(first, new Stock(
            [new StockLine(Fruit, long.MaxValue)])).IsSuccess);
        Die(store, owner, new SimulationInstant(10));
        var sourceBefore = store.Get<Stock>(owner).Value.Lines.ToArray();
        var destinationBefore = store.Get<Stock>(first).Value.Lines.ToArray();
        var versionBefore = store.StateVersion;

        var refused = Inheritance.SettleOnDeath(store, owner,
            new SimulationInstant(10));

        Assert.Equal("economy.quantity_overflow", refused.Error?.Code);
        Assert.Equal(sourceBefore, store.Get<Stock>(owner).Value.Lines.ToArray());
        Assert.Equal(destinationBefore,
            store.Get<Stock>(first).Value.Lines.ToArray());
        Assert.Equal(versionBefore, store.StateVersion);
        Assert.Equal("entity.component_missing",
            store.Get<InheritanceSettlement>(owner).Error?.Code);
    }

    [Fact]
    public void MalformedSource_RefusesWithoutMutation()
    {
        var (store, _, owner, _, _) = FamilyCharacters();
        Assert.True(store.Set(owner, new Stock(
        [
            new StockLine(Fruit, 2),
            new StockLine(Fruit, 3),
        ])).IsSuccess);
        Die(store, owner, new SimulationInstant(10));
        var before = store.Get<Stock>(owner).Value.Lines.ToArray();
        var versionBefore = store.StateVersion;

        var refused = Inheritance.SettleOnDeath(store, owner,
            new SimulationInstant(10));

        Assert.Equal("economy.stock_invalid", refused.Error?.Code);
        Assert.Equal(before, store.Get<Stock>(owner).Value.Lines.ToArray());
        Assert.Equal(versionBefore, store.StateVersion);
        Assert.Equal("entity.component_missing",
            store.Get<InheritanceSettlement>(owner).Error?.Code);
    }

    [Fact]
    public void NoFamilyAndNoPlan_KeepsTheLegacyNoAutomaticTransferBehavior()
    {
        var store = new EntityStore();
        var owner = CharacterFactory.Create(store, "Standalone", BornAt).Value;
        Assert.True(Stocks.Add(store, owner, Fruit, 3).IsSuccess);
        Die(store, owner, new SimulationInstant(10));

        var settled = Inheritance.SettleOnDeath(store, owner,
            new SimulationInstant(10));

        Assert.True(settled.IsSuccess, settled.Error?.Message);
        Assert.Equal(3, Stocks.Quantity(store, owner, Fruit).Value);
        Assert.Equal("entity.component_missing",
            store.Get<InheritanceSettlement>(owner).Error?.Code);
    }

    [Fact]
    public void SettlementCodec_RoundTripsAndRefusesANegativeDate()
    {
        var codec = new InheritanceSettlementCodec();
        var value = new InheritanceSettlement(new SimulationInstant(123));

        var read = codec.Read(codec.Write(value));

        Assert.True(read.IsSuccess, read.Error?.Message);
        Assert.Equal(value, read.Value);
        Assert.Equal("economy.inheritance_settlement_invalid",
            codec.Read("{\"settledAt\":-1}").Error?.Code);
        Assert.Throws<InvalidOperationException>(() => codec.Write(
            new InheritanceSettlement(new SimulationInstant(-1))));
    }

    private static (EntityStore Store, EntityId Family, EntityId Owner,
        EntityId First, EntityId Second) FamilyCharacters()
    {
        var store = new EntityStore();
        var owner = CharacterFactory.Create(store, "Owner", BornAt).Value;
        var first = CharacterFactory.Create(store, "First", BornAt).Value;
        var second = CharacterFactory.Create(store, "Second", BornAt).Value;
        var family = Families.Create(store, "Dawn").Value;
        Assert.True(Families.Join(store, owner, family, FamilyRole.Head).IsSuccess);
        Assert.True(Families.Join(store, first, family).IsSuccess);
        Assert.True(Families.Join(store, second, family).IsSuccess);
        return (store, family, owner, first, second);
    }

    private static void Die(EntityStore store, EntityId character,
        SimulationInstant at)
    {
        Assert.True(History.Add(store, character, at,
            CharacterLife.DeathKind).IsSuccess);
        Assert.True(store.Set(character, new VitalAttributes(0)).IsSuccess);
    }
}
