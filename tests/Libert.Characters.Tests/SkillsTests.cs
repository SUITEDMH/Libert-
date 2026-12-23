using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Characters.Tests;

public sealed class SkillsTests
{
    private static readonly SimulationInstant BornAt =
        new(TimeSpan.TicksPerSecond);

    [Fact]
    public void LevelsOf_AnUnknownCharacterIsEmptyOrRefused()
    {
        var store = new EntityStore();
        var character = CharacterFactory.Create(store, "Ayla", BornAt).Value;

        Assert.Empty(Skills.LevelsOf(store, character).Value);
        Assert.Equal("entity.unknown",
            Skills.LevelsOf(store, new EntityId(Guid.NewGuid())).Error?.Code);
    }

    [Fact]
    public void Set_RecordsSkillsAndReplacesThemByKey()
    {
        var store = new EntityStore();
        var character = CharacterFactory.Create(store, "Ayla", BornAt).Value;
        var swim = ContentId.Parse("skill.swim");
        var climb = ContentId.Parse("skill.climb");

        Assert.True(Skills.Set(store, character, swim, 40).IsSuccess);
        Assert.True(Skills.Set(store, character, climb, 10).IsSuccess);
        Assert.True(Skills.Set(store, character, swim, 55).IsSuccess);

        var levels = Skills.LevelsOf(store, character).Value;
        Assert.Equal(2, levels.Length);
        Assert.Equal(55, levels[0].Level);
        Assert.Equal(swim, levels[0].Skill);
        Assert.Equal(climb, levels[1].Skill);
        Assert.Equal(10, levels[1].Level);
    }

    [Fact]
    public void Set_RefusesInvalidSkillsLevelsAndUnknownEntities()
    {
        var store = new EntityStore();
        var character = CharacterFactory.Create(store, "Ayla", BornAt).Value;
        var swim = ContentId.Parse("skill.swim");

        Assert.Equal("entity.unknown",
            Skills.Set(store, new EntityId(Guid.NewGuid()), swim, 1)
                .Error?.Code);
        Assert.Equal("skill.invalid_skill",
            Skills.Set(store, character, default, 1).Error?.Code);
        Assert.Equal("skill.invalid_level",
            Skills.Set(store, character, swim, -1).Error?.Code);
        Assert.Equal("skill.invalid_level",
            Skills.Set(store, character, swim, 101).Error?.Code);
        Assert.Empty(Skills.LevelsOf(store, character).Value);
    }

    [Fact]
    public void Set_AllowsTheBoundaryLevels()
    {
        var store = new EntityStore();
        var character = CharacterFactory.Create(store, "Ayla", BornAt).Value;

        Assert.True(Skills.Set(store, character,
            ContentId.Parse("skill.swim"), 0).IsSuccess);
        Assert.True(Skills.Set(store, character,
            ContentId.Parse("skill.climb"), SkillSet.MaxLevel).IsSuccess);

        Assert.Equal(2, Skills.LevelsOf(store, character).Value.Length);
    }

    [Fact]
    public void Remove_ForgetsSkillsAndRefusesMissingOnes()
    {
        var store = new EntityStore();
        var character = CharacterFactory.Create(store, "Ayla", BornAt).Value;
        var swim = ContentId.Parse("skill.swim");
        var climb = ContentId.Parse("skill.climb");
        Assert.True(Skills.Set(store, character, swim, 40).IsSuccess);

        Assert.Equal("entity.unknown",
            Skills.Remove(store, new EntityId(Guid.NewGuid()), swim)
                .Error?.Code);
        Assert.Equal("skill.missing",
            Skills.Remove(store, character, climb).Error?.Code);
        Assert.True(Skills.Remove(store, character, swim).IsSuccess);
        Assert.Empty(Skills.LevelsOf(store, character).Value);
    }
}
