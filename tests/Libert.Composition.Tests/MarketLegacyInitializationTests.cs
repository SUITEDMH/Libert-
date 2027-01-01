using Libert.Characters;
using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Economy;
using Libert.Simulation.Entities;

namespace Libert.Composition.Tests;

public sealed class MarketLegacyInitializationTests
{
    private static readonly ContentId Prehistory = ContentId.Parse("prehistoire.era.base");
    private static readonly ContentId Fruit = ContentId.Parse("prehistoire.item.fruit");
    private static readonly ContentId Stone = ContentId.Parse("prehistoire.item.stone");
    private static readonly ContentId Meat = ContentId.Parse("prehistoire.item.meat");
    private static readonly ContentId Flint = ContentId.Parse("prehistoire.item.flint");

    [Fact]
    public void InitializeLegacy_CreatesPersistentReferenceWithoutChangingStocks()
    {
        var catalog = ShippedCatalog();
        var rules = ShippedRules(catalog);
        var store = new EntityStore();
        var person = store.Create().Value;
        var family = Families.Create(store, "Dawn").Value;
        var stoneHolder = store.Create().Value;
        Assert.True(Stocks.Add(store, person, Fruit, 4).IsSuccess);
        Assert.True(store.Set(family, new Stock(
            [new StockLine(Fruit, 3), new StockLine(Meat, 2)])).IsSuccess);
        Assert.True(Stocks.Add(store, stoneHolder, Stone, 5).IsSuccess);
        var personBefore = store.Get<Stock>(person).Value.Lines.ToArray();
        var familyBefore = store.Get<Stock>(family).Value.Lines.ToArray();
        var stoneBefore = store.Get<Stock>(stoneHolder).Value.Lines.ToArray();
        var beforeVersion = store.StateVersion;

        // Ordinary resume remains a refusal, even when the explicit operation
        // would be able to initialize the same world.
        var refused = MarketContentFactory.Materialize(
            store, catalog, Prehistory, allowCreate: false);
        Assert.True(refused.IsFailure);
        Assert.Equal("economy.market_state_missing", refused.Error?.Code);
        Assert.Equal(beforeVersion, store.StateVersion);
        Assert.Equal(3, store.Count);

        var initialized = MarketContentFactory.InitializeLegacy(store, catalog, Prehistory, isComplete: true);

        Assert.True(initialized.IsSuccess, initialized.Error?.Message);
        Assert.NotNull(initialized.Value.Entity);
        Assert.Equal(4, store.Count);
        var state = initialized.Value.State!;
        Assert.Equal(rules.DemandBase, state.Demand[Fruit]);
        Assert.Equal(rules.DemandBase, state.Demand[Stone]);
        Assert.Equal(rules.DemandBase, state.Demand[Meat]);
        Assert.Equal(rules.DemandBase, state.Demand[Flint]);
        Assert.NotNull(state.StockReference);
        Assert.Equal(7, state.StockReference![Fruit]); // personal + family patrimony
        Assert.Equal(2, state.StockReference[Meat]);
        Assert.Equal(5, state.StockReference[Stone]);
        Assert.Equal(0, state.StockReference[Flint]);
        Assert.Equal(personBefore, store.Get<Stock>(person).Value.Lines.ToArray());
        Assert.Equal(familyBefore, store.Get<Stock>(family).Value.Lines.ToArray());
        Assert.Equal(stoneBefore, store.Get<Stock>(stoneHolder).Value.Lines.ToArray());

        var json = new EntityStoreSystem(store, SessionCodecs.Build()).CaptureState();
        Assert.NotNull(json);
        var restoredStore = new EntityStore();
        var restored = new EntityStoreSystem(restoredStore, SessionCodecs.Build())
            .RestoreState(json);
        Assert.True(restored.IsSuccess, restored.Error?.Message);
        var resumed = MarketContentFactory.Materialize(
            restoredStore, catalog, Prehistory, allowCreate: false);
        Assert.True(resumed.IsSuccess, resumed.Error?.Message);
        Assert.Equal(initialized.Value.Entity, resumed.Value.Entity);
        Assert.Equal(7, resumed.Value.State!.StockReference![Fruit]);
        Assert.Equal(4, restoredStore.Count);
    }

