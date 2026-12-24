using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.AI;
using Libert.World;

namespace Libert.Robustness.Tests;

/// <summary>
/// Adversarial sequences against the entity store and the character
/// services: every operation after destruction, junk inputs, type abuse.
/// The contract under test: refusals carry a proper error, nothing throws
/// an unexpected exception, and the store stays coherent.
/// </summary>
public sealed class AbsurdStoreTests
{
    [Fact]
    public void Remove_ThenEveryOperation_FailsWithoutThrowing()
    {
        var store = new EntityStore();
        var id = store.Create().Value;
        Assert.True(store.Set(id, new Location(default)).IsSuccess);
        Assert.True(store.Remove(id).IsSuccess);

        Assert.False(store.Contains(id));
        Assert.True(store.Get<Location>(id).IsFailure);
        Assert.True(store.Set(id, new Location(default)).IsFailure);
        Assert.True(store.Add(id, Needs.Fresh).IsFailure);
        Assert.True(store.RemoveComponent<Location>(id).IsFailure);
        Assert.True(store.GetEntity(id).IsFailure);
        Assert.True(store.GetComponents(id).IsFailure);
        Assert.DoesNotContain(id, store.With<Location>());
    }

    [Fact]
    public void DoubleRemove_IsRefusedAndCoherent()
    {
        var store = new EntityStore();
        var id = store.Create().Value;

        Assert.True(store.Remove(id).IsSuccess);
        var second = store.Remove(id);

        Assert.True(second.IsFailure);
        Assert.False(string.IsNullOrEmpty(second.Error?.Code));
        Assert.False(store.Contains(id));
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void Add_TwiceIsRefused_SetReplaces()
    {
        var store = new EntityStore();
        var id = store.Create().Value;

        Assert.True(store.Add(id, new Needs(10, 90)).IsSuccess);
        var duplicate = store.Add(id, new Needs(20, 80));
        Assert.True(duplicate.IsFailure);
        Assert.Equal("entity.component_exists", duplicate.Error?.Code);

        Assert.True(store.Set(id, new Needs(30, 70)).IsSuccess);
        Assert.Equal(new Needs(30, 70), store.Get<Needs>(id).Value);
    }

    [Fact]
    public void FabricatedAndForeignIds_FailCleanly()
    {
        var store = new EntityStore();
        var other = new EntityStore();
        var foreign = other.Create().Value;

        foreach (var id in new[] { default(EntityId), EntityId.New(), foreign })
        {
            Assert.False(store.Contains(id));
            Assert.True(store.Get<Needs>(id).IsFailure);
            Assert.True(store.Set(id, Needs.Fresh).IsFailure);
            Assert.True(store.Remove(id).IsFailure);
        }
    }

    [Fact]
    public void AddComponent_NullTypeMismatchAndForeignType_AreRefused()
    {
        var store = new EntityStore();
        var id = store.Create().Value;

        var nullComponent = store.Add(id, (Appearance)null!);
        Assert.True(nullComponent.IsFailure);
        Assert.Equal("entity.invalid_state", nullComponent.Error?.Code);

        var mismatch = store.AddComponent(id, typeof(Needs), "not a needs");
        Assert.True(mismatch.IsFailure);

        var notAComponent = store.AddComponent(id, typeof(string), "text");
        Assert.True(notAComponent.IsFailure);
    }

    [Fact]
    public void CharacterFactory_JunkInputs_AllRefused()
    {
        var store = new EntityStore();

        foreach (var name in new[] { "", "   ", "\t\n" })
        {
            var byName = CharacterFactory.Create(
                store, name, new SimulationInstant(0));
            Assert.True(byName.IsFailure);
        }

        var negativeBirth = CharacterFactory.Create(
            store, "ok", new SimulationInstant(-1));
        Assert.True(negativeBirth.IsFailure);

        Assert.True(CharacterFactory.Create(
            store, "ok", new SimulationInstant(0), health: -1).IsFailure);
        Assert.True(CharacterFactory.Create(
            store, "ok", new SimulationInstant(0), health: 101).IsFailure);

        // Refusals must not leak half-built entities.
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void CharacterFactory_HealthBoundaries_AreAccepted()
    {
        var store = new EntityStore();

        var minHealth = CharacterFactory.Create(
            store, "zero", new SimulationInstant(0), health: 0);
        var maxHealth = CharacterFactory.Create(
            store, "max", new SimulationInstant(9), health: 100);

        Assert.True(minHealth.IsSuccess);
        Assert.True(maxHealth.IsSuccess);
        Assert.Equal(0, store.Get<VitalAttributes>(minHealth.Value).Value.Health);
        Assert.Equal(100, store.Get<VitalAttributes>(maxHealth.Value).Value.Health);
    }

    [Fact]
    public void ContentId_Junk_TryParseRefuses_ParseThrows()
    {
        foreach (var junk in new[]
        {
            "", ".", "..", "a..b", ".a", "a.", "UPPER", "with space",
            "émoji", "a/b", "  ", "a b.c"
        })
        {
            Assert.False(ContentId.TryParse(junk, out _), $"accepté : '{junk}'");
        }

        Assert.ThrowsAny<ArgumentException>(() => ContentId.Parse("UPPER"));
        Assert.True(ContentId.TryParse("player.outfit", out var valid));
        Assert.Equal("player.outfit", valid.Value);
    }

    [Fact]
    public void Appearances_JunkInputs_AreRefused()
    {
        var store = new EntityStore();
        var id = store.Create().Value;

        Assert.True(Appearances.Set(
            store, EntityId.New(), Outfit, "red").IsFailure);
        Assert.True(Appearances.Set(
            store, id, Outfit, "").IsFailure);
        Assert.True(Appearances.Set(
            store, id, Outfit, "   ").IsFailure);

        // An empty content id cannot even be built, by construction.
        Assert.False(ContentId.TryParse("", out _));

        Assert.True(Appearances.Set(store, id, Outfit, "red").IsSuccess);
        Assert.True(Appearances.Set(store, id, Outfit, "blue").IsSuccess);
        var features = Appearances.FeaturesOf(store, id).Value;
        var outfit = Assert.Single(features);
        Assert.Equal("blue", outfit.Value);
    }

    [Fact]
    public async Task JunkNeeds_TheSessionClampsThemBackIntoBounds()
    {
        // The record itself may accept out-of-range values: the simulation
        // must still bring them back inside0..100 instead of propagating
        // nonsense forever.
        var construction = Record.Exception(() => new Needs(1000, -50));
        if (construction is not null)
            return; // Guarded at construction: equally acceptable.

        var world = new TestWorld(seed: 3ul);
        await world.InitializeAsync();
        var id = world.Store.Create().Value;
        Assert.True(world.Store.Set(id, new Needs(1000, -50)).IsSuccess);

        Assert.True(world.Session.Update(TimeSpan.FromSeconds(5)).IsSuccess);

        var needs = world.Store.Get<Needs>(id).Value;
        Assert.InRange(needs.Hunger, 0, 100);
        Assert.InRange(needs.Energy, 0, 100);
    }

    private static ContentId Outfit
        => ContentId.Parse("player.outfit");
}
