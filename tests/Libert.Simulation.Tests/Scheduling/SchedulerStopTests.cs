using Libert.Core.Results;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Systems;

namespace Libert.Simulation.Tests.Scheduling;

public sealed class SchedulerStopTests
{
    [Fact]
    public async Task Stop_ReportsEveryFailureAndStillStopsTheOthers()
    {
        var failing = new FakeSystem("test.a-failing") { OnStop = () => Result.Failure(FakeSystem.Error("test.a")) };
        var healthy = new FakeSystem("test.b-healthy");
        var throwing = new FakeSystem("test.c-throwing") { OnStop = () => throw new InvalidOperationException("Boom.") };
        var scheduler = await StartAsync(failing, healthy, throwing);

        var result = await scheduler.StopAsync();

        Assert.True(result.IsFailure);
        Assert.Equal("scheduler.stop_failed", result.Error?.Code);
        Assert.Contains("[test.a] Message of test.a.", result.Error?.Message);
        Assert.Contains("[scheduler.stop_exception]", result.Error?.Message);
        Assert.Contains("test.c-throwing", result.Error?.Message);
        Assert.Contains(nameof(InvalidOperationException), result.Error?.Details);
        Assert.Equal(SystemLifecycleState.Stopped, scheduler.States[healthy.Id]);
    }

    [Fact]
    public async Task Stop_ReturnsASingleFailureUnchanged()
    {
        var failure = FakeSystem.Error("test.only");
        var scheduler = await StartAsync(
            new FakeSystem("test.failing") { OnStop = () => Result.Failure(failure) },
            new FakeSystem("test.healthy"));

        var result = await scheduler.StopAsync();

        Assert.Equal(failure, result.Error);
    }

    private static async Task<SimulationScheduler> StartAsync(params FakeSystem[] systems)
    {
        var scheduler = new SimulationScheduler();
        foreach (var system in systems)
            Assert.True(scheduler.Register(system).IsSuccess);

        Assert.True((await scheduler.InitializeAsync()).IsSuccess);
        return scheduler;
    }
}
