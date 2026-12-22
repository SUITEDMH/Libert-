using Libert.Core.Results;
using Libert.Simulation.Systems;

namespace Libert.Simulation.Tests.Systems;

public sealed class SystemExecutionResultTests
{
    [Fact]
    public void CompletedAndSkipped_HaveNoError()
    {
        Assert.Null(SystemExecutionResult.Completed().Error);
        Assert.Null(SystemExecutionResult.Skipped().Error);
    }

    [Fact]
    public void Failed_RequiresAndRetainsError()
    {
        var error = new Error("simulation.failed", "System failed.", ErrorSeverity.Error);
        var result = SystemExecutionResult.Failed(error);

        Assert.Equal(SystemExecutionStatus.Failed, result.Status);
        Assert.Same(error, result.Error);
    }
}
