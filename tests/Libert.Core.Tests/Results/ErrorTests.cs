using Libert.Core.Results;

namespace Libert.Core.Tests.Results;

public sealed class ErrorTests
{
    [Fact]
    public void FromException_KeepsMessageTypeAndLocation()
    {
        var error = Error.FromException(
            "test.exception", "Loading failed", ErrorSeverity.Critical, Throw());

        Assert.Equal("test.exception", error.Code);
        Assert.Equal("Loading failed: Expected test exception.", error.Message);
        Assert.Equal(ErrorSeverity.Critical, error.Severity);
        Assert.Contains(nameof(InvalidOperationException), error.Details);
        Assert.Contains(nameof(Throw), error.Details);
    }

    [Fact]
    public void Combine_KeepsEveryError()
    {
        var first = new Error("test.first", "First failure.", ErrorSeverity.Error);
        var second = Error.FromException(
            "test.second", "Second failure", ErrorSeverity.Error, Throw());

        var error = Error.Combine("test.both", "Two failures", ErrorSeverity.Critical, first, second);

        Assert.Equal("test.both", error.Code);
        Assert.Equal(
            "Two failures: [test.first] First failure. [test.second] Second failure: Expected test exception.",
            error.Message);
        Assert.Equal(ErrorSeverity.Critical, error.Severity);
        Assert.Equal($"[test.second] {second.Details}", error.Details);
    }

    [Fact]
    public void Combine_WithoutDetailsHasNone()
    {
        var error = Error.Combine("test.both", "One failure", ErrorSeverity.Error,
            new Error("test.first", "First failure.", ErrorSeverity.Error));

        Assert.Null(error.Details);
    }

    private static InvalidOperationException Throw()
    {
        try
        {
            throw new InvalidOperationException("Expected test exception.");
        }
        catch (InvalidOperationException exception)
        {
            return exception;
        }
    }
}
