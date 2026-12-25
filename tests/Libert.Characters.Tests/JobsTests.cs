using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;

namespace Libert.Characters.Tests;

/// <summary>
/// Job assignment: a character holds one occupation, reassignment
/// replaces it, every assignment lands on the life history dated by the
/// caller, and non-characters or empty ids are refused.
/// </summary>
public sealed class JobsTests
{
    private static readonly ContentId Gatherer =
        ContentId.Parse("prehistoire.job.gatherer");

    private static readonly ContentId Hunter =
        ContentId.Parse("prehistoire.job.hunter");

    [Fact]
    public void Assign_SetsTheOccupationAndRecordsTheFact()
    {
        var store = new EntityStore();
        var id = CharacterFactory.Create(store, "Ada",
            new SimulationInstant(0)).Value;
        var when = new SimulationInstant(TimeSpan.TicksPerDay);

        Assert.True(Jobs.Assign(store, id, Gatherer, when).IsSuccess);

        Assert.Equal(Gatherer, store.Get<Occupation>(id).Value.Job);
        var facts = History.Entries(store, id).Value;
        Assert.Single(facts);
        Assert.Equal(Gatherer, facts[0].Kind);
        Assert.Equal(when, facts[0].When);
    }

    [Fact]
    public void Assign_ASecondJob_ReplacesTheFirstAndAppendsTheFact()
    {
        var store = new EntityStore();
        var id = CharacterFactory.Create(store, "Ada",
            new SimulationInstant(0)).Value;
        Assert.True(Jobs.Assign(store, id, Gatherer,
            new SimulationInstant(0)).IsSuccess);

        Assert.True(Jobs.Assign(store, id, Hunter,
            new SimulationInstant(100)).IsSuccess);

        Assert.Equal(Hunter, store.Get<Occupation>(id).Value.Job);
        Assert.Equal(2, History.Entries(store, id).Value.Length);
        Assert.Equal(Hunter, History.Entries(store, id).Value[1].Kind);
    }

    [Fact]
    public void Assign_RefusesWhatTheRulesRefuse()
    {
        var store = new EntityStore();
        var id = CharacterFactory.Create(store, "Ada",
            new SimulationInstant(0)).Value;
        var rock = store.Create().Value;
        var when = new SimulationInstant(0);

        Assert.Equal("entity.unknown",
            Jobs.Assign(store, EntityId.New(), Gatherer, when).Error?.Code);
        Assert.Equal("job.not_a_character",
            Jobs.Assign(store, rock, Gatherer, when).Error?.Code);
        Assert.Equal("job.invalid_id",
            Jobs.Assign(store, id, default, when).Error?.Code);
        Assert.Empty(History.Entries(store, id).Value);
    }

    [Fact]
    public void OccupationCodec_RoundTripsAndRefusesBadShapes()
    {
        var codec = new OccupationCodec();
        Assert.Equal("character.occupation", codec.Key.Value.ToString());

        var json = codec.Write(new Occupation(Gatherer));
        var back = codec.Read(json);
        Assert.True(back.IsSuccess, back.Error?.Message);
        Assert.Equal(Gatherer, back.Value.Job);

        Assert.Throws<InvalidOperationException>(
            () => codec.Write(new Occupation(default)));
        Assert.True(codec.Read("[]").IsFailure);
        Assert.True(codec.Read("{\"job\":\"\"}").IsFailure);
        Assert.True(codec.Read("{\"job\":42}").IsFailure);
        Assert.True(codec.Read("{oops").IsFailure);
    }
}
