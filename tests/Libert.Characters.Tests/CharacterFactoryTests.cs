using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;

namespace Libert.Characters.Tests;

public sealed class CharacterFactoryTests
{
    private static readonly SimulationInstant BornAt =
        new(5 * TimeSpan.TicksPerSecond);

    [Fact]
    public void Create_StampsIdentityAndVitality()
    {
        var store = new EntityStore();

        var id = CharacterFactory.Create(store, "Ayla", BornAt);

        Assert.True(id.IsSuccess);
        Assert.Equal(1, store.Count);
        var identity = store.Get<CharacterIdentity>(id.Value);
        Assert.True(identity.IsSuccess);
        Assert.Equal("Ayla", identity.Value.Name);
        Assert.Equal(BornAt, identity.Value.BornAt);
        var vitals = store.Get<VitalAttributes>(id.Value);
        Assert.True(vitals.IsSuccess);
        Assert.Equal(VitalAttributes.MaxHealth, vitals.Value.Health);
    }

    [Fact]
    public void Create_WithAHealthValue_StoresIt()
    {
        var store = new EntityStore();

        var id = CharacterFactory.Create(store, "Tor", BornAt, health: 42);

        Assert.True(id.IsSuccess);
        Assert.Equal(42, store.Get<VitalAttributes>(id.Value).Value.Health);
    }

    [Fact]
    public void Create_StoresTheNameTrimmed()
    {
        var store = new EntityStore();

        var id = CharacterFactory.Create(store, "  Ayla  ", BornAt);

        Assert.Equal("Ayla", store.Get<CharacterIdentity>(id.Value).Value.Name);
    }

    [Fact]
    public void Create_WithAnEmptyName_IsRefused()
    {
        var store = new EntityStore();

        var blank = CharacterFactory.Create(store, "   ", BornAt);
        var nullName = CharacterFactory.Create(store, null!, BornAt);

        Assert.Equal("character.invalid_name", blank.Error?.Code);
        Assert.Equal("character.invalid_name", nullName.Error?.Code);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void Create_WithHealthOutOfRange_IsRefused()
    {
        var store = new EntityStore();

        var below = CharacterFactory.Create(store, "Tor", BornAt, health: -1);
        var above = CharacterFactory.Create(store, "Tor", BornAt, health: 101);

        Assert.Equal("character.invalid_health", below.Error?.Code);
        Assert.Equal("character.invalid_health", above.Error?.Code);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void Create_WithANegativeBirth_IsRefused()
    {
        var store = new EntityStore();

        var refused = CharacterFactory.Create(store, "Tor",
            new SimulationInstant(-1));

        Assert.Equal("character.invalid_birth", refused.Error?.Code);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void Create_WithABoundaryHealthValue_IsAccepted()
    {
        var store = new EntityStore();

        var dead = CharacterFactory.Create(store, "Tor", BornAt, health: 0);
        var whole = CharacterFactory.Create(store, "Ayla", BornAt,
            health: VitalAttributes.MaxHealth);

        Assert.True(dead.IsSuccess);
        Assert.True(whole.IsSuccess);
        Assert.Equal(2, store.Count);
    }

    [Fact]
    public void Create_PropagatesStoreFailures()
    {
        var store = new EntityStore(() => new EntityId(Guid.Empty));

        var result = CharacterFactory.Create(store, "Ayla", BornAt);

        Assert.True(result.IsFailure);
        Assert.Equal("entity.invalid_state", result.Error?.Code);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void Create_WithTheSameIdSequence_GivesTheSameId()
    {
        // A restored session randomness hands the store the same id sequence
        // (proven in Simulation): the character must then land on the same id.
        var sharedId = new EntityId(Guid.NewGuid());
        var first = new EntityStore(() => sharedId);
        var second = new EntityStore(() => sharedId);

        var firstId = CharacterFactory.Create(first, "Ayla", BornAt);
        var secondId = CharacterFactory.Create(second, "Ayla", BornAt);

        Assert.True(firstId.IsSuccess);
        Assert.True(secondId.IsSuccess);
        Assert.Equal(sharedId, firstId.Value);
        Assert.Equal(firstId.Value, secondId.Value);
    }
}
