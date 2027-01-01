using Libert.Characters;
using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Economy;
using Libert.Core.Time;

namespace Libert.Composition.Tests;

public sealed class MarketContentFactoryTests
{
    private static readonly ContentId Prehistory = ContentId.Parse("prehistoire.era.base");

    [Fact]
    public void Materialize_CreatesThenReusesOneTechnicalEntity()
    {
        var catalog = ShippedCatalog();
        var store = new EntityStore();

        var created = MarketContentFactory.Materialize(
            store, catalog, Prehistory, allowCreate: true);
        Assert.True(created.IsSuccess, created.Error?.Message);
        Assert.NotNull(created.Value.Entity);
        Assert.NotNull(created.Value.Rules);
        Assert.NotNull(created.Value.State);
        Assert.Equal(1, store.Count);
        var version = store.StateVersion;

        var reused = MarketContentFactory.Materialize(
            store, catalog, Prehistory, allowCreate: true);
        Assert.True(reused.IsSuccess, reused.Error?.Message);
        Assert.Equal(created.Value.Entity, reused.Value.Entity);
        Assert.Equal(version, store.StateVersion);
        Assert.Equal(1, store.Count);
    }

    [Fact]
    public void Materialize_ReuseOnlyRefusesMissingStateWithoutMutation()
    {
        var store = new EntityStore();

        var result = MarketContentFactory.Materialize(
            store, ShippedCatalog(), Prehistory, allowCreate: false);

        Assert.True(result.IsFailure);
        Assert.Equal("economy.market_state_missing", result.Error?.Code);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void Materialize_LegacyEraCreatesNothing()
    {
        var catalog = ContentCatalog.Load("""
            {
              "version": 1,
              "date": "2026-12-30",
              "contents": [
                { "id": "legacy.era.base", "category": "era", "parameters": {} }
              ]
            }
            """);
        Assert.True(catalog.IsSuccess, catalog.Error?.Message);
        var store = new EntityStore();

        var result = MarketContentFactory.Materialize(
            store, catalog.Value, ContentId.Parse("legacy.era.base"), allowCreate: true);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Null(result.Value.Entity);
        Assert.Null(result.Value.Rules);
        Assert.Null(result.Value.State);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void Materialize_RefusesDuplicateStatesForTheSameEra()
    {
        var catalog = ShippedCatalog();
        var rules = MarketContentRules.FromEra(catalog, Prehistory).Value!;
        var store = new EntityStore();
        Assert.True(MarketStateService.Create(store, rules).IsSuccess);
        Assert.True(MarketStateService.Create(store, rules).IsSuccess);
        var version = store.StateVersion;

        var result = MarketContentFactory.Materialize(
            store, catalog, Prehistory, allowCreate: true);

        Assert.True(result.IsFailure);
        Assert.Equal("economy.market_state_ambiguous", result.Error?.Code);
        Assert.Equal(version, store.StateVersion);
        Assert.Equal(2, store.Count);
    }

    [Fact]
    public void Materialize_RefusesMarketStateOnCharacterOrFamily()
    {
        var catalog = ShippedCatalog();
        var rules = MarketContentRules.FromEra(catalog, Prehistory).Value!;

        var characterStore = new EntityStore();
        var character = CharacterFactory.Create(
            characterStore, "Character", new SimulationInstant(0)).Value;
        Assert.True(characterStore.Add(character, MarketState.ForRules(rules)).IsSuccess);
        var characterVersion = characterStore.StateVersion;
        var characterResult = MarketContentFactory.Materialize(
            characterStore, catalog, Prehistory, allowCreate: true);
        Assert.True(characterResult.IsFailure);
        Assert.Equal("economy.market_state_invalid", characterResult.Error?.Code);
        Assert.Equal(characterVersion, characterStore.StateVersion);

        var familyStore = new EntityStore();
        var family = Families.Create(familyStore, "Dawn").Value;
        Assert.True(familyStore.Add(family, MarketState.ForRules(rules)).IsSuccess);
        var familyVersion = familyStore.StateVersion;
        var familyResult = MarketContentFactory.Materialize(
            familyStore, catalog, Prehistory, allowCreate: true);
        Assert.True(familyResult.IsFailure);
        Assert.Equal("economy.market_state_invalid", familyResult.Error?.Code);
        Assert.Equal(familyVersion, familyStore.StateVersion);
    }

    [Fact]
    public void Materialize_RefusesAStateFromAnotherEra()
    {
        var catalog = ShippedCatalog();
        var rules = MarketContentRules.FromEra(catalog, Prehistory).Value!;
        var otherRules = rules with { Era = ContentId.Parse("neolithique.era.base") };
        var store = new EntityStore();
        Assert.True(MarketStateService.Create(store, otherRules).IsSuccess);
        var version = store.StateVersion;

        var result = MarketContentFactory.Materialize(
            store, catalog, Prehistory, allowCreate: true);

        Assert.True(result.IsFailure);
        Assert.Equal("economy.market_state_invalid", result.Error?.Code);
        Assert.Equal(version, store.StateVersion);
        Assert.Equal(1, store.Count);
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
}
