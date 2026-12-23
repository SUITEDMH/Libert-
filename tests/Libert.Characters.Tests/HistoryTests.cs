using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Characters.Tests;

public sealed class HistoryTests
{
    private static readonly SimulationInstant BornAt =
        new(TimeSpan.TicksPerSecond);

    [Fact]
    public void Entries_AreEmptyUntilFactsAreRecorded()
    {
        var store = new EntityStore();
        var character = CharacterFactory.Create(store, "Ayla", BornAt).Value;

        Assert.Empty(History.Entries(store, character).Value);
        Assert.Equal("entity.unknown",
            History.Entries(store, new EntityId(Guid.NewGuid())).Error?.Code);
    }

    [Fact]
    public void Add_AppendsFactsInRecordingOrder()
    {
        var store = new EntityStore();
        var character = CharacterFactory.Create(store, "Ayla", BornAt).Value;
        var birth = ContentId.Parse("event.birth");
        var wound = ContentId.Parse("event.wound");

        Assert.True(History.Add(store, character, BornAt, birth).IsSuccess);
        Assert.True(History.Add(store, character,
            new SimulationInstant(5 * TimeSpan.TicksPerSecond), wound)
            .IsSuccess);

        var entries = History.Entries(store, character).Value;
        Assert.Equal(2, entries.Length);
        Assert.Equal(birth, entries[0].Kind);
        Assert.Equal(BornAt, entries[0].When);
        Assert.Equal(wound, entries[1].Kind);
        Assert.Equal(5 * TimeSpan.TicksPerSecond, entries[1].When.Ticks);
    }

    [Fact]
    public void Add_RefusesFactsTheRulesWouldRefuse()
    {
        var store = new EntityStore();
        var character = CharacterFactory.Create(store, "Ayla", BornAt).Value;
        var birth = ContentId.Parse("event.birth");

        Assert.Equal("entity.unknown",
            History.Add(store, new EntityId(Guid.NewGuid()), BornAt, birth)
                .Error?.Code);
        Assert.Equal("history.not_a_character",
            History.Add(store, store.Create().Value, BornAt, birth)
                .Error?.Code);
        Assert.Equal("history.invalid_kind",
            History.Add(store, character, BornAt, default).Error?.Code);
        Assert.Equal("history.before_birth",
            History.Add(store, character,
                new SimulationInstant(BornAt.Ticks - 1), birth)
                .Error?.Code);
    }

    [Fact]
    public void Add_AllowsTheBirthItself()
    {
        var store = new EntityStore();
        var character = CharacterFactory.Create(store, "Ayla", BornAt).Value;

        Assert.True(History.Add(store, character, BornAt,
            ContentId.Parse("event.birth")).IsSuccess);
        Assert.Single(History.Entries(store, character).Value);
    }
}
