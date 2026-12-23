using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Characters.Tests;

public sealed class CharacterCodecTests
{
    [Fact]
    public void Identity_RoundTrips()
    {
        var codec = new CharacterIdentityCodec();
        var identity = new CharacterIdentity("Ayla",
            new SimulationInstant(5 * TimeSpan.TicksPerSecond));

        var read = codec.Read(codec.Write(identity));

        Assert.True(read.IsSuccess);
        Assert.Equal(identity, read.Value);
        Assert.Equal(ContentId.Parse("character.identity"), codec.Key);
    }

    [Fact]
    public void Identity_ReadRefusesShapesItDoesNotKnow()
    {
        var codec = new CharacterIdentityCodec();

        Assert.Equal("character.identity_invalid",
            codec.Read("not json").Error?.Code);
        Assert.Equal("character.identity_invalid",
            codec.Read("[1,2]").Error?.Code);
        Assert.Equal("character.identity_invalid",
            codec.Read("{\"bornAtTicks\":0}").Error?.Code);
        Assert.Equal("character.identity_invalid",
            codec.Read("{\"name\":\"Ayla\"}").Error?.Code);
        Assert.Equal("character.identity_invalid",
            codec.Read("{\"name\":\" \",\"bornAtTicks\":0}").Error?.Code);
        Assert.Equal("character.identity_invalid",
            codec.Read("{\"name\":\"Ayla\",\"bornAtTicks\":-1}").Error?.Code);
    }

    [Fact]
    public void Write_RefusesValuesTheRulesWouldRefuse()
    {
        var identityCodec = new CharacterIdentityCodec();
        var vitalsCodec = new VitalAttributesCodec();
        var relationsCodec = new SocialRelationsCodec();

        // An invalid value must fail the save now, not poison it for later.
        Assert.Throws<InvalidOperationException>(
            () => identityCodec.Write(new CharacterIdentity("  ", default)));
        Assert.Throws<InvalidOperationException>(
            () => identityCodec.Write(new CharacterIdentity("Ayla",
                new SimulationInstant(-1))));
        Assert.Throws<InvalidOperationException>(
            () => vitalsCodec.Write(new VitalAttributes(101)));
        Assert.Throws<InvalidOperationException>(
            () => relationsCodec.Write(new SocialRelations(
                [new RelationLink(EntityId.New(), (RelationKind)9, 50)])));
        Assert.Throws<InvalidOperationException>(
            () => relationsCodec.Write(new SocialRelations(
                [new RelationLink(EntityId.New(), RelationKind.Friend, 101)])));
        Assert.Throws<InvalidOperationException>(
            () => relationsCodec.Write(new SocialRelations(
                [new RelationLink(default, RelationKind.Friend, 50)])));
        Assert.NotNull(identityCodec.Write(
            new CharacterIdentity("Ayla", default)));
    }

    [Fact]
    public void Read_TrimsNamesLikeTheFactoryDoes()
    {
        var identity = new CharacterIdentityCodec().Read(
            "{\"name\":\"  Ayla  \",\"bornAtTicks\":0}");

        Assert.True(identity.IsSuccess);
        Assert.Equal("Ayla", identity.Value.Name);
    }

    [Fact]
    public void Vitals_RoundTrips()
    {
        var codec = new VitalAttributesCodec();

        var read = codec.Read(codec.Write(new VitalAttributes(42)));

        Assert.True(read.IsSuccess);
        Assert.Equal(new VitalAttributes(42), read.Value);
        Assert.Equal(ContentId.Parse("character.vitals"), codec.Key);
    }

    [Fact]
    public void Vitals_ReadRechecksTheHealthRange()
    {
        var codec = new VitalAttributesCodec();

        Assert.Equal("character.vitals_invalid",
            codec.Read("{\"health\":101}").Error?.Code);
        Assert.Equal("character.vitals_invalid",
            codec.Read("{\"health\":-1}").Error?.Code);
        Assert.Equal("character.vitals_invalid",
            codec.Read("{\"health\":\"full\"}").Error?.Code);
        Assert.True(codec.Read(
            "{\"health\":0}").IsSuccess);
        Assert.True(codec.Read(
            "{\"health\":100}").IsSuccess);
    }

    [Fact]
    public void Registry_RejectsDuplicateKeysAndTypes()
    {
        var registry = new ComponentCodecRegistry();

        Assert.True(registry.Register(new CharacterIdentityCodec()).IsSuccess);
        Assert.Equal("entity.codec_duplicate_key",
            registry.Register(new CharacterIdentityCodec()).Error?.Code);
        Assert.Equal("entity.codec_duplicate_type",
            registry.Register(new IdentityAsOtherComponentCodec()).Error?.Code);
        Assert.Equal("entity.codec_invalid_key",
            registry.Register(new BadKeyCodec()).Error?.Code);
        Assert.True(registry.Register(new VitalAttributesCodec()).IsSuccess);
        Assert.True(registry.TryGet(typeof(CharacterIdentity), out _));
        Assert.True(registry.TryGetByKey(
            ContentId.Parse("character.vitals"), out var vitals));
        Assert.Equal(typeof(VitalAttributes), vitals.ComponentType);
    }

    /// <summary>Same component type as CharacterIdentity, different key.</summary>
    private sealed class IdentityAsOtherComponentCodec
        : IComponentCodec<CharacterIdentity>
    {
        public ContentId Key { get; } = ContentId.Parse("character.other");

        public string Write(CharacterIdentity component)
            => throw new NotSupportedException();

        public Result<CharacterIdentity> Read(string json)
            => throw new NotSupportedException();
    }

    private sealed class BadKeyCodec : IComponentCodec<VitalAttributes>
    {
        public ContentId Key => default;

        public string Write(VitalAttributes component)
            => throw new NotSupportedException();

        public Result<VitalAttributes> Read(string json)
            => throw new NotSupportedException();
    }
}
