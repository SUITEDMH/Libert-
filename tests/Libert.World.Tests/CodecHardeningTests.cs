namespace Libert.World.Tests;

public sealed class CodecHardeningTests
{
    private const string ValidZone =
        "{\"name\":\"Z\",\"minX\":0,\"minY\":0,\"maxX\":1,\"maxY\":1,\"parent\":null,\"blocksMovement\":false,\"terrain\":\"Plain\",\"worldUnitsPerCell\":1}";

    private const string ValidRegion =
        "{\"name\":\"base\",\"minX\":0,\"minY\":0,\"maxX\":10,\"maxY\":10,\"parent\":null,\"zones\":[],\"simulation\":{\"lastCompletedInstantTicks\":0,\"randomState\":0}}";

    [Theory]
    [InlineData("{\"name\":\"Z\",\"minX\":0,\"minY\":0,\"maxX\":1,\"maxY\":1,\"parent\":null,\"blocksMovement\":false,\"terrain\":\"Plain\",\"worldUnitsPerCell\":1,\"extra\":1}")]
    [InlineData("{\"name\":\"Z\",\"minX\":0,\"minY\":0,\"maxX\":1,\"maxY\":1,\"parent\":null,\"blocksMovement\":false,\"blocksMovement\":true,\"terrain\":\"Plain\",\"worldUnitsPerCell\":1}")]
    public void Zone_ReadRefusesUnknownOrDuplicateFields(string json)
        => Assert.True(new ZoneCodec().Read(json).IsFailure, json);

    [Theory]
    [InlineData("{\"name\":\"base\",\"minX\":0,\"minY\":0,\"maxX\":10,\"maxY\":10,\"parent\":null,\"zones\":[],\"simulation\":{\"lastCompletedInstantTicks\":0,\"randomState\":0},\"extra\":1}")]
    [InlineData("{\"name\":\"base\",\"minX\":0,\"minY\":0,\"maxX\":10,\"maxY\":10,\"parent\":null,\"zones\":[],\"simulation\":{\"lastCompletedInstantTicks\":0,\"randomState\":0,\"extra\":1}}")]
    [InlineData("{\"name\":\"base\",\"minX\":0,\"minY\":0,\"maxX\":10,\"maxY\":10,\"parent\":null,\"zones\":[],\"simulation\":{\"lastCompletedInstantTicks\":0,\"randomState\":0,\"randomState\":1}}")]
    public void Region_ReadRefusesUnknownOrDuplicateFieldsAtEveryLevel(string json)
        => Assert.True(new WorldRegionCodec().Read(json).IsFailure, json);

    [Fact]
    public void ZoneAndRegion_RoundTripsRemainValid()
    {
        Assert.True(new ZoneCodec().Read(ValidZone).IsSuccess);
        Assert.True(new WorldRegionCodec().Read(ValidRegion).IsSuccess);
    }
}
