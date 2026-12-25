using Libert.AI;
using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Time;
using Libert.Simulation.Entities;
using Xunit;

namespace Libert.Robustness.Tests;

/// <summary>
/// The property the resume leans on, tested where both modules meet: a character
/// found by name before a save is the same one found after the restore.
/// </summary>
public sealed class CharacterLookupRestoreTests
{
    private static ComponentCodecRegistry Codecs()
    {
        var codecs = new ComponentCodecRegistry();
        Assert.True(codecs.Register(new CharacterIdentityCodec()).IsSuccess);
        Assert.True(codecs.Register(new NeedsCodec()).IsSuccess);
        Assert.True(codecs.Register(new VitalAttributesCodec()).IsSuccess);
        return codecs;
    }

    [Fact]
    public void AfterASaveAndARestore_ThePlayerIsStillFound()
    {
        var codecs = Codecs();
        var original = new EntityStore();
        Assert.True(CharacterFactory.Create(original, "Ada", new SimulationInstant(0)).IsSuccess);
        Assert.True(CharacterFactory.Create(original, "Bran", new SimulationInstant(0)).IsSuccess);
        var before = CharacterLookup.Named(original, "Ada");
        Assert.True(before.IsSuccess, before.Error?.Message);

        var saved = new EntityStoreSystem(original, codecs).CaptureState();
        Assert.NotNull(saved);

        var restored = new EntityStore();
        Assert.True(new EntityStoreSystem(restored, codecs).RestoreState(saved).IsSuccess);

        var after = CharacterLookup.Named(restored, "Ada");
        Assert.True(after.IsSuccess, after.Error?.Message);
        Assert.Equal(before.Value, after.Value);

        var identity = restored.Get<CharacterIdentity>(after.Value);
        Assert.True(identity.IsSuccess);
        Assert.Equal("Ada", identity.Value.Name);
        Assert.Equal(before.Value, after.Value);
    }

    /// <summary>
    /// A save that carries two characters with the same name restores into a
    /// store where the lookup refuses: the refusal travels with the data, which is
    /// exactly what the resume needs to say instead of guessing.
    /// </summary>
    [Fact]
    public void ADuplicatedNameSurvivesTheRoundTrip_AndStaysRefused()
    {
        var codecs = Codecs();
        var original = new EntityStore();
        Assert.True(CharacterFactory.Create(original, "Ada", new SimulationInstant(0)).IsSuccess);
        Assert.True(CharacterFactory.Create(original, "Ada", new SimulationInstant(0)).IsSuccess);
        Assert.Equal("character.name_ambiguous",
            CharacterLookup.Named(original, "Ada").Error?.Code);

        var saved = new EntityStoreSystem(original, codecs).CaptureState();
        var restored = new EntityStore();
        Assert.True(new EntityStoreSystem(restored, codecs).RestoreState(saved!).IsSuccess);

        Assert.Equal("character.name_ambiguous",
            CharacterLookup.Named(restored, "Ada").Error?.Code);
    }
}
