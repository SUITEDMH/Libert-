using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;

namespace Libert.Characters.Tests;

public sealed class HistoryHardeningTests
{
    private static readonly SimulationInstant BornAt = new(0);

    [Fact]
    public void Entries_DefaultHistory_IsRefused()
    {
        var store = new EntityStore();
        var character = CharacterFactory.Create(store, "Ayla", BornAt).Value;
        Assert.True(store.Set(character, new LifeHistory(default)).IsSuccess);
        var version = store.StateVersion;

        var result = History.Entries(store, character);

        Assert.True(result.IsFailure);
        Assert.Equal("character.history_invalid", result.Error?.Code);
        Assert.Equal(version, store.StateVersion);
    }

    [Fact]
    public void Add_DefaultHistory_IsRefusedWithoutMutation()
    {
        var store = new EntityStore();
        var character = CharacterFactory.Create(store, "Ayla", BornAt).Value;
        Assert.True(store.Set(character, new LifeHistory(default)).IsSuccess);
        var version = store.StateVersion;

        var result = History.Add(store, character, BornAt,
            ContentId.Parse("event.birth"));

        Assert.True(result.IsFailure);
        Assert.Equal("character.history_invalid", result.Error?.Code);
        Assert.Equal(version, store.StateVersion);
    }

    [Fact]
    public void IsDead_DefaultHistory_IsRefused()
    {
        var store = new EntityStore();
        var character = CharacterFactory.Create(store, "Ayla", BornAt).Value;
        Assert.True(store.Set(character, new LifeHistory(default)).IsSuccess);
        var version = store.StateVersion;

        var result = CharacterLife.IsDead(store, character);

        Assert.True(result.IsFailure);
        Assert.Equal("character.history_invalid", result.Error?.Code);
        Assert.Equal(version, store.StateVersion);
    }
}
