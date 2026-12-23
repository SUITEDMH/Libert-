using System.Collections.Immutable;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Characters.Tests;

public sealed class SkillsCodecTests
{
    [Fact]
    public void Skills_RoundTripsWithAndWithoutLevels()
    {
        var codec = new SkillsCodec();
        var swim = ContentId.Parse("skill.swim");
        var climb = ContentId.Parse("skill.climb");

        var full = codec.Read(codec.Write(
            new SkillSet([new SkillLevel(swim, 40),
                new SkillLevel(climb, 100)])));
        var empty = codec.Read(codec.Write(SkillSet.Empty));

        Assert.True(full.IsSuccess);
        Assert.Equal(2, full.Value.Levels.Length);
        Assert.Equal(swim, full.Value.Levels[0].Skill);
        Assert.Equal(40, full.Value.Levels[0].Level);
        Assert.Equal(climb, full.Value.Levels[1].Skill);
        Assert.Equal(100, full.Value.Levels[1].Level);
        Assert.True(empty.IsSuccess);
        Assert.Empty(empty.Value.Levels);
    }

    [Fact]
    public void Skills_ReadRefusesShapesTheRulesWouldRefuse()
    {
        var codec = new SkillsCodec();

        Assert.Equal("character.skills_invalid",
            codec.Read("not json").Error?.Code);
        Assert.Equal("character.skills_invalid",
            codec.Read("{}").Error?.Code);
        Assert.Equal("character.skills_invalid",
            codec.Read("{\"levels\":{}}").Error?.Code);
        Assert.Equal("character.skills_invalid",
            codec.Read("{\"levels\":[5]}").Error?.Code);
        Assert.Equal("character.skills_invalid",
            codec.Read("{\"levels\":[{}]}").Error?.Code);
        Assert.Equal("character.skills_invalid",
            codec.Read("{\"levels\":[{\"skill\":\"x y\",\"level\":1}]}")
                .Error?.Code);
        Assert.Equal("character.skills_invalid",
            codec.Read("{\"levels\":[{\"skill\":\"skill.swim\"}]}")
                .Error?.Code);
        Assert.Equal("character.skills_invalid",
            codec.Read("{\"levels\":[{\"skill\":\"skill.swim\",\"level\":-1}]}")
                .Error?.Code);
        Assert.Equal("character.skills_invalid",
            codec.Read("{\"levels\":[{\"skill\":\"skill.swim\",\"level\":101}]}")
                .Error?.Code);
        Assert.Equal("character.skills_invalid",
            codec.Read("{\"levels\":[{\"skill\":\"skill.swim\",\"level\":1.5}]}")
                .Error?.Code);
        Assert.Equal("character.skills_invalid",
            codec.Read("{\"levels\":[" +
                "{\"skill\":\"skill.swim\",\"level\":1}," +
                "{\"skill\":\"skill.swim\",\"level\":2}]}")
                .Error?.Code);
    }

    [Fact]
    public void Skills_WriteRefusesValuesTheRulesWouldRefuse()
    {
        var codec = new SkillsCodec();
        var swim = ContentId.Parse("skill.swim");

        Assert.Throws<InvalidOperationException>(() =>
            codec.Write(new SkillSet(
                [new SkillLevel(swim, 1), new SkillLevel(swim, 2)])));
        Assert.Throws<InvalidOperationException>(() =>
            codec.Write(new SkillSet([new SkillLevel(swim, -1)])));
        Assert.Throws<InvalidOperationException>(() =>
            codec.Write(new SkillSet([new SkillLevel(swim, 101)])));
        Assert.Throws<InvalidOperationException>(() =>
            codec.Write(new SkillSet([new SkillLevel(default, 1)])));
        Assert.NotNull(codec.Write(
            new SkillSet([new SkillLevel(swim, 1)])));
    }
}