    [Fact]
    public void InitializeLegacy_BackfillsAnExistingStateOnlyExplicitly()
    {
        var catalog = ShippedCatalog();
        var rules = ShippedRules(catalog);
        var store = new EntityStore();
        var technical = store.Create().Value;
        var holder = store.Create().Value;
        var oldState = MarketState.ForRules(rules);
        Assert.Null(oldState.StockReference);
        Assert.True(store.Add(technical, oldState).IsSuccess);
        Assert.True(Stocks.Add(store, holder, Fruit, 6).IsSuccess);

        var initialized = MarketContentFactory.InitializeLegacy(store, catalog, Prehistory, isComplete: true);

        Assert.True(initialized.IsSuccess, initialized.Error?.Message);
        Assert.Equal(technical, initialized.Value.Entity);
        Assert.Equal(10, initialized.Value.State!.Demand[Fruit]);
        Assert.Equal(6, initialized.Value.State.StockReference![Fruit]);
        var version = store.StateVersion;
        var again = MarketContentFactory.InitializeLegacy(store, catalog, Prehistory, isComplete: true);
        Assert.True(again.IsSuccess, again.Error?.Message);
        Assert.Equal(version, store.StateVersion); // idempotent once the reference exists
    }

    [Fact]
    public void InitializeLegacy_RefusesAPartialStoreWithoutMutation()
    {
        var catalog = ShippedCatalog();
        var store = new EntityStore();
        var holder = store.Create().Value;
        Assert.True(Stocks.Add(store, holder, Fruit, 4).IsSuccess);
        var version = store.StateVersion;

        var result = MarketContentFactory.InitializeLegacy(
            store, catalog, Prehistory, isComplete: false);

        Assert.True(result.IsFailure);
        Assert.Equal("economy.market_flow_incomplete", result.Error?.Code);
        Assert.Equal(version, store.StateVersion);
        Assert.Equal(1, store.Count);
        Assert.Empty(store.With<MarketState>());
    }

    [Fact]
    public void InitializeLegacy_RefusesMalformedStockWithoutMutation()
    {
        var catalog = ShippedCatalog();
        var store = new EntityStore();
        var holder = store.Create().Value;
        Assert.True(store.Set(holder, new Stock([new StockLine(Fruit, 0)])).IsSuccess);
        var version = store.StateVersion;

        var result = MarketContentFactory.InitializeLegacy(store, catalog, Prehistory, isComplete: true);

        Assert.True(result.IsFailure);
        Assert.Equal("economy.stock_invalid", result.Error?.Code);
        Assert.Equal(version, store.StateVersion);
        Assert.Equal(1, store.Count);
        Assert.Empty(store.With<MarketState>());
    }

    [Fact]
    public void InitializeLegacy_RefusesOverflowWithoutMutation()
    {
        var catalog = ShippedCatalog();
        var store = new EntityStore();
        var first = store.Create().Value;
        var second = store.Create().Value;
        Assert.True(store.Set(first, new Stock([new StockLine(Fruit, long.MaxValue)])).IsSuccess);
        Assert.True(store.Set(second, new Stock([new StockLine(Fruit, 1)])).IsSuccess);
        var version = store.StateVersion;

        var result = MarketContentFactory.InitializeLegacy(store, catalog, Prehistory, isComplete: true);

        Assert.True(result.IsFailure);
        Assert.Equal("economy.quantity_overflow", result.Error?.Code);
        Assert.Equal(version, store.StateVersion);
        Assert.Equal(2, store.Count);
        Assert.Empty(store.With<MarketState>());
    }

    private static ContentCatalog ShippedCatalog()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null
            && !File.Exists(Path.Combine(directory.FullName, "Libert.sln")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        var path = Path.Combine(directory!.FullName,
            "godot", "content", "prehistoire.json");
        var catalog = ContentCatalog.Load(File.ReadAllText(path));
        Assert.True(catalog.IsSuccess, catalog.Error?.Message);
        return catalog.Value;
    }

    private static MarketRuleSet ShippedRules(ContentCatalog catalog)
    {
        var rules = MarketContentRules.FromEra(catalog, Prehistory);
        Assert.True(rules.IsSuccess, rules.Error?.Message);
        Assert.NotNull(rules.Value);
        return rules.Value!;
    }
}
