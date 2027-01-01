using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;

namespace Libert.Economy.Tests;

public sealed class MarketTests
{
    private static readonly ContentId Era = ContentId.Parse("prehistoire.era.base");
    private static readonly ContentId Fruit = ContentId.Parse("prehistoire.item.fruit");
    private static readonly ContentId Stone = ContentId.Parse("prehistoire.item.stone");
    private static readonly ContentId Meat = ContentId.Parse("prehistoire.item.meat");
    private static readonly ContentId Flint = ContentId.Parse("prehistoire.item.flint");

    [Fact]
    public void Ratio_CombinesDemandSeasonAndEventThenClamps()
    {
        var rules = Rules();
        var state = State(20, 10, 10, 10);

        var ratio = BarterPricing.Ratio(rules, state, Fruit, "summer", "drought");

        Assert.True(ratio.IsSuccess, ratio.Error?.Message);
        Assert.Equal(2.4m, ratio.Value);
        Assert.Equal(4m, BarterPricing.Ratio(
            rules, State(100, 10, 10, 10), Fruit, "winter", "boom").Value);
        Assert.Equal(0.25m, BarterPricing.Ratio(
            rules, State(1, 10, 10, 10), Fruit, "summer", "scarce").Value);
    }

    [Fact]
    public void Quote_UsesTheFinalFloorAndRefusesZero()
    {
        var rules = Rules();
        var state = State(10, 10, 10, 10);

        var quote = BarterPricing.Quote(rules, state, Fruit, Meat, 3);
        var zero = BarterPricing.Quote(rules, state, Fruit, Flint, 1);

        Assert.True(quote.IsSuccess, quote.Error?.Message);
        Assert.Equal(1, quote.Value); // floor(3 * 1 / 2)
        Assert.Equal("economy.barter_quantity_zero", zero.Error?.Code);
    }

    [Fact]
    public void UpdateDemand_NetsFlowsAndClampsEveryResource()
    {
        var rules = Rules();
        var state = State(10, 10, 10, 10);

        var updated = Market.UpdateDemand(
            state, rules,
            new Dictionary<ContentId, long> { [Fruit] = 8 },
            new Dictionary<ContentId, long> { [Fruit] = 3, [Meat] = 200 });

        Assert.True(updated.IsSuccess, updated.Error?.Message);
        Assert.Equal(5, updated.Value.Demand[Fruit]);
        Assert.Equal(100, updated.Value.Demand[Meat]);
        Assert.Equal(10, updated.Value.Demand[Stone]);
        Assert.Equal(10, state.Demand[Fruit]);

        var lower = Market.UpdateDemand(
            updated.Value, rules,
            new Dictionary<ContentId, long> { [Fruit] = 1000 },
            new Dictionary<ContentId, long>());
        Assert.Equal(1, lower.Value.Demand[Fruit]);
    }

    [Fact]
    public void Exchange_MovesBothStocksWithoutChangingDemand()
    {
        var store = new EntityStore();
        var giver = store.Create().Value;
        var receiver = store.Create().Value;
        Assert.True(Stocks.Add(store, giver, Fruit, 5).IsSuccess);
        var rules = Rules();
        var market = State(10, 10, 10, 10);
        var before = market.Demand.ToImmutableDictionary();

        var result = MarketTrade.Exchange(
            store, rules, market, giver, receiver, Fruit, Meat, 4);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(2, result.Value.QuantityReceived);
        Assert.Equal(1, Stocks.Quantity(store, giver, Fruit).Value);
        Assert.Equal(2, Stocks.Quantity(store, receiver, Meat).Value);
        Assert.Equal(before.Count, market.Demand.Count);
        Assert.Equal(10, market.Demand[Fruit]);
        Assert.Equal(10, market.Demand[Meat]);
    }

