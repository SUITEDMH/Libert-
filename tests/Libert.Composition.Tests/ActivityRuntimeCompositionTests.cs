using System.Collections.Immutable;
using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;

namespace Libert.Composition.Tests;

public sealed class ActivityRuntimeCompositionTests
{
    [Fact]
    public void CapturePolicy_KeepsModernCapturesWithoutRetrofittingTheRuntime()
    {
        var legacy = Capture(contentVersions: null);
        var modern = Capture(contentVersions: ImmutableDictionary<ContentId, int>.Empty);
        var current = modern with
        {
            Systems =
            [
                new SystemStateCapture(
                    ContentId.Parse(ActivityRuntimeComposition.SystemId),
                    1, null, null, null)
            ]
        };

        Assert.True(ActivityRuntimeComposition.ShouldRegisterForCapture(null));
        Assert.True(ActivityRuntimeComposition.ShouldRegisterForCapture(legacy));
        Assert.False(ActivityRuntimeComposition.ShouldRegisterForCapture(modern));
        Assert.True(ActivityRuntimeComposition.ShouldRegisterForCapture(current));
    }

    [Fact]
    public void HostDelay_IsExactlyOneSimulatedSecond()
    {
        Assert.Equal(TimeSpan.TicksPerSecond,
            ActivityRuntimeComposition.DefaultDelay.Ticks);
    }

    private static SessionCapture Capture(
        ImmutableDictionary<ContentId, int>? contentVersions)
        => new(
            SessionId.New(), SnapshotKind.Manual, SessionState.Running,
            SimulationInstant.Zero, null, new SimulationDuration(1),
            SimulationSpeed.Normal, SimulationDuration.Zero, 0)
        {
            Systems = [],
            ContentVersions = contentVersions
        };
}
