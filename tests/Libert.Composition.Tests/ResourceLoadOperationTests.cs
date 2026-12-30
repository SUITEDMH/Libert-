using Libert.Composition;
using Libert.Core.Identity;
using Libert.Core.Results;
using Xunit;

namespace Libert.Composition.Tests;

public sealed class ResourceLoadOperationTests
{
    private static readonly ContentId Resource =
        ContentId.Parse("test.resource.rock");

    [Fact]
    public void StartAndComplete_FollowTheLoadingLifecycle()
    {
        var operation = new ResourceLoadOperation(Resource);

        Assert.Equal(ResourceLoadState.Pending, operation.Status);
        Assert.True(operation.Start().IsSuccess);
        Assert.Equal(ResourceLoadState.Loading, operation.Status);
        Assert.True(operation.Complete().IsSuccess);
        Assert.Equal(ResourceLoadState.Loaded, operation.Status);
        Assert.Null(operation.Error);
    }

    [Fact]
    public void Fail_PreservesTheOriginalErrorAndIsTerminal()
    {
        var operation = new ResourceLoadOperation(Resource);
        var error = new Error(
            "resource.test_failure", "Cannot load.", ErrorSeverity.Error);
        Assert.True(operation.Start().IsSuccess);

        Assert.True(operation.Fail(error).IsSuccess);

        Assert.Equal(ResourceLoadState.Failed, operation.Status);
        Assert.Same(error, operation.Error);
        AssertRefused(operation, operation.Complete(), ResourceLoadState.Failed);
        Assert.Same(error, operation.Error);
    }

    [Fact]
    public void Cancel_RejectsALateCompletionWithoutChangingTheState()
    {
        var operation = new ResourceLoadOperation(Resource);
        Assert.True(operation.Start().IsSuccess);
        Assert.True(operation.Cancel().IsSuccess);

        AssertRefused(operation, operation.Complete(), ResourceLoadState.Cancelled);
        AssertRefused(operation, operation.Fail(new Error(
            "resource.late_failure", "Too late.", ErrorSeverity.Error)),
            ResourceLoadState.Cancelled);
        Assert.Null(operation.Error);
    }

    [Theory]
    [InlineData(ResourceLoadState.Loading)]
    [InlineData(ResourceLoadState.Loaded)]
    [InlineData(ResourceLoadState.Failed)]
    [InlineData(ResourceLoadState.Cancelled)]
    public void Start_IsOnlyAllowedFromPending(ResourceLoadState initial)
    {
        var operation = At(initial);

        AssertRefused(operation, operation.Start(), initial);
    }

    [Theory]
    [InlineData(ResourceLoadState.Pending)]
    [InlineData(ResourceLoadState.Loaded)]
    [InlineData(ResourceLoadState.Failed)]
    [InlineData(ResourceLoadState.Cancelled)]
    public void Complete_IsOnlyAllowedFromLoading(ResourceLoadState initial)
    {
        var operation = At(initial);

        AssertRefused(operation, operation.Complete(), initial);
    }

    [Theory]
    [InlineData(ResourceLoadState.Pending)]
    [InlineData(ResourceLoadState.Loaded)]
    [InlineData(ResourceLoadState.Failed)]
    [InlineData(ResourceLoadState.Cancelled)]
    public void Fail_IsOnlyAllowedFromLoading(ResourceLoadState initial)
    {
        var operation = At(initial);

        AssertRefused(operation, operation.Fail(new Error(
            "resource.invalid_failure", "Invalid transition.", ErrorSeverity.Error)),
            initial);
    }

    [Theory]
    [InlineData(ResourceLoadState.Loaded)]
    [InlineData(ResourceLoadState.Failed)]
    [InlineData(ResourceLoadState.Cancelled)]
    public void Cancel_IsOnlyAllowedBeforeCompletion(ResourceLoadState initial)
    {
        var operation = At(initial);

        AssertRefused(operation, operation.Cancel(), initial);
    }

    [Fact]
    public void InvalidResourceAndNullError_AreRefusedExplicitly()
    {
        Assert.Throws<ArgumentException>(() => new ResourceLoadOperation(default));
        var operation = new ResourceLoadOperation(Resource);
        Assert.True(operation.Start().IsSuccess);
        Assert.Throws<ArgumentNullException>(() => operation.Fail(null!));
        Assert.Equal(ResourceLoadState.Loading, operation.Status);
    }

    private static ResourceLoadOperation At(ResourceLoadState initial)
    {
        var operation = new ResourceLoadOperation(Resource);
        switch (initial)
        {
            case ResourceLoadState.Pending:
                return operation;
            case ResourceLoadState.Loading:
                Assert.True(operation.Start().IsSuccess);
                return operation;
            case ResourceLoadState.Loaded:
                Assert.True(operation.Start().IsSuccess);
                Assert.True(operation.Complete().IsSuccess);
                return operation;
            case ResourceLoadState.Failed:
                Assert.True(operation.Start().IsSuccess);
                Assert.True(operation.Fail(new Error(
                    "resource.test_failure", "Failed.", ErrorSeverity.Error)).IsSuccess);
                return operation;
            case ResourceLoadState.Cancelled:
                Assert.True(operation.Cancel().IsSuccess);
                return operation;
            default:
                throw new ArgumentOutOfRangeException(nameof(initial));
        }
    }

    private static void AssertRefused(
        ResourceLoadOperation operation,
        Result result,
        ResourceLoadState expected)
    {
        Assert.True(result.IsFailure);
        Assert.Equal("resource_load_invalid_transition", result.Error?.Code);
        Assert.Equal(expected, operation.Status);
    }
}
