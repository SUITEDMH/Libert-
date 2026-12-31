using System.Collections.Immutable;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Systems;

namespace Libert.Simulation.Tests.Scheduling;

public sealed class SchedulerStateRestoreTests
{
    [Fact]
    public void Capture_BeforeInitialize_IsRefused()
    {
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(new FakeSystem("test.a")).IsSuccess);

        var capture = scheduler.CaptureSystemStates();

        Assert.True(capture.IsFailure);
        Assert.Equal("scheduler.invalid_state", capture.Error?.Code);
    }

    [Fact]
    public async Task Capture_ListsEveryStartedSystemInExecutionOrder()
    {
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(new FakeSystem("test.b")).IsSuccess);
        Assert.True(scheduler.Register(new FakeSystem("test.a")).IsSuccess);
        Assert.True((await scheduler.InitializeAsync()).IsSuccess);

        var capture = scheduler.CaptureSystemStates();

        Assert.True(capture.IsSuccess);
        Assert.Equal(["test.a", "test.b"],
            capture.Value.Select(entry => entry.SystemId.Value));
        Assert.All(capture.Value, entry =>
        {
            Assert.Equal(1, entry.ContractVersion);
            Assert.Null(entry.State);
            Assert.Null(entry.NextDue);
            Assert.Null(entry.HandledUntil);
        });
    }

    [Fact]
    public async Task Capture_KeepsTheStateOfAStatefulSystem()
    {
        var scheduler = new SimulationScheduler();
        var system = new StatefulSystem("test.stateful")
        {
            StateToCapture = "{\"count\":3}"
        };
        Assert.True(scheduler.Register(system).IsSuccess);
        Assert.True((await scheduler.InitializeAsync()).IsSuccess);

        var capture = scheduler.CaptureSystemStates();

        Assert.True(capture.IsSuccess);
        Assert.Equal("{\"count\":3}", Assert.Single(capture.Value).State);
    }

    [Fact]
    public async Task Capture_WhenTheStateCannotBeRead_RefusesTheCapture()
    {
        var scheduler = new SimulationScheduler();
        var system = new StatefulSystem("test.stateful")
        {
            ThrowWhileCapturing = true
        };
        Assert.True(scheduler.Register(system).IsSuccess);
        Assert.True((await scheduler.InitializeAsync()).IsSuccess);

        var capture = scheduler.CaptureSystemStates();

        Assert.True(capture.IsFailure);
        Assert.Equal("scheduler.capture_state_failed", capture.Error?.Code);
    }

    [Fact]
    public async Task Restore_GivesBackTheSchedulingAndStateOfACapture()
    {
        var sourceStateful = new StatefulSystem("test.stateful")
        {
            StateToCapture = "{\"count\":3}"
        };
        var source = await InitializedSchedulerAsync(
            new FakeSystem("test.periodic",
                interval: new SimulationDuration(2 * TimeSpan.TicksPerSecond)),
            sourceStateful);

        // One tick: the periodic system becomes due again in two seconds, and the
        // stateful one has run once so that it has a state to hand back.
        Assert.Equal(2, source.Execute(Context(0, Seconds(0))).Count);

        var capture = source.CaptureSystemStates();
        Assert.True(capture.IsSuccess);

        var targetStateful = new StatefulSystem("test.stateful");
        var target = await InitializedSchedulerAsync(
            new FakeSystem("test.periodic",
                interval: new SimulationDuration(2 * TimeSpan.TicksPerSecond)),
            targetStateful);
        Assert.True((target.RestoreSystemStates(capture.Value, Seconds(1))).IsSuccess);

        Assert.Equal("{\"count\":3}", targetStateful.RestoredState);

        var recapture = target.CaptureSystemStates();
        Assert.True(recapture.IsSuccess);
        Assert.Equal(capture.Value.ToArray(), recapture.Value.ToArray());
    }

    [Fact]
    public async Task Restore_KeepsThePlannedPaceOfAPeriodicSystem()
    {
        var source = await InitializedSchedulerAsync(new FakeSystem("test.periodic",
            interval: new SimulationDuration(3 * TimeSpan.TicksPerSecond)));
        Assert.Single(source.Execute(Context(0, Seconds(0))));
        var capture = source.CaptureSystemStates();
        Assert.True(capture.IsSuccess);

        var targetSystem = new FakeSystem("test.periodic",
            interval: new SimulationDuration(3 * TimeSpan.TicksPerSecond));
        var target = await InitializedSchedulerAsync(targetSystem);
        Assert.True((target.RestoreSystemStates(capture.Value, Seconds(1))).IsSuccess);

        Assert.Empty(target.Execute(Context(1, Seconds(1))));
        Assert.Empty(target.Execute(Context(2, Seconds(2))));

        var record = Assert.Single(target.Execute(Context(3, Seconds(3))));
        Assert.Equal("test.periodic", record.SystemId.Value);
        var executed = Assert.Single(targetSystem.Contexts);
        Assert.Equal(Seconds(3), executed.Instant);
        Assert.Equal(new SimulationDuration(3 * TimeSpan.TicksPerSecond), executed.Delta);
    }

    [Fact]
    public void Restore_BeforeInitialize_IsRefused()
    {
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(new FakeSystem("test.a")).IsSuccess);

        var result = scheduler.RestoreSystemStates([], SimulationInstant.Zero);

        Assert.True(result.IsFailure);
        Assert.Equal("scheduler.invalid_state", result.Error?.Code);
    }

    [Fact]
    public async Task Restore_AnUnknownSystemInTheCapture_IsRefused()
    {
        var scheduler = await InitializedSchedulerAsync("test.a");

        var result = scheduler.RestoreSystemStates(
            [Entry("test.a"), Entry("test.extra")], Seconds(0));

        Assert.True(result.IsFailure);
        Assert.Equal("scheduler.restore_unknown_system", result.Error?.Code);
    }

    [Fact]
    public async Task Restore_AMissingSystemFromTheCapture_IsRefused()
    {
        var scheduler = await InitializedSchedulerAsync("test.a", "test.b");

        var result = scheduler.RestoreSystemStates([Entry("test.a")], Seconds(0));

        Assert.True(result.IsFailure);
        Assert.Equal("scheduler.restore_missing_system", result.Error?.Code);
    }

    [Fact]
    public async Task Restore_TheSameSystemTwice_IsRefused()
    {
        var scheduler = await InitializedSchedulerAsync("test.a");

        var result = scheduler.RestoreSystemStates(
            [Entry("test.a"), Entry("test.a")], Seconds(0));

        Assert.True(result.IsFailure);
        Assert.Equal("scheduler.restore_duplicate_system", result.Error?.Code);
    }

    [Fact]
    public async Task Restore_ADifferentContractVersion_IsRefused()
    {
        var scheduler = await InitializedSchedulerAsync("test.a");

        var result = scheduler.RestoreSystemStates(
            [Entry("test.a", contractVersion: 2)], Seconds(0));

        Assert.True(result.IsFailure);
        Assert.Equal("scheduler.restore_version_mismatch", result.Error?.Code);
    }

    [Fact]
    public async Task Restore_AStateForASystemThatKeepsNone_IsRefused()
    {
        var scheduler = await InitializedSchedulerAsync("test.a");

        var result = scheduler.RestoreSystemStates(
            [Entry("test.a", state: "{\"count\":1}")], Seconds(0));

        Assert.True(result.IsFailure);
        Assert.Equal("scheduler.restore_state_unsupported", result.Error?.Code);
    }

    [Fact]
    public async Task Restore_AnOutOfRangeEntry_IsRefused()
    {
        var scheduler = await InitializedSchedulerAsync("test.a");

        var result = scheduler.RestoreSystemStates(
            [Entry("test.a", contractVersion: 0)], Seconds(0));

        Assert.True(result.IsFailure);
        Assert.Equal("scheduler.restore_invalid_capture", result.Error?.Code);
    }

    [Fact]
    public async Task Restore_ANullCapture_IsRefused()
    {
        var scheduler = await InitializedSchedulerAsync("test.a");

        Assert.Throws<ArgumentNullException>(() =>
            scheduler.RestoreSystemStates(null!, Seconds(0)));
    }

    [Fact]
    public async Task Restore_ADefaultCaptureList_IsRefused()
    {
        var scheduler = await InitializedSchedulerAsync("test.a");

        var result = scheduler.RestoreSystemStates(
            default(ImmutableArray<SystemStateCapture>), Seconds(0));

        Assert.True(result.IsFailure);
        Assert.Equal("scheduler.restore_invalid_capture", result.Error?.Code);
    }

    [Fact]
    public async Task Restore_ANullEntry_IsRefused()
    {
        var scheduler = await InitializedSchedulerAsync("test.a");

        var result = scheduler.RestoreSystemStates(
            new SystemStateCapture[] { null! }, Seconds(0));

        Assert.True(result.IsFailure);
        Assert.Equal("scheduler.restore_invalid_capture", result.Error?.Code);
    }

    [Fact]
    public async Task Restore_AHandledUntilAfterTheTickEnd_IsRefusedWithoutConsumingRestore()
    {
        var scheduler = await InitializedSchedulerAsync("test.a");

        var refused = scheduler.RestoreSystemStates(
            [Entry("test.a", handledUntil: Seconds(2))], Seconds(1));

        Assert.True(refused.IsFailure);
        Assert.Equal("scheduler.restore_invalid_capture", refused.Error?.Code);
        Assert.True(scheduler.RestoreSystemStates([Entry("test.a")], Seconds(1)).IsSuccess);
    }

    [Fact]
    public async Task Restore_AfterExecution_IsRefusedWithoutRewinding()
    {
        var scheduler = await InitializedSchedulerAsync("test.a");
        scheduler.Execute(Context(0, Seconds(1)));

        var refused = scheduler.RestoreSystemStates([Entry("test.a")], Seconds(0));

        Assert.True(refused.IsFailure);
        Assert.Equal("scheduler.invalid_state", refused.Error?.Code);
        Assert.Single(scheduler.Execute(Context(1, Seconds(2))));
    }

    [Fact]
    public async Task Restore_AnInvalidSystemResult_IsRefusedWithoutConsumingRestore()
    {
        var system = new StatefulSystem("test.stateful") { InvalidRestoreResult = true };
        var scheduler = await InitializedSchedulerAsync(system);

        var refused = scheduler.RestoreSystemStates(
            [Entry("test.stateful", state: "{\"count\":1}")], Seconds(0));

        Assert.True(refused.IsFailure);
        Assert.Equal("scheduler.invalid_result", refused.Error?.Code);

        system.InvalidRestoreResult = false;
        Assert.True(scheduler.RestoreSystemStates(
            [Entry("test.stateful", state: "{\"count\":1}")], Seconds(0)).IsSuccess);
    }

    [Fact]
    public async Task Restore_AThrowingSystem_IsReturnedAsAResult()
    {
        var system = new StatefulSystem("test.stateful") { ThrowWhileRestoring = true };
        var scheduler = await InitializedSchedulerAsync(system);

        var result = scheduler.RestoreSystemStates(
            [Entry("test.stateful", state: "{\"count\":1}")], Seconds(0));

        Assert.True(result.IsFailure);
        Assert.Equal("scheduler.restore_state_failed", result.Error?.Code);
        Assert.Contains(nameof(InvalidOperationException), result.Error?.Details);
    }

    [Fact]
    public async Task Restore_Twice_IsRefused()
    {
        var scheduler = await InitializedSchedulerAsync("test.a");
        Assert.True((scheduler.RestoreSystemStates([Entry("test.a")], Seconds(0)))
            .IsSuccess);

        var result = scheduler.RestoreSystemStates([Entry("test.a")], Seconds(0));

        Assert.True(result.IsFailure);
        Assert.Equal("scheduler.already_restored", result.Error?.Code);
    }

    private static SimulationStepContext Context(long tickIndex, SimulationInstant instant)
        => new(SessionId.New(), tickIndex, instant,
            new SimulationDuration(TimeSpan.TicksPerSecond));

    private static SimulationInstant Seconds(long seconds)
        => new(seconds * TimeSpan.TicksPerSecond);

    private static SystemStateCapture Entry(
        string id,
        int contractVersion = 1,
        string? state = null,
        SimulationInstant? nextDue = null,
        SimulationInstant? handledUntil = null)
        => new(ContentId.Parse(id), contractVersion, state, nextDue, handledUntil);

    private static async Task<SimulationScheduler> InitializedSchedulerAsync(
        params ISimulationSystem[] systems)
    {
        var scheduler = new SimulationScheduler();
        foreach (var system in systems)
            Assert.True(scheduler.Register(system).IsSuccess);
        Assert.True((await scheduler.InitializeAsync()).IsSuccess);
        return scheduler;
    }

    private static async Task<SimulationScheduler> InitializedSchedulerAsync(
        params string[] systemIds)
    {
        var scheduler = new SimulationScheduler();
        foreach (var id in systemIds)
            Assert.True(scheduler.Register(new FakeSystem(id)).IsSuccess);
        Assert.True((await scheduler.InitializeAsync()).IsSuccess);
        return scheduler;
    }

    /// <summary>System that keeps a JSON state across a save and a restore.</summary>
    private sealed class StatefulSystem(
        string id, int contractVersion = 1) : ISimulationSystem, IStatefulSimulationSystem
    {
        public SystemDescriptor Descriptor { get; } = new(
            ContentId.Parse(id), contractVersion, SimulationPhase.ScheduledSystems,
            SystemPriority.Normal, SimulationDuration.Zero);

        public string? StateToCapture { get; set; }
        public bool ThrowWhileCapturing { get; set; }
        public bool InvalidRestoreResult { get; set; }
        public bool ThrowWhileRestoring { get; set; }
        public string? RestoredState { get; private set; }

        public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(Result.Success());

        public SystemExecutionResult Execute(in SimulationStepContext context)
            => SystemExecutionResult.Completed();

        public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(Result.Success());

        public string? CaptureState()
        {
            if (ThrowWhileCapturing)
                throw new InvalidOperationException("Broken.");
            return StateToCapture;
        }

        public Result RestoreState(string? state)
        {
            if (ThrowWhileRestoring)
                throw new InvalidOperationException("Broken restore.");

            RestoredState = state;
            StateToCapture = state;
            return InvalidRestoreResult ? default : Result.Success();
        }
    }
}
