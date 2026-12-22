using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Systems;

namespace Libert.Simulation.Tests.Scheduling;

public sealed class SchedulerInitializationTests
{
    [Fact]
    public async Task DefaultResult_IsAFailedInitialization()
    {
        var system = new FakeSystem("test.default", isCritical: true)
        {
            OnInitialize = _ => ValueTask.FromResult(default(Result))
        };
        var scheduler = CreateScheduler(system);

        var result = await scheduler.InitializeAsync();

        Assert.True(result.IsFailure);
        Assert.Equal("scheduler.invalid_result", result.Error?.Code);
        Assert.Equal(SystemLifecycleState.Faulted, scheduler.States[system.Id]);
    }

    [Fact]
    public async Task DefaultResult_IsAFailedStop()
    {
        var system = new FakeSystem("test.default") { OnStop = () => default };
        var scheduler = CreateScheduler(system);
        Assert.True((await scheduler.InitializeAsync()).IsSuccess);

        var result = await scheduler.StopAsync();

        Assert.True(result.IsFailure);
        Assert.Equal("scheduler.invalid_result", result.Error?.Code);
        Assert.Equal(SystemLifecycleState.Faulted, scheduler.States[system.Id]);
    }

    private static SimulationScheduler CreateScheduler(params FakeSystem[] systems)
    {
        var scheduler = new SimulationScheduler();
        foreach (var system in systems)
            Assert.True(scheduler.Register(system).IsSuccess);

        return scheduler;
    }
}
