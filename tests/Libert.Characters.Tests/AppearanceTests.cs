using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Characters.Tests;

public sealed class AppearanceTests
{
    private static readonly SimulationInstant BornAt =
        new(TimeSpan.TicksPerSecond);

    [Fact]
    public void FeaturesOf_AnUnknownCharacterIsEmptyOrRefused()
    {
        var store = new EntityStore();
        var character = CharacterFactory.Create(store, "Ayla", BornAt).Value;

        Assert.Empty(Appearances.FeaturesOf(store, character).Value);
        Assert.Equal("entity.unknown",
            Appearances.FeaturesOf(store, new EntityId(Guid.NewGuid()))
                .Error?.Code);
    }

    [Fact]
    public void Set_RecordsFeaturesAndReplacesThemByKey()
    {
        var store = new EntityStore();
        var character = CharacterFactory.Create(store, "Ayla", BornAt).Value;
        var hair = ContentId.Parse("appearance.hair_color");
        var eyes = ContentId.Parse("appearance.eye_color");

        Assert.True(Appearances.Set(store, character, hair, "black")
            .IsSuccess);
        Assert.True(Appearances.Set(store, character, eyes, " green ")
            .IsSuccess);
        Assert.True(Appearances.Set(store, character, hair, "brown")
            .IsSuccess);

        var features = Appearances.FeaturesOf(store, character).Value;
        Assert.Equal(2, features.Length);
        Assert.Equal("brown", features[0].Value);
        Assert.Equal(hair, features[0].Feature);
        Assert.Equal(eyes, features[1].Feature);
        Assert.Equal("green", features[1].Value);
    }

    [Fact]
    public void Set_RefusesInvalidFeaturesValuesAndUnknownEntities()
    {
        var store = new EntityStore();
        var character = CharacterFactory.Create(store, "Ayla", BornAt).Value;
        var hair = ContentId.Parse("appearance.hair_color");

        Assert.Equal("entity.unknown",
            Appearances.Set(store, new EntityId(Guid.NewGuid()),
                hair, "black").Error?.Code);
        Assert.Equal("appearance.invalid_feature",
            Appearances.Set(store, character, default, "black")
                .Error?.Code);
        Assert.Equal("appearance.invalid_value",
            Appearances.Set(store, character, hair, "   ")
                .Error?.Code);
        Assert.Empty(Appearances.FeaturesOf(store, character).Value);
    }

    [Fact]
    public void Remove_ForgetsFeaturesAndRefusesMissingOnes()
    {
        var store = new EntityStore();
        var character = CharacterFactory.Create(store, "Ayla", BornAt).Value;
        var hair = ContentId.Parse("appearance.hair_color");
        var eyes = ContentId.Parse("appearance.eye_color");
        Assert.True(Appearances.Set(store, character, hair, "black")
            .IsSuccess);

        Assert.Equal("entity.unknown",
            Appearances.Remove(store, new EntityId(Guid.NewGuid()), hair)
                .Error?.Code);
        Assert.Equal("appearance.missing",
            Appearances.Remove(store, character, eyes).Error?.Code);
        Assert.True(Appearances.Remove(store, character, hair).IsSuccess);
        Assert.Empty(Appearances.FeaturesOf(store, character).Value);
    }
}
