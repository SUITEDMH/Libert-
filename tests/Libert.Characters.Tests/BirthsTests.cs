using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;

namespace Libert.Characters.Tests;

/// <summary>
/// The one-step birth: identity and vitality through the factory, both
/// biological parents linked, the birth fact recorded, and nothing left
/// behind when a link is refused.
/// </summary>
public sealed class BirthsTests
{
    [Fact]
    public void Register_WithBothParents_LinksThemAndRecordsTheBirth()
    {
        var store = new EntityStore();
        var mother = CharacterFactory.Create(
            store, "Eve", new SimulationInstant(0)).Value;
        var father = CharacterFactory.Create(
            store, "Adam", new SimulationInstant(0)).Value;

        var child = Births.Register(store, "Abel",
            new SimulationInstant(TimeSpan.TicksPerDay), mother, father);

        Assert.True(child.IsSuccess, child.Error?.Message);
        var parents = Lineage.Parents(store, child.Value).Value;
        Assert.Equal(2, parents.Length);
        Assert.Contains(parents, link =>
            link.Parent == mother && link.Kind == ParentKind.Biological);
        Assert.Contains(parents, link =>
            link.Parent == father && link.Kind == ParentKind.Biological);

        var facts = History.Entries(store, child.Value).Value;
        Assert.Single(facts);
        Assert.Equal(ContentId.Parse("character.birth"), facts[0].Kind);
        Assert.Equal(new SimulationInstant(TimeSpan.TicksPerDay),
            facts[0].When);
    }

    [Fact]
    public void Register_WithoutParents_IsStillACharacter()
    {
        var store = new EntityStore();

        var child = Births.Register(store, "Solo",
            new SimulationInstant(0));

        Assert.True(child.IsSuccess, child.Error?.Message);
        Assert.Empty(Lineage.Parents(store, child.Value).Value);
        Assert.Single(History.Entries(store, child.Value).Value);
    }

    [Fact]
    public void Register_WithAnUnknownParent_RollsTheChildBack()
    {
        var store = new EntityStore();
        var ghost = EntityId.New();

        var child = Births.Register(store, "Orphan",
            new SimulationInstant(0), mother: ghost);

        Assert.True(child.IsFailure);
        Assert.Equal("entity.unknown", child.Error?.Code);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void Register_WithANonCharacterParent_RollsTheChildBack()
    {
        var store = new EntityStore();
        var stone = store.Create().Value;

        var child = Births.Register(store, "Orphan",
            new SimulationInstant(0), father: stone);

        Assert.True(child.IsFailure);
        Assert.Equal("birth.parent_not_a_character", child.Error?.Code);
        Assert.Equal(1, store.Count);
    }

    [Fact]
    public void Register_WithABlankName_LeavesTheParentsUntouched()
    {
        var store = new EntityStore();
        var mother = CharacterFactory.Create(
            store, "Eve", new SimulationInstant(0)).Value;

        var child = Births.Register(store, "   ",
            new SimulationInstant(0), mother);

        Assert.True(child.IsFailure);
        Assert.Equal("character.invalid_name", child.Error?.Code);
        Assert.Equal(1, store.Count);
        Assert.Empty(Lineage.Parents(store, mother).Value);
    }
}

/// <summary>The birth fact also travels on the domain dispatcher.</summary>
public sealed class BirthEventTests
{
    [Fact]
    public void Register_WithADispatcher_QueuesTheBirthForTheSubscribers()
    {
        var store = new EntityStore();
        var dispatcher = new Libert.Core.Messaging.DomainEventDispatcher();
        CharacterBorn? heard = null;
        using var subscription = dispatcher.Subscribe<CharacterBorn>(
            "test", 0, born => heard = born);

        var child = Births.Register(store, "Abel",
            new SimulationInstant(TimeSpan.TicksPerDay),
            events: dispatcher);

        Assert.True(child.IsSuccess, child.Error?.Message);
        Assert.Null(heard);
        Assert.Empty(dispatcher.DispatchPending());
        Assert.NotNull(heard);
        Assert.Equal("Abel", heard!.Name);
        Assert.Equal(child.Value, heard.Character);
        Assert.Equal(new SimulationInstant(TimeSpan.TicksPerDay),
            heard.OccurredAt);
    }
}