    [Fact]
    public void Exchange_RefusedQuoteAndOverflowLeaveEverythingUntouched()
    {
        var store = new EntityStore();
        var giver = store.Create().Value;
        var receiver = store.Create().Value;
        Assert.True(Stocks.Add(store, giver, Fruit, 2).IsSuccess);
        Assert.True(store.Set(receiver, new Stock(
            [new StockLine(Meat, long.MaxValue)])).IsSuccess);
        var rules = Rules();
        var market = State(10, 10, 10, 10);
        var giverBefore = store.Get<Stock>(giver).Value.Lines.ToArray();
        var receiverBefore = store.Get<Stock>(receiver).Value.Lines.ToArray();
        var version = store.StateVersion;

        var zero = MarketTrade.Exchange(
            store, rules, market, giver, receiver, Fruit, Flint, 1);
        Assert.Equal("economy.barter_quantity_zero", zero.Error?.Code);

        var overflow = MarketTrade.Exchange(
            store, rules, market, giver, receiver, Fruit, Meat, 2);
        Assert.Equal("economy.quantity_overflow", overflow.Error?.Code);
        Assert.Equal(giverBefore, store.Get<Stock>(giver).Value.Lines.ToArray());
        Assert.Equal(receiverBefore, store.Get<Stock>(receiver).Value.Lines.ToArray());
        Assert.Equal(version, store.StateVersion);
    }

    [Fact]
    public void MarketStateCodec_RoundTripsAndRejectsAmbiguousInput()
    {
        var codec = new MarketStateCodec();
        var state = State(7, 8, 9, 10);
        var back = codec.Read(codec.Write(state));

        Assert.True(back.IsSuccess, back.Error?.Message);
        Assert.Equal(state.Demand[Fruit], back.Value.Demand[Fruit]);
        Assert.Equal("economy.market_state", codec.Key.Value);
        Assert.True(codec.Read("{\"demand\":[{\"resource\":\"" + Fruit
            + "\",\"quantity\":1},{\"resource\":\"" + Fruit
            + "\",\"quantity\":2}]}").IsFailure);
        Assert.True(codec.Read("{\"demand\":[],\"extra\":1}").IsFailure);
        Assert.True(codec.Read("{\"demand\":[{\"resource\":\"" + Fruit
            + "\",\"quantity\":-1}]}").IsFailure);
    }

    [Fact]
    public void StateService_PersistsCompleteFlowsAndRefusesPartialRestore()
    {
        var store = new EntityStore();
        var rules = Rules();
        var entity = MarketStateService.Create(store, rules).Value;
        var initial = MarketStateService.Read(store, entity, rules).Value;
        var version = store.StateVersion;

        var partial = MarketStateService.UpdateFlows(store, entity, rules,
            new MarketFlow(new Dictionary<ContentId, long>(),
                new Dictionary<ContentId, long>(), IsComplete: false));
        Assert.Equal("economy.market_flow_incomplete", partial.Error?.Code);
        Assert.Equal(version, store.StateVersion);
        Assert.Equal(initial.Demand[Fruit],
            MarketStateService.Read(store, entity, rules).Value.Demand[Fruit]);

        var updated = MarketStateService.UpdateFlows(store, entity, rules,
            new MarketFlow(
                new Dictionary<ContentId, long> { [Fruit] = 4 },
                new Dictionary<ContentId, long> { [Fruit] = 1 }, IsComplete: true));
        Assert.True(updated.IsSuccess, updated.Error?.Message);
        Assert.Equal(7, updated.Value.Demand[Fruit]);
        Assert.Equal(7, MarketStateService.Read(store, entity, rules).Value.Demand[Fruit]);
    }

    [Fact]
    public void MarketStateCodec_RoundTripsStockReferenceAndReadsLegacyShape()
    {
        var codec = new MarketStateCodec();
        var state = State(7, 8, 9, 10) with
        {
            StockReference = new Dictionary<ContentId, long>
            {
                [Fruit] = 12, [Stone] = 0, [Meat] = 3, [Flint] = 4,
            }.ToImmutableDictionary(),
        };

        var back = codec.Read(codec.Write(state));
        Assert.True(back.IsSuccess, back.Error?.Message);
        Assert.NotNull(back.Value.StockReference);
        Assert.Equal(12, back.Value.StockReference![Fruit]);
        Assert.Equal(0, back.Value.StockReference[Stone]);

        var legacy = codec.Read(codec.Write(State(7, 8, 9, 10)));
        Assert.True(legacy.IsSuccess, legacy.Error?.Message);
        Assert.Null(legacy.Value.StockReference);
    }

