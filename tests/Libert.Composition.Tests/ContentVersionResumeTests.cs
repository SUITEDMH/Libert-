using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Simulation.Sessions;
using Libert.Simulation.Time;
using Xunit;

namespace Libert.Composition.Tests;

public sealed class ContentVersionResumeTests
{
    private static readonly ContentId Stone = ContentId.Parse("prehistoire.item.stone");

    private static SessionCapture Capture()
        => new(
            SessionId.New(), SnapshotKind.Manual, SessionState.Running,
            new SimulationInstant(20), 1, new SimulationDuration(10),
            new SimulationSpeed(1m), new SimulationDuration(0), 0m);

    [Fact]
    public async Task DecideAsync_WithMatchingContentVersions_IsResumable()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var versions = new Dictionary<ContentId, int> { [Stone] = 3 };
        var writer = new SqliteSessionCaptureWriter(store, contentVersions: versions);
        Assert.True((await writer.WriteAsync(Capture())).IsSuccess);

        var decision = await SessionResume.DecideAsync(store, versions);

        Assert.Equal(ResumeOutcome.Resumable, decision.Outcome);
        Assert.Equal(3, decision.Capture?.ContentVersions?[Stone]);
    }

    [Fact]
    public async Task DecideAsync_WithDifferentContentVersions_IsRefused()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var writer = new SqliteSessionCaptureWriter(store,
            contentVersions: new Dictionary<ContentId, int> { [Stone] = 1 });
        Assert.True((await writer.WriteAsync(Capture())).IsSuccess);

        var decision = await SessionResume.DecideAsync(store,
            new Dictionary<ContentId, int> { [Stone] = 2 });

        Assert.Equal(ResumeOutcome.Refused, decision.Outcome);
        Assert.Equal("composition.content_version_mismatch", decision.Reason?.Code);
        Assert.Null(decision.Capture);
    }

    [Fact]
    public async Task DecideAsync_WithoutDeclaredVersions_KeepsLegacySaveReadable()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var writer = new SqliteSessionCaptureWriter(store);
        Assert.True((await writer.WriteAsync(Capture())).IsSuccess);

        var decision = await SessionResume.DecideAsync(store,
            new Dictionary<ContentId, int> { [Stone] = 3 });

        Assert.Equal(ResumeOutcome.Resumable, decision.Outcome);
        Assert.Null(decision.Capture?.ContentVersions);
    }
}
