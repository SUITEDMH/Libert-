using Libert.Core.Identity;

namespace Libert.Core.Tests.Identity;

public sealed class EntityIdTests
{
    [Fact]
    public void New_ReturnsNonEmptyUniqueIdentifiers()
    {
        var first = EntityId.New();
        var second = EntityId.New();

        Assert.False(first.IsEmpty);
        Assert.False(second.IsEmpty);
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void ValueEquality_IsStable()
    {
        var value = Guid.NewGuid();

        Assert.Equal(new EntityId(value), new EntityId(value));
    }
}
