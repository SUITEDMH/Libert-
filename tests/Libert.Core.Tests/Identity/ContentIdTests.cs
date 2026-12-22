using Libert.Core.Identity;

namespace Libert.Core.Tests.Identity;

public sealed class ContentIdTests
{
    [Theory]
    [InlineData("prehistoire.item.flint_knife")]
    [InlineData("common.disease.infection")]
    [InlineData("world.region-1.biome_02")]
    public void Parse_AcceptsValidKeys(string value)
    {
        var contentId = ContentId.Parse(value);

        Assert.Equal(value, contentId.Value);
        Assert.Equal(value, contentId.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(".")]
    [InlineData(".common")]
    [InlineData("common.")]
    [InlineData("common..item")]
    [InlineData("Common.item")]
    [InlineData("common.item name")]
    [InlineData("common/ item")]
    [InlineData("common.item/thing")]
    [InlineData("époque.item")]
    public void TryParse_RejectsInvalidKeys(string? value)
    {
        Assert.False(ContentId.TryParse(value, out var contentId));
        Assert.Equal(default, contentId);
    }

    [Fact]
    public void Parse_ThrowsForInvalidKey()
    {
        Assert.Throws<ArgumentException>(() => ContentId.Parse("Invalid.Key"));
    }
}