    [Fact]
    public void CreateLegacy_CapturesStockReferenceWithoutChangingStocks()
    {
        var store = new EntityStore();
        var first = store.Create().Value;
        var second = store.Create().Value;
        Assert.True(Stocks.Add(store, first, Fruit, 2).IsSuccess);
        Assert.True(Stocks.Add(store, second, Fruit, 3).IsSuccess);
        Assert.True(Stocks.Add(store, first, Meat, 1).IsSuccess);
        var firstBefore = store.Get<Stock>(first).Value.Lines.ToArray();
        var secondBefore = store.Get<Stock>(second).Value.Lines.ToArray();

        var created = MarketStateService.CreateLegacy(store, Rules());

        Assert.True(created.IsSuccess, created.Error?.Message);
        var state = MarketStateService.Read(store, created.Value, Rules()).Value;
        Assert.Equal(10, state.Demand[Fruit]);
        Assert.NotNull(state.StockReference);
        Assert.Equal(5, state.StockReference![Fruit]);
        Assert.Equal(1, state.StockReference[Meat]);
        Assert.Equal(0, state.StockReference[Stone]);
        Assert.Equal(0, state.StockReference[Flint]);
        Assert.Equal(firstBefore, store.Get<Stock>(first).Value.Lines.ToArray());
        Assert.Equal(secondBefore, store.Get<Stock>(second).Value.Lines.ToArray());
    }

    [Fact]
    public void CreateLegacy_RefusesStockTotalOverflowWithoutCreation()
    {
        var store = new EntityStore();
        var first = store.Create().Value;
        var second = store.Create().Value;
        Assert.True(store.Set(first, new Stock([new StockLine(Fruit, long.MaxValue)])).IsSuccess);
        Assert.True(store.Set(second, new Stock([new StockLine(Fruit, 1)])).IsSuccess);
        var version = store.StateVersion;

        var created = MarketStateService.CreateLegacy(store, Rules());

        Assert.True(created.IsFailure);
        Assert.Equal("economy.quantity_overflow", created.Error?.Code);
        Assert.Equal(version, store.StateVersion);
        Assert.Equal(2, store.Count);
        Assert.Empty(store.With<MarketState>());
    }

    [Fact]
    public void MarketState_RefusesAnotherEra()
    {
        var rules = Rules();
        var otherRules = rules with { Era = ContentId.Parse("neolithique.era.base") };
        var state = State(10, 10, 10, 10);

        var result = BarterPricing.Ratio(otherRules, state, Fruit);

        Assert.Equal("economy.market_state_invalid", result.Error?.Code);
    }

    private static MarketRuleSet Rules()
    {
        var resources = ImmutableDictionary.CreateBuilder<ContentId, MarketResourceRule>();
        resources.Add(Fruit, new MarketResourceRule(1m,
            ImmutableDictionary<string, decimal>.Empty
                .Add("spring", 1m).Add("summer", 0.8m)
                .Add("autumn", 1.1m).Add("winter", 1.3m),
            ImmutableDictionary<string, decimal>.Empty
                .Add("drought", 1.5m).Add("scarce", 0.1m).Add("boom", 4m)));
        resources.Add(Stone, Rule(1m));
        resources.Add(Meat, new MarketResourceRule(2m,
            ImmutableDictionary<string, decimal>.Empty
                .Add("spring", 1m).Add("summer", 1.1m)
                .Add("autumn", 0.9m).Add("winter", 1.2m),
            ImmutableDictionary<string, decimal>.Empty));
        resources.Add(Flint, Rule(3m));
        return new MarketRuleSet(Era, Fruit, resources.ToImmutable(),
            10, 1, 100, 0.5m, 2m, 0.25m, 4m);
    }

    private static MarketResourceRule Rule(decimal ratio)
        => new(ratio, ImmutableDictionary<string, decimal>.Empty,
            ImmutableDictionary<string, decimal>.Empty);

    private static MarketState State(long fruit, long stone, long meat, long flint)
        => new(Era, new Dictionary<ContentId, long>
        {
            [Fruit] = fruit, [Stone] = stone, [Meat] = meat, [Flint] = flint,
        }.ToImmutableDictionary());
}
