using System.Collections.Immutable;
using Libert.Composition;
using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;

namespace Libert.Composition.Tests;

/// <summary>
/// The lifecycle of a system is part of what a save promises: a session saved
/// while a module was faulted or disabled must come back in that state, not
/// with the module alive again. These tests pin the payload side of it, and the
/// compatibility rule: a payload written before the field existed still reads.
/// </summary>
public sealed class CapturePayloadLifecycleTests
{
    [Fact]
    public void ALifecycleRoundTrips()
    {
        var capture = CaptureWith(
            Entry("test.faulted", SystemLifecycleState.Faulted),
            Entry("test.disabled", SystemLifecycleState.Disabled),
            Entry("test.active", SystemLifecycleState.Active));

        var restored = SessionCapturePayload.FromJson(
            SessionCapturePayload.ToJson(capture));

        Assert.True(restored.IsSuccess, $"{restored.Error?.Code}");
        Assert.Equal(
            [
                SystemLifecycleState.Faulted,
                SystemLifecycleState.Disabled,
                SystemLifecycleState.Active
            ],
            restored.Value.Systems.Select(system => system.Lifecycle).ToArray());
    }

    [Fact]
    public void APayloadWrittenWithoutALifecycle_StillReads()
    {
        // The field is additive: a save written before it existed must load,
        // and must be read as "the payload says nothing", not as "active".
        var payload = SessionCapturePayload
            .ToJson(CaptureWith(Entry("test.counter", null)))
            .Replace(",\"lifecycle\":null", string.Empty);

        var restored = SessionCapturePayload.FromJson(payload);

        Assert.True(restored.IsSuccess, $"{restored.Error?.Code}");
        Assert.Null(Assert.Single(restored.Value.Systems).Lifecycle);
    }

    [Fact]
    public void ALifecycleThatCannotBeSaved_IsRefused()
    {
        // Stopped is a defined lifecycle, but a capture is taken between two
        // ticks of a running session: it can never hold it.
        var payload = SessionCapturePayload
            .ToJson(CaptureWith(Entry("test.counter", SystemLifecycleState.Active)))
            .Replace("\"lifecycle\":\"Active\"", "\"lifecycle\":\"Stopped\"");

        var refused = SessionCapturePayload.FromJson(payload);

        Assert.True(refused.IsFailure);
        Assert.Equal("composition.invalid_capture_payload", refused.Error!.Code);
    }

    [Fact]
    public void AnUnknownLifecycle_IsRefused()
    {
        var payload = SessionCapturePayload
            .ToJson(CaptureWith(Entry("test.counter", SystemLifecycleState.Active)))
            .Replace("\"lifecycle\":\"Active\"", "\"lifecycle\":\"Dormant\"");

        var refused = SessionCapturePayload.FromJson(payload);

        Assert.True(refused.IsFailure);
        Assert.Equal("composition.invalid_capture_payload", refused.Error!.Code);
    }

    private static SystemStateCapture Entry(
        string id, SystemLifecycleState? lifecycle)
        => new(ContentId.Parse(id), 1, "{\"value\":1}", null, null)
        {
            Lifecycle = lifecycle
        };

    private static SessionCapture CaptureWith(params SystemStateCapture[] systems)
        => new(SessionId.New(), SnapshotKind.Manual, SessionState.Running,
            new SimulationInstant(2 * TimeSpan.TicksPerSecond), 1,
            new SimulationDuration(TimeSpan.TicksPerSecond), SimulationSpeed.Normal,
            new SimulationDuration(TimeSpan.TicksPerSecond / 2), 0.25m)
        {
            Systems = ImmutableArray.Create(systems)
        };
}
