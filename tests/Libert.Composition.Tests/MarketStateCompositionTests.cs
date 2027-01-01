using Libert.Composition;
using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Economy;
using Libert.Simulation.Entities;

namespace Libert.Composition.Tests;

public sealed class MarketStateCompositionTests
{
    [Fact]
    public void MarketState_SurvivesSessionCaptureAndRestore()
    {
        var catalog = ShippedCatalog();
        var rules = ShippedRules(catalog);
        var store = new EntityStore();
        var marketEntity = MarketStateService.Create(store, rules).Value;
        var updated = MarketStateService.UpdateFlows(store, marketEntity, rules,
            new MarketFlow(
                new Dictionary<ContentId, long>
                {
                    [ContentId.Parse("prehistoire.item.fruit")] = 4,
                },
                new Dictionary<ContentId, long>
                {
                    [ContentId.Parse("prehistoire.item.fruit")] = 1,
                }, IsComplete: true));
        Assert.True(updated.IsSuccess, updated.Error?.Message);

        var system = new EntityStoreSystem(store, SessionCodecs.Build());
        var json = system.CaptureState();
        Assert.NotNull(json);

        var restoredStore = new EntityStore();
        var restoredSystem = new EntityStoreSystem(restoredStore, SessionCodecs.Build());
        var restored = restoredSystem.RestoreState(json);
        Assert.True(restored.IsSuccess, restored.Error?.Message);

        var state = MarketStateService.Read(restoredStore, marketEntity, rules);
        Assert.True(state.IsSuccess, state.Error?.Message);
        Assert.Equal(rules.Era, state.Value.Era);
        Assert.Equal(7, state.Value.Demand[ContentId.Parse("prehistoire.item.fruit")]);

        // The host resume path uses the same factory with creation disabled.
        // It must reuse the captured technical entity, not initialize a second one.
        var materialized = MarketContentFactory.Materialize(
            restoredStore, catalog, rules.Era, allowCreate: false);
        Assert.True(materialized.IsSuccess, materialized.Error?.Message);
        Assert.Equal(marketEntity, materialized.Value.Entity);
        Assert.NotNull(materialized.Value.State);
        Assert.Equal(7, materialized.Value.State!.Demand[
            ContentId.Parse("prehistoire.item.fruit")]);
        Assert.Equal(1, restoredStore.Count);
    }

    [Fact]
    public void MarketState_MissingFromCaptureIsRefusedWithoutCreation()
    {
        var catalog = ShippedCatalog();
        var rules = ShippedRules(catalog);
        var source = new EntityStore();
        Assert.True(source.Create().IsSuccess);
        var json = new EntityStoreSystem(source, SessionCodecs.Build()).CaptureState();
        Assert.NotNull(json);

        var restoredStore = new EntityStore();
        var restored = new EntityStoreSystem(restoredStore, SessionCodecs.Build())
            .RestoreState(json);
        Assert.True(restored.IsSuccess, restored.Error?.Message);
        var version = restoredStore.StateVersion;

        var result = MarketContentFactory.Materialize(
            restoredStore, catalog, rules.Era, allowCreate: false);

        Assert.True(result.IsFailure);
        Assert.Equal("economy.market_state_missing", result.Error?.Code);
        Assert.Equal(version, restoredStore.StateVersion);
        Assert.Equal(1, restoredStore.Count);
        Assert.Empty(restoredStore.With<MarketState>());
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
        var era = ContentId.Parse("prehistoire.era.base");
        var rules = MarketContentRules.FromEra(catalog, era);
        Assert.True(rules.IsSuccess, rules.Error?.Message);
        Assert.NotNull(rules.Value);
        return rules.Value!;
    }
}
