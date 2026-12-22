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

    [Fact]
    public async Task Exception_KeepsItsTypeAndLocation()
    {
        var system = new FakeSystem("test.throwing", isCritical: true)
        {
            OnInitialize = _ => throw new InvalidOperationException("Boom.")
        };
        var scheduler = CreateScheduler(system);

        var error = (await scheduler.InitializeAsync()).Error;

        Assert.Equal("scheduler.initialization_exception", error?.Code);
        Assert.Contains("test.throwing", error?.Message);
        Assert.Contains("Boom.", error?.Message);
        Assert.Contains(nameof(InvalidOperationException), error?.Details);
        Assert.Contains(nameof(SchedulerInitializationTests), error?.Details);
    }

    [Fact]
    public async Task SecondaryFailure_IsIsolatedWithTheSystemsThatNeedIt()
    {
        var failure = FakeSystem.Error("test.weather_failure");
        var weather = new FakeSystem("test.a-weather") { OnInitialize = _ => ValueTask.FromResult(Result.Failure(failure)) };
        var crops = new FakeSystem("test.b-crops", dependencies: "test.a-weather");
        var market = new FakeSystem("test.c-market", dependencies: "test.b-crops");
        var lineage = new FakeSystem("test.d-lineage", isCritical: true);
        var scheduler = CreateScheduler(weather, crops, market, lineage);

        Assert.True((await scheduler.InitializeAsync()).IsSuccess);
        var records = scheduler.Execute(Tick(0));
        Assert.True((await scheduler.StopAsync()).IsSuccess);

        Assert.Equal([lineage.Id], records.Select(record => record.SystemId));
        Assert.Equal((1, 0, 1), (weather.InitializeCount, weather.Contexts.Count, weather.StopCount));
        Assert.Equal((0, 0, 0), (crops.InitializeCount, crops.Contexts.Count, crops.StopCount));
        Assert.Equal((0, 0, 0), (market.InitializeCount, market.Contexts.Count, market.StopCount));
        Assert.Equal((1, 1, 1), (lineage.InitializeCount, lineage.Contexts.Count, lineage.StopCount));
        Assert.Equal(SystemLifecycleState.Disabled, scheduler.States[crops.Id]);
        Assert.Equal(SystemLifecycleState.Disabled, scheduler.States[market.Id]);
        Assert.Equal(3, scheduler.Failures.Count);
        Assert.Equal(failure, scheduler.Failures[weather.Id]);
        Assert.Equal("scheduler.dependency_lost", scheduler.Failures[crops.Id].Code);
        Assert.Equal(ErrorSeverity.Error, scheduler.Failures[crops.Id].Severity);
        Assert.Contains(failure.Message, scheduler.Failures[market.Id].Message);
    }

    [Fact]
    public async Task SecondaryFailure_ThatACriticalSystemNeeds_IsAFailure()
    {
        var weather = new FakeSystem("test.a-weather")
        {
            OnInitialize = _ => ValueTask.FromResult(Result.Failure(FakeSystem.Error("test.weather_failure")))
        };
        var survival = new FakeSystem("test.b-survival", isCritical: true, dependencies: "test.a-weather");
        var scheduler = CreateScheduler(weather, survival);

        var result = await scheduler.InitializeAsync();

        Assert.True(result.IsFailure);
        Assert.Equal("scheduler.critical_dependency_lost", result.Error?.Code);
        Assert.Equal(ErrorSeverity.Critical, result.Error?.Severity);
        Assert.Contains("[test.weather_failure]", result.Error?.Message);
        Assert.Equal(0, survival.InitializeCount);
    }

    [Fact]
    public async Task CriticalFailure_EndsTheInitialization()
    {
        var failure = FakeSystem.Error("test.failure");
        var critical = new FakeSystem("test.a-critical", isCritical: true)
        {
            OnInitialize = _ => ValueTask.FromResult(Result.Failure(failure))
        };
        var following = new FakeSystem("test.b-following");
        var scheduler = CreateScheduler(critical, following);

        var result = await scheduler.InitializeAsync();
        await scheduler.StopAsync();

        Assert.Equal(failure, result.Error);
        Assert.Equal((0, 0), (following.InitializeCount, following.StopCount));
        Assert.Throws<InvalidOperationException>(() => scheduler.Execute(Tick(0)));
    }

    [Fact]
    public async Task Cancellation_IsNotAFailureAndTheInterruptedSystemIsStopped()
    {
        using var cancellation = new CancellationTokenSource();
        var ready = new FakeSystem("test.a-ready", isCritical: true);
        var interrupted = new FakeSystem("test.b-interrupted", isCritical: true)
        {
            OnInitialize = async token =>
            {
                await cancellation.CancelAsync();
                await Task.Delay(Timeout.Infinite, token);
                return Result.Success();
            }
        };
        var following = new FakeSystem("test.c-following");
        var scheduler = CreateScheduler(ready, interrupted, following);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await scheduler.InitializeAsync(cancellation.Token));

        Assert.Empty(scheduler.Failures);
        Assert.NotEqual(SystemLifecycleState.Faulted, scheduler.States[interrupted.Id]);
        Assert.True((await scheduler.StopAsync()).IsSuccess);
        Assert.Equal((1, 1, 0), (ready.StopCount, interrupted.StopCount, following.StopCount));
        Assert.Equal(SystemLifecycleState.Stopped, scheduler.States[interrupted.Id]);
    }

    [Fact]
    public async Task CancellationIgnoredByASystem_StillPreventsTheNextOnesFromStarting()
    {
        using var cancellation = new CancellationTokenSource();
        var first = new FakeSystem("test.a-first")
        {
            OnInitialize = _ =>
            {
                cancellation.Cancel();
                return ValueTask.FromResult(Result.Success());
            }
        };
        var second = new FakeSystem("test.b-second");
        var scheduler = CreateScheduler(first, second);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await scheduler.InitializeAsync(cancellation.Token));

        Assert.Equal((1, 0), (first.InitializeCount, second.InitializeCount));
    }

    [Fact]
    public async Task TimeoutOfASystem_IsAFailureAndNotACancellation()
    {
        var system = new FakeSystem("test.timeout", isCritical: true)
        {
            OnInitialize = _ => throw new TaskCanceledException("Too long.")
        };
        var scheduler = CreateScheduler(system);

        var result = await scheduler.InitializeAsync();

        Assert.Equal("scheduler.initialization_exception", result.Error?.Code);
        Assert.Equal(SystemLifecycleState.Faulted, scheduler.States[system.Id]);
    }

    [Fact]
    public async Task Registration_IsClosedDuringAndAfterAFailedInitialization()
    {
        SimulationScheduler? scheduler = null;
        Result during = default;
        var system = new FakeSystem("test.failing", isCritical: true)
        {
            OnInitialize = _ =>
            {
                during = scheduler!.Register(new FakeSystem("test.during"));
                return ValueTask.FromResult(Result.Failure(FakeSystem.Error("test.failure")));
            }
        };
        scheduler = CreateScheduler(system);

        Assert.True((await scheduler.InitializeAsync()).IsFailure);
        var after = scheduler.Register(new FakeSystem("test.after"));

        Assert.Equal("scheduler.registration_closed", during.Error?.Code);
        Assert.Equal("scheduler.registration_closed", after.Error?.Code);
        Assert.Single(scheduler.States);
    }

    [Fact]
    public async Task DependencyCycle_IsRefusedBeforeAnySystemStarts()
    {
        var first = new FakeSystem("test.a-first", dependencies: "test.b-second");
        var second = new FakeSystem("test.b-second", dependencies: "test.a-first");
        var independent = new FakeSystem("test.c-independent");
        var scheduler = CreateScheduler(first, second, independent);

        var result = await scheduler.InitializeAsync();

        Assert.Equal("scheduler.dependency_cycle", result.Error?.Code);
        Assert.Equal(0, independent.InitializeCount);
    }

    private static SimulationStepContext Tick(long index)
        => new(SessionId.New(), index, new SimulationInstant(index), new SimulationDuration(1));

    private static SimulationScheduler CreateScheduler(params FakeSystem[] systems)
    {
        var scheduler = new SimulationScheduler();
        foreach (var system in systems)
            Assert.True(scheduler.Register(system).IsSuccess);

        return scheduler;
    }
}
