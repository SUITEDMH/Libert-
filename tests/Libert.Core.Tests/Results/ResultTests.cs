using Libert.Core.Results;

namespace Libert.Core.Tests.Results;

public sealed class ResultTests
{
    [Fact]
    public void Success_HasSuccessState()
    {
        var result = Result.Success();

        Assert.True(result.IsSuccess);
        Assert.Null(result.Error);
    }

    [Fact]
    public void Failure_RequiresError()
    {
        var error = new Error("test.failure", "Expected failure", ErrorSeverity.Error);
        var result = Result.Failure(error);

        Assert.True(result.IsFailure);
        Assert.Same(error, result.Error);
    }

    [Fact]
    public void GenericSuccess_ExposesValue()
    {
        var result = Result<int>.Success(42);

        Assert.True(result.IsSuccess);
        Assert.Equal(42, result.Value);
    }

    [Fact]
    public void GenericFailure_HasNoValue()
    {
        var result = Result<int>.Failure(
            new Error("test.failure", "Expected failure", ErrorSeverity.Error));

        Assert.Throws<InvalidOperationException>(() => _ = result.Value);
    }

    [Fact]
    public void DefaultResult_IsInvalid()
    {
        var result = default(Result<int>);

        Assert.Equal(ResultState.Invalid, result.State);
        Assert.False(result.IsSuccess);
        Assert.Throws<InvalidOperationException>(() => _ = result.Value);
    }
}
