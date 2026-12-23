using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Characters.Tests;

public sealed class PersonalityTests
{
    private static readonly SimulationInstant BornAt =
        new(TimeSpan.TicksPerSecond);

    [Fact]
    public void TraitsOf_AnUnknownCharacterIsEmptyOrRefused()
    {
        var store = new EntityStore();
        var character = CharacterFactory.Create(store, "Ayla", BornAt).Value;

        Assert.Empty(Personalities.TraitsOf(store, character).Value);
        Assert.Equal("entity.unknown",
            Personalities.TraitsOf(store, new EntityId(Guid.NewGuid()))
                .Error?.Code);
    }

    [Fact]
    public void Add_AppendsTraitsInOrderAndRemoveForgetsThem()
    {
        var store = new EntityStore();
        var character = CharacterFactory.Create(store, "Ayla", BornAt).Value;
        var calm = ContentId.Parse("trait.calm");
        var bold = ContentId.Parse("trait.bold");

        Assert.True(Personalities.Add(store, character, calm).IsSuccess);
        Assert.True(Personalities.Add(store, character, bold).IsSuccess);
        Assert.Equal(new[] { calm, bold },
            Personalities.TraitsOf(store, character).Value.ToArray());

        Assert.True(Personalities.Remove(store, character, calm).IsSuccess);
        Assert.Equal(new[] { bold },
            Personalities.TraitsOf(store, character).Value.ToArray());
    }

    [Fact]
    public void Add_RefusesInvalidDuplicatesAndUnknownEntities()
    {
        var store = new EntityStore();
        var character = CharacterFactory.Create(store, "Ayla", BornAt).Value;
        var calm = ContentId.Parse("trait.calm");

        Assert.Equal("entity.unknown",
            Personalities.Add(store, new EntityId(Guid.NewGuid()), calm)
                .Error?.Code);
        Assert.Equal("personality.invalid_trait",
            Personalities.Add(store, character, default)
                .Error?.Code);
        Assert.True(Personalities.Add(store, character, calm).IsSuccess);
        Assert.Equal("personality.exists",
            Personalities.Add(store, character, calm).Error?.Code);
    }

    [Fact]
    public void Remove_RefusesMissingTraitsAndUnknownEntities()
    {
        var store = new EntityStore();
        var character = CharacterFactory.Create(store, "Ayla", BornAt).Value;
        var calm = ContentId.Parse("trait.calm");

        Assert.Equal("entity.unknown",
            Personalities.Remove(store, new EntityId(Guid.NewGuid()), calm)
                .Error?.Code);
        Assert.Equal("personality.missing",
            Personalities.Remove(store, character, calm).Error?.Code);
    }
}
