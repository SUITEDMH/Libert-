using System.Collections.Immutable;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Characters.Tests;

public sealed class AppearanceCodecTests
{
    [Fact]
    public void Appearance_RoundTripsWithAndWithoutFeatures()
    {
        var codec = new AppearanceCodec();
        var hair = ContentId.Parse("appearance.hair_color");
        var eyes = ContentId.Parse("appearance.eye_color");

        var full = codec.Read(codec.Write(new Appearance(
            [new AppearanceFeature(hair, "black"),
                new AppearanceFeature(eyes, "green")])));
        var empty = codec.Read(codec.Write(Appearance.Empty));

        Assert.True(full.IsSuccess);
        Assert.Equal(2, full.Value.Features.Length);
        Assert.Equal(hair, full.Value.Features[0].Feature);
        Assert.Equal("black", full.Value.Features[0].Value);
        Assert.Equal(eyes, full.Value.Features[1].Feature);
        Assert.Equal("green", full.Value.Features[1].Value);
        Assert.True(empty.IsSuccess);
        Assert.Empty(empty.Value.Features);
    }

    [Fact]
    public void Appearance_ReadRefusesShapesTheRulesWouldRefuse()
    {
        var codec = new AppearanceCodec();

        Assert.Equal("character.appearance_invalid",
            codec.Read("not json").Error?.Code);
        Assert.Equal("character.appearance_invalid",
            codec.Read("{}").Error?.Code);
        Assert.Equal("character.appearance_invalid",
            codec.Read("{\"features\":{}}").Error?.Code);
        Assert.Equal("character.appearance_invalid",
            codec.Read("{\"features\":[5]}").Error?.Code);
        Assert.Equal("character.appearance_invalid",
            codec.Read("{\"features\":[{}]}").Error?.Code);
        Assert.Equal("character.appearance_invalid",
            codec.Read("{\"features\":[{\"feature\":\"x y\",\"value\":\"v\"}]}")
                .Error?.Code);
        Assert.Equal("character.appearance_invalid",
            codec.Read("{\"features\":[{\"feature\":\"appearance.hair\",\"value\":\"  \"}]}")
                .Error?.Code);
        Assert.Equal("character.appearance_invalid",
            codec.Read("{\"features\":[{\"feature\":\"appearance.hair\",\"value\":5}]}")
                .Error?.Code);
        Assert.Equal("character.appearance_invalid",
            codec.Read("{\"features\":[" +
                "{\"feature\":\"appearance.hair\",\"value\":\"black\"}," +
                "{\"feature\":\"appearance.hair\",\"value\":\"brown\"}]}")
                .Error?.Code);
    }

    [Fact]
    public void Appearance_WriteRefusesValuesTheRulesWouldRefuse()
    {
        var codec = new AppearanceCodec();
        var hair = ContentId.Parse("appearance.hair_color");

        Assert.Throws<InvalidOperationException>(() =>
            codec.Write(new Appearance(
                [new AppearanceFeature(hair, "black"),
                    new AppearanceFeature(hair, "brown")])));
        Assert.Throws<InvalidOperationException>(() =>
            codec.Write(new Appearance(
                [new AppearanceFeature(hair, "   ")])));
        Assert.Throws<InvalidOperationException>(() =>
            codec.Write(new Appearance([new AppearanceFeature(default, "v")])));
        Assert.NotNull(codec.Write(new Appearance(
            [new AppearanceFeature(hair, "black")])));
    }
}
