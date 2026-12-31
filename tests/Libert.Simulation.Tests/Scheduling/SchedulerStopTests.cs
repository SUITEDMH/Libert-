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

    [Fact]
    public async Task Stop_CanBeRetriedOnTheSystemsThatFailed()
    {
        var failing = new FakeSystem("test.failing") { OnStop = () => Result.Failure(FakeSystem.Error("test.stop")) };
        var healthy = new FakeSystem("test.healthy");
        var scheduler = await StartAsync(failing, healthy);
        Assert.True((await scheduler.StopAsync()).IsFailure);

        var stillFailing = await scheduler.StopAsync();
        failing.OnStop = Result.Success;
        var retried = await scheduler.StopAsync();
        var repeated = await scheduler.StopAsync();

        Assert.Equal("test.stop", stillFailing.Error?.Code);
        Assert.True(retried.IsSuccess);
        Assert.True(repeated.IsSuccess);
        Assert.Equal((3, 1), (failing.StopCount, healthy.StopCount));
        Assert.Equal(SystemLifecycleState.Stopped, scheduler.States[failing.Id]);
    }

    [Fact]
    public async Task Stop_ClosesTheSchedulerEvenWhenItFails()
    {
        var failing = new FakeSystem("test.failing") { OnStop = () => Result.Failure(FakeSystem.Error("test.stop")) };
        var scheduler = await StartAsync(failing);

        Assert.True((await scheduler.StopAsync()).IsFailure);

        Assert.Throws<InvalidOperationException>(() => scheduler.Execute(default));
        Assert.Equal("scheduler.registration_closed",
            scheduler.Register(new FakeSystem("test.late")).Error?.Code);
    }

    [Fact]
    public async Task Stop_CancellationBetweenSystems_StopsRemainingWithNeutralToken()
    {
        var first = new FakeSystem("test.a-first");
        var second = new FakeSystem("test.b-second");
        var scheduler = await StartAsync(first, second);
        using var cancellation = new CancellationTokenSource();
        var firstStopToken = cancellation.Token;
        first.OnStopAsync = token =>
        {
            firstStopToken = token;
            return ValueTask.FromResult(Result.Success());
        };
        second.OnStopAsync = _ =>
        {
            cancellation.Cancel();
            return ValueTask.FromResult(Result.Success());
        };

        var result = await scheduler.StopAsync(cancellation.Token);

        Assert.True(result.IsFailure);
        Assert.Equal("scheduler.stop_cancelled", result.Error?.Code);
        Assert.Equal((1, 1), (first.StopCount, second.StopCount));
        Assert.Equal(CancellationToken.None, firstStopToken);
        Assert.Equal(SystemLifecycleState.Stopped, scheduler.States[first.Id]);
        Assert.Equal(SystemLifecycleState.Stopped, scheduler.States[second.Id]);
        Assert.Empty(scheduler.Failures);
    }

    [Fact]
    public async Task Stop_BeforeInitializationClosesTheScheduler()
    {
        var system = new FakeSystem("test.never-started");
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(system).IsSuccess);

        Assert.True((await scheduler.StopAsync()).IsSuccess);

        Assert.Equal("scheduler.invalid_state", (await scheduler.InitializeAsync()).Error?.Code);
        Assert.Equal((0, 0), (system.InitializeCount, system.StopCount));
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
