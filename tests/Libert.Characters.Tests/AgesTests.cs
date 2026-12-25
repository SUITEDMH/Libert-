using Libert.Core.Entities;
using Libert.Core.Time;

namespace Libert.Characters.Tests;

/// <summary>
/// Age derived from the birth instant: whole years, no component to keep
/// in sync, refusals for entities without identity and instants before
/// the birth.
/// </summary>
public sealed class AgesTests
{
    [Fact]
    public void Years_CountsWholeYearsFromTheBirth()
    {
        var store = new EntityStore();
        var born = new SimulationInstant(0);
        var id = CharacterFactory.Create(store, "Ada", born).Value;

        Assert.Equal(0, Ages.Years(store, id,
            new SimulationInstant(Ages.TicksPerYear - 1)).Value);
        Assert.Equal(1, Ages.Years(store, id,
            new SimulationInstant(Ages.TicksPerYear)).Value);
        Assert.Equal(40, Ages.Years(store, id,
            new SimulationInstant(40L * Ages.TicksPerYear + 5)).Value);
    }

    [Fact]
    public void Years_AnInstantBeforeTheBirth_IsRefused()
    {
        var store = new EntityStore();
        var id = CharacterFactory.Create(store, "Ada",
            new SimulationInstant(Ages.TicksPerYear)).Value;

        var result = Ages.Years(store, id, new SimulationInstant(0));

        Assert.True(result.IsFailure);
        Assert.Equal("age.before_birth", result.Error?.Code);
    }

    [Fact]
    public void Years_AnEntityWithoutIdentity_IsRefused()
    {
        var store = new EntityStore();
        var rock = store.Create().Value;

        var result = Ages.Years(store, rock, new SimulationInstant(0));

        Assert.True(result.IsFailure);
        Assert.Equal("entity.component_missing", result.Error?.Code);
    }
}
