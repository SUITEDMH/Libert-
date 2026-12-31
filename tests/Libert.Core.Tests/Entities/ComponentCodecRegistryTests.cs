using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Core.Tests.Entities;

public sealed class ComponentCodecRegistryTests
{
    [Fact]
    public void Read_AnInvalidCodecResult_IsReturnedAsAFailure()
    {
        var registry = new ComponentCodecRegistry();
        Assert.True(registry.Register(new InvalidCodec()).IsSuccess);
        Assert.True(registry.TryGetByKey(ContentId.Parse("test.component"), out var codec));

        var read = codec.Read("{}");

        Assert.True(read.IsFailure);
        Assert.Equal("entity.codec_invalid_result", read.Error?.Code);
    }

    private sealed class TestComponent : IEntityComponent
    {
    }

    private sealed class InvalidCodec : IComponentCodec<TestComponent>
    {
        public ContentId Key => ContentId.Parse("test.component");

        public string Write(TestComponent component) => "{}";

        public Result<TestComponent> Read(string json) => default;
    }
}
