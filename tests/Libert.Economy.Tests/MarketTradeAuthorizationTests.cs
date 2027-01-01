using System.Collections.Immutable;
using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Economy.Tests;

public sealed class MarketTradeAuthorizationTests
{
    private static readonly ContentId Era = ContentId.Parse("prehistoire.era.base");
    private static readonly ContentId Fruit = ContentId.Parse("prehistoire.item.fruit");
    private static readonly ContentId Meat = ContentId.Parse("prehistoire.item.meat");
    private static readonly ContentId Flint = ContentId.Parse("prehistoire.item.flint");

    [Fact]
    public void FamilyGiver_RequiresHeadAndRefusalsDoNotMutate()
    {
        var (store, family, head, member, partner) = FamilyFixture();
        Assert.True(store.Set(family, new Stock([new StockLine(Fruit, 4)])).IsSuccess);
        Assert.True(store.Set(partner, new Stock([new StockLine(Meat, 4)])).IsSuccess);
        var version = store.StateVersion;
        var familyBefore = Lines(store, family);
        var partnerBefore = Lines(store, partner);

        var memberRefused = Exchange(store, family, partner, member, 2);
        Assert.Equal("family.patrimony_write_denied", memberRefused.Error?.Code);
        Assert.Equal(version, store.StateVersion);
        Assert.Equal(familyBefore, Lines(store, family));
        Assert.Equal(partnerBefore, Lines(store, partner));

        var noActorRefused = Exchange(store, family, partner, null, 2);
        Assert.Equal("family.patrimony_write_denied", noActorRefused.Error?.Code);
        Assert.Equal(version, store.StateVersion);
        Assert.Equal(familyBefore, Lines(store, family));
        Assert.Equal(partnerBefore, Lines(store, partner));

        var accepted = Exchange(store, family, partner, head, 2);
        Assert.True(accepted.IsSuccess, accepted.Error?.Message);
        Assert.Equal(2, RawQuantity(store, family, Fruit));
        Assert.Equal(5, RawQuantity(store, partner, Meat));
    }

    [Fact]
    public void FamilyReceiver_RequiresHeadOnTheDestinationToo()
    {
        var (store, family, head, member, partner) = FamilyFixture();
        Assert.True(store.Set(partner, new Stock([new StockLine(Fruit, 4)])).IsSuccess);
        Assert.True(store.Set(family, new Stock([new StockLine(Meat, 4)])).IsSuccess);
        var version = store.StateVersion;
        var familyBefore = Lines(store, family);
        var partnerBefore = Lines(store, partner);

        var refused = Exchange(store, partner, family, member, 2);
        Assert.Equal("family.patrimony_write_denied", refused.Error?.Code);
        Assert.Equal(version, store.StateVersion);
        Assert.Equal(familyBefore, Lines(store, family));
        Assert.Equal(partnerBefore, Lines(store, partner));

        var accepted = Exchange(store, partner, family, head, 2);
        Assert.True(accepted.IsSuccess, accepted.Error?.Message);
        Assert.Equal(2, RawQuantity(store, partner, Fruit));
        Assert.Equal(5, RawQuantity(store, family, Meat));
    }

    [Fact]
    public void ExpectedRefusals_PreserveBothStocksAndStoreVersion()
    {
        var store = new EntityStore();
        var giver = store.Create().Value;
        var receiver = store.Create().Value;
        Assert.True(store.Set(giver, new Stock([new StockLine(Fruit, 2)])).IsSuccess);
        Assert.True(store.Set(receiver, new Stock(
            [new StockLine(Meat, long.MaxValue)])).IsSuccess);
        var version = store.StateVersion;
        var giverBefore = Lines(store, giver);
        var receiverBefore = Lines(store, receiver);

        var insufficient = Exchange(store, giver, receiver, null, 3);
        Assert.Equal("economy.insufficient_stock", insufficient.Error?.Code);
        Assert.Equal(version, store.StateVersion);
        Assert.Equal(giverBefore, Lines(store, giver));
        Assert.Equal(receiverBefore, Lines(store, receiver));

        var zero = Exchange(store, giver, receiver, null, 1, received: Flint);
        Assert.Equal("economy.barter_quantity_zero", zero.Error?.Code);
        Assert.Equal(version, store.StateVersion);
        Assert.Equal(giverBefore, Lines(store, giver));
        Assert.Equal(receiverBefore, Lines(store, receiver));

        var overflow = Exchange(store, giver, receiver, null, 2);
        Assert.Equal("economy.quantity_overflow", overflow.Error?.Code);
        Assert.Equal(version, store.StateVersion);
        Assert.Equal(giverBefore, Lines(store, giver));
        Assert.Equal(receiverBefore, Lines(store, receiver));
    }

