using System.Text.Json.Nodes;
using Libert.Composition;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Simulation.Entities;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Time;

namespace Libert.Composition.Tests;

public sealed class NpcCaptureProvenanceTests
{
    [Fact]
    public async Task LegacyCapture_RemainsUnmarkedThroughPayloadSaveAndRestore()
    {
        var sourceWriter = new RecordingWriter();
        var source = BuildCoordinator(SessionId.New(), sourceWriter, out _);
        Assert.True((await source.InitializeAsync()).IsSuccess);

        // Both capture entry points mark a newly created session, even when the
        // host has not registered the optional NPC objective system.
        var fresh = source.CaptureNow();
        Assert.True(fresh.IsSuccess, fresh.Error?.Message);
        Assert.Equal(SessionCapture.CurrentNpcSimulationVersion,
            fresh.Value.NpcSimulationVersion);
        Assert.True((await source.SaveAsync()).IsSuccess);
        Assert.Equal(SessionCapture.CurrentNpcSimulationVersion,
            sourceWriter.Last!.NpcSimulationVersion);

        // Recreate the shape of an old payload explicitly. Reading and writing
        // it again must not silently turn it into a modern SYS-NPC capture.
        var legacy = sourceWriter.Last! with { NpcSimulationVersion = null };
        var legacyJson = SessionCapturePayload.ToJson(legacy);
        Assert.False(JsonNode.Parse(legacyJson)!.AsObject()
            .ContainsKey("npcSimulationVersion"));
        var readLegacy = SessionCapturePayload.FromJson(legacyJson);
        Assert.True(readLegacy.IsSuccess, readLegacy.Error?.Message);
        Assert.Null(readLegacy.Value.NpcSimulationVersion);

        var restoredWriter = new RecordingWriter();
        var restored = BuildCoordinator(legacy.SessionId, restoredWriter, out _);
        Assert.True((await restored.InitializeRestoredAsync(readLegacy.Value)).IsSuccess);
        var capturedLegacy = restored.CaptureNow();
        Assert.True(capturedLegacy.IsSuccess, capturedLegacy.Error?.Message);
        Assert.Null(capturedLegacy.Value.NpcSimulationVersion);

        Assert.True((await restored.SaveAsync()).IsSuccess);
        Assert.Null(restoredWriter.Last!.NpcSimulationVersion);
        var resavedJson = SessionCapturePayload.ToJson(restoredWriter.Last!);
        Assert.False(JsonNode.Parse(resavedJson)!.AsObject()
            .ContainsKey("npcSimulationVersion"));
        var readResaved = SessionCapturePayload.FromJson(resavedJson);
        Assert.True(readResaved.IsSuccess, readResaved.Error?.Message);
        Assert.Null(readResaved.Value.NpcSimulationVersion);

        var secondWriter = new RecordingWriter();
        var second = BuildCoordinator(legacy.SessionId, secondWriter, out _);
        Assert.True((await second.InitializeRestoredAsync(readResaved.Value)).IsSuccess);
        var secondCapture = second.CaptureNow();
        Assert.True(secondCapture.IsSuccess, secondCapture.Error?.Message);
        Assert.Null(secondCapture.Value.NpcSimulationVersion);

        Assert.True((await second.StopAsync()).IsSuccess);
        Assert.True((await restored.StopAsync()).IsSuccess);
        Assert.True((await source.StopAsync()).IsSuccess);
    }

    [Fact]
    public async Task ModernCapture_PreservesItsMarkerThroughRestoreAndResave()
    {
        var sourceWriter = new RecordingWriter();
        var source = BuildCoordinator(SessionId.New(), sourceWriter, out _);
        Assert.True((await source.InitializeAsync()).IsSuccess);
        Assert.True((await source.SaveAsync()).IsSuccess);

        var json = SessionCapturePayload.ToJson(sourceWriter.Last!);
        Assert.Equal(SessionCapture.CurrentNpcSimulationVersion,
            JsonNode.Parse(json)!.AsObject()["npcSimulationVersion"]!.GetValue<int>());
        var read = SessionCapturePayload.FromJson(json);
        Assert.True(read.IsSuccess, read.Error?.Message);
        Assert.Equal(SessionCapture.CurrentNpcSimulationVersion,
            read.Value.NpcSimulationVersion);
        Assert.Throws<InvalidOperationException>(() => SessionCapturePayload.ToJson(
            read.Value with { NpcSimulationVersion = 0 }));
        Assert.True(SessionCapturePayload.FromJson(
            json.Replace("\"npcSimulationVersion\":1", "\"npcSimulationVersion\":0"))
            .IsFailure);

        var restoredWriter = new RecordingWriter();
        var restored = BuildCoordinator(read.Value.SessionId, restoredWriter, out _);
        Assert.True((await restored.InitializeRestoredAsync(read.Value)).IsSuccess);
        Assert.Equal(SessionCapture.CurrentNpcSimulationVersion,
            restored.CaptureNow().Value.NpcSimulationVersion);
        Assert.True((await restored.SaveAsync()).IsSuccess);
        Assert.Equal(SessionCapture.CurrentNpcSimulationVersion,
            restoredWriter.Last!.NpcSimulationVersion);

        Assert.True((await restored.StopAsync()).IsSuccess);
        Assert.True((await source.StopAsync()).IsSuccess);
    }

    private static SessionCoordinator BuildCoordinator(
        SessionId id, RecordingWriter writer, out EntityStore store)
    {
        store = new EntityStore();
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(
            new EntityStoreSystem(store, SessionCodecs.Build())).IsSuccess);
        return new SessionCoordinator(
            id, scheduler, timeSource: new FrozenTimeSource(),
            saveOptions: new SessionSaveOptions(writer, automaticInterval: null));
    }

    private sealed class RecordingWriter : ISessionCaptureWriter
    {
        public SessionCapture? Last { get; private set; }

        public ValueTask<Result> WriteAsync(
            SessionCapture capture, CancellationToken cancellationToken)
        {
            Last = capture;
            return ValueTask.FromResult(Result.Success());
        }
    }

    private sealed class FrozenTimeSource : IMonotonicTimeSource
    {
        public long GetTimestamp() => 0;
        public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
            => TimeSpan.FromTicks(endingTimestamp - startingTimestamp);
    }
}
