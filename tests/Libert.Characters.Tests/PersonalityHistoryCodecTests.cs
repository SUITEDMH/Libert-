using System.Collections.Immutable;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Characters.Tests;

public sealed class PersonalityHistoryCodecTests
{
    [Fact]
    public void Personality_RoundTripsWithAndWithoutTraits()
    {
        var codec = new PersonalityCodec();
        var calm = ContentId.Parse("trait.calm");
        var bold = ContentId.Parse("trait.bold");

        var full = codec.Read(codec.Write(
            new Personality([calm, bold])));
        var empty = codec.Read(codec.Write(Personality.Empty));

        Assert.True(full.IsSuccess);
        Assert.Equal(new[] { calm, bold },
            full.Value.Traits.ToArray());
        Assert.True(empty.IsSuccess);
        Assert.Empty(empty.Value.Traits);
    }

    [Fact]
    public void Personality_ReadRefusesShapesTheRulesWouldRefuse()
    {
        var codec = new PersonalityCodec();

        Assert.Equal("character.personality_invalid",
            codec.Read("not json").Error?.Code);
        Assert.Equal("character.personality_invalid",
            codec.Read("[1]").Error?.Code);
        Assert.Equal("character.personality_invalid",
            codec.Read("{}").Error?.Code);
        Assert.Equal("character.personality_invalid",
            codec.Read("{\"traits\":{}}").Error?.Code);
        Assert.Equal("character.personality_invalid",
            codec.Read("{\"traits\":[5]}").Error?.Code);
        Assert.Equal("character.personality_invalid",
            codec.Read("{\"traits\":[\"not a content id\"]}")
                .Error?.Code);
        Assert.Equal("character.personality_invalid",
            codec.Read("{\"traits\":[\"trait.calm\",\"trait.calm\"]}")
                .Error?.Code);
    }

    [Fact]
    public void Personality_WriteRefusesValuesTheRulesWouldRefuse()
    {
        var codec = new PersonalityCodec();
        var calm = ContentId.Parse("trait.calm");

        Assert.Throws<InvalidOperationException>(() =>
            codec.Write(new Personality([calm, calm])));
        Assert.Throws<InvalidOperationException>(() =>
            codec.Write(new Personality([default])));
        Assert.NotNull(codec.Write(new Personality([calm])));
    }

    [Fact]
    public void History_RoundTripsWithAndWithoutFacts()
    {
        var codec = new HistoryCodec();
        var birth = ContentId.Parse("event.birth");
        var wound = ContentId.Parse("event.wound");
        var when = new SimulationInstant(5 * TimeSpan.TicksPerSecond);

        var full = codec.Read(codec.Write(new LifeHistory(
            [new HistoryEntry(BornAt, birth),
                new HistoryEntry(when, wound)])));
        var empty = codec.Read(codec.Write(LifeHistory.Empty));

        Assert.True(full.IsSuccess);
        Assert.Equal(2, full.Value.Entries.Length);
        Assert.Equal(birth, full.Value.Entries[0].Kind);
        Assert.Equal(BornAt, full.Value.Entries[0].When);
        Assert.Equal(wound, full.Value.Entries[1].Kind);
        Assert.Equal(when, full.Value.Entries[1].When);
        Assert.True(empty.IsSuccess);
        Assert.Empty(empty.Value.Entries);
    }

    [Fact]
    public void History_ReadRefusesShapesTheRulesWouldRefuse()
    {
        var codec = new HistoryCodec();

        Assert.Equal("character.history_invalid",
            codec.Read("not json").Error?.Code);
        Assert.Equal("character.history_invalid",
            codec.Read("{}").Error?.Code);
        Assert.Equal("character.history_invalid",
            codec.Read("{\"entries\":{}}").Error?.Code);
        Assert.Equal("character.history_invalid",
            codec.Read("{\"entries\":[5]}").Error?.Code);
        Assert.Equal("character.history_invalid",
            codec.Read("{\"entries\":[{}]}").Error?.Code);
        Assert.Equal("character.history_invalid",
            codec.Read("{\"entries\":[{\"when\":-1,\"kind\":\"event.x\"}]}")
                .Error?.Code);
        Assert.Equal("character.history_invalid",
            codec.Read("{\"entries\":[{\"when\":\"a\",\"kind\":\"event.x\"}]}")
                .Error?.Code);
        Assert.Equal("character.history_invalid",
            codec.Read("{\"entries\":[{\"when\":1,\"kind\":\"not a content id\"}]}")
                .Error?.Code);
        Assert.Equal("character.history_invalid",
            codec.Read("{\"entries\":[{\"kind\":\"event.x\"}]}")
                .Error?.Code);
    }

    [Fact]
    public void History_WriteRefusesValuesTheRulesWouldRefuse()
    {
        var codec = new HistoryCodec();
        var birth = ContentId.Parse("event.birth");

        Assert.Throws<InvalidOperationException>(() =>
            codec.Write(new LifeHistory(
                [new HistoryEntry(new SimulationInstant(-1), birth)])));
        Assert.Throws<InvalidOperationException>(() =>
            codec.Write(new LifeHistory(
                [new HistoryEntry(BornAt, default)])));
        Assert.NotNull(codec.Write(new LifeHistory(
            [new HistoryEntry(BornAt, birth)])));
    }

    private static SimulationInstant BornAt =>
        new(TimeSpan.TicksPerSecond);
}