    [Fact]
    public void MissingDestinationStock_IsCreatedOnlyByAnAcceptedExchange()
    {
        var store = new EntityStore();
        var giver = store.Create().Value;
        var receiver = store.Create().Value;
        Assert.True(store.Set(giver, new Stock([new StockLine(Fruit, 2)])).IsSuccess);
        var version = store.StateVersion;

        var refused = Exchange(store, giver, receiver, null, 3);
        Assert.Equal("economy.insufficient_stock", refused.Error?.Code);
        Assert.Equal(version, store.StateVersion);
        Assert.Equal("entity.component_missing", store.Get<Stock>(receiver).Error?.Code);

        var accepted = Exchange(store, giver, receiver, null, 2);
        Assert.True(accepted.IsSuccess, accepted.Error?.Message);
        Assert.Equal(1, RawQuantity(store, receiver, Meat));
        Assert.Equal(0, RawQuantity(store, giver, Fruit));
    }

    private static Result<BarterReceipt> Exchange(
        EntityStore store,
        EntityId giver,
        EntityId receiver,
        EntityId? actor,
        long quantity,
        ContentId? received = null)
        => MarketTrade.Exchange(
            store, Rules(), State(), giver, receiver,
            Fruit, received ?? Meat, quantity, actor: actor);

    private static (EntityStore Store, EntityId Family, EntityId Head,
        EntityId Member, EntityId Partner) FamilyFixture()
    {
        var store = new EntityStore();
        var head = CharacterFactory.Create(store, "Head", new SimulationInstant(0)).Value;
        var member = CharacterFactory.Create(store, "Member", new SimulationInstant(0)).Value;
        var partner = CharacterFactory.Create(store, "Partner", new SimulationInstant(0)).Value;
        var family = Families.Create(store, "Dawn").Value;
        Assert.True(Families.Join(store, head, family, FamilyRole.Head).IsSuccess);
        Assert.True(Families.Join(store, member, family).IsSuccess);
        return (store, family, head, member, partner);
    }

    private static StockLine[] Lines(EntityStore store, EntityId id)
    {
        var stock = store.Get<Stock>(id);
        Assert.True(stock.IsSuccess, stock.Error?.Message);
        return stock.Value.Lines.ToArray();
    }

    private static long RawQuantity(EntityStore store, EntityId id, ContentId resource)
    {
        var stock = store.Get<Stock>(id);
        if (stock.IsFailure && stock.Error?.Code == "entity.component_missing")
            return 0;
        Assert.True(stock.IsSuccess, stock.Error?.Message);
        return stock.Value.Lines.Where(line => line.Resource == resource)
            .Sum(line => line.Quantity);
    }

    private static MarketState State()
        => new(Era, new Dictionary<ContentId, long>
        {
            [Fruit] = 10, [Meat] = 10, [Flint] = 10,
        }.ToImmutableDictionary());

    private static MarketRuleSet Rules()
    {
        var resources = ImmutableDictionary.CreateBuilder<ContentId, MarketResourceRule>();
        resources.Add(Fruit, Rule(1m));
        resources.Add(Meat, Rule(2m));
        resources.Add(Flint, Rule(3m));
        return new MarketRuleSet(Era, Fruit, resources.ToImmutable(),
            10, 1, 100, 0.5m, 2m, 0.25m, 4m);
    }

    private static MarketResourceRule Rule(decimal ratio)
        => new(ratio, ImmutableDictionary<string, decimal>.Empty,
            ImmutableDictionary<string, decimal>.Empty);
}
