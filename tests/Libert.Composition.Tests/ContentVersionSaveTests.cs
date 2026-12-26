using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Simulation.Sessions;
using Libert.Simulation.Time;
using Xunit;

namespace Libert.Composition.Tests;

public sealed class ContentVersionSaveTests
{
    private static readonly ContentId Stone = ContentId.Parse("prehistoire.item.stone");
    private static readonly ContentId Fruit = ContentId.Parse("prehistoire.item.fruit");

    private static SessionCapture Capture(SessionId? sessionId = null)
        => new(
            sessionId ?? SessionId.New(),
            SnapshotKind.Manual,
            SessionState.Running,
            new SimulationInstant(20),
            1,
            new SimulationDuration(10),
            new SimulationSpeed(1m),
            new SimulationDuration(0),
            0m);

    [Fact]
    public async Task WriteAsync_WithContentVersions_RoundTripsThemThroughSqlite()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var versions = new Dictionary<ContentId, int>
        {
            [Stone] = 3,
            [Fruit] = 1
        };
        var writer = new SqliteSessionCaptureWriter(store, contentVersions: versions);
        var capture = Capture();

        Assert.True((await writer.WriteAsync(capture)).IsSuccess);

        var loaded = (await store.LoadLatestAsync(capture.SessionId)).Value!;
        var read = SqliteSessionCaptureWriter.ReadCapture(loaded);
        Assert.True(read.IsSuccess, read.Error?.Message);
        Assert.NotNull(read.Value.ContentVersions);
        Assert.Equal(3, read.Value.ContentVersions[Stone]);
        Assert.Equal(1, read.Value.ContentVersions[Fruit]);
        Assert.Equal(2, read.Value.ContentVersions.Count);
    }

    [Fact]
    public async Task WriteAsync_WithoutContentVersions_KeepsTheLegacyPayloadShape()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var writer = new SqliteSessionCaptureWriter(store);
        var capture = Capture();

        Assert.True((await writer.WriteAsync(capture)).IsSuccess);

        var loaded = (await store.LoadLatestAsync(capture.SessionId)).Value!;
        using var payload = JsonDocument.Parse(loaded.PayloadJson);
        Assert.False(payload.RootElement.TryGetProperty("contentVersions", out _));
        var read = SqliteSessionCaptureWriter.ReadCapture(loaded);
        Assert.True(read.IsSuccess, read.Error?.Message);
        Assert.Null(read.Value.ContentVersions);
    }

    [Fact]
    public void FromJson_RejectsInvalidContentVersions()
    {
        string[] invalidVersions =
        [
            "[null]",
            "[{\"id\":\"prehistoire.item.stone\",\"version\":0}]",
            "[{\"id\":\"UPPER\",\"version\":1}]",
            "[{\"id\":\"prehistoire.item.stone\",\"version\":1}," +
                "{\"id\":\"prehistoire.item.stone\",\"version\":2}]",
            "[{\"id\":\"prehistoire.item.stone\",\"version\":1,\"extra\":true}]"
        ];

        foreach (var versions in invalidVersions)
        {
            var payload = JsonNode.Parse(SessionCapturePayload.ToJson(Capture()))!.AsObject();
            payload["contentVersions"] = JsonNode.Parse(versions);
            var result = SessionCapturePayload.FromJson(payload.ToJsonString());

            Assert.True(result.IsFailure, versions);
            Assert.Equal("composition.invalid_capture_payload", result.Error?.Code);
        }
    }

    [Fact]
    public async Task WriteAsync_RejectsDifferentVersionsOnCaptureAndWriter()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var capture = Capture() with
        {
            ContentVersions = ImmutableDictionary<ContentId, int>.Empty.Add(Stone, 1)
        };
        var writer = new SqliteSessionCaptureWriter(store,
            contentVersions: new Dictionary<ContentId, int> { [Stone] = 2 });

        var result = await writer.WriteAsync(capture);

        Assert.True(result.IsFailure);
        Assert.Equal("composition.capture_mismatch", result.Error?.Code);
        Assert.Empty((await store.ListAsync()).Value);
    }

    [Fact]
    public async Task WriteAsync_RejectsAnInvalidConfiguredVersion()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var writer = new SqliteSessionCaptureWriter(store,
            contentVersions: new Dictionary<ContentId, int> { [Stone] = 0 });

        var result = await writer.WriteAsync(Capture());

        Assert.True(result.IsFailure);
        Assert.Equal("composition.invalid_capture", result.Error?.Code);
        Assert.Empty((await store.ListAsync()).Value);
    }
}
