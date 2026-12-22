using System.Text.Json;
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

    [Fact]
    public void Json_KeepsTheKeyAsText()
    {
        var item = new Item(ContentId.Parse("prehistoire.item.flint_knife"), null);

        var json = JsonSerializer.Serialize(item);

        Assert.Equal("""{"Id":"prehistoire.item.flint_knife","MadeFrom":null}""", json);
        Assert.Equal(item, JsonSerializer.Deserialize<Item>(json));
    }

    [Theory]
    [InlineData("\"Invalid.Key\"")]
    [InlineData("\"\"")]
    [InlineData("null")]
    [InlineData("12")]
    [InlineData("{\"Value\":\"common.item\"}")]
    public void Json_RefusesAnInvalidKeyInsteadOfReadingAnEmptyOne(string json)
        => Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ContentId>(json));

    [Fact]
    public void Json_RefusesToWriteAnEmptyKey()
        => Assert.Throws<JsonException>(() => JsonSerializer.Serialize(default(ContentId)));

    private sealed record Item(ContentId Id, ContentId? MadeFrom);
}
