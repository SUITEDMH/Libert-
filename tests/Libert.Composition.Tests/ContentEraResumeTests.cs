using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Persistence.Sqlite;
using Libert.Simulation.Sessions;
using Libert.Simulation.Time;

namespace Libert.Composition.Tests;

public sealed class ContentEraResumeTests
{
    private const string Prehistory = "prehistoire.era.base";
    private const string Neolithic = "neolithique.era.base";

    [Fact]
    public async Task MatchingUniverseContext_IsResumable()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var capture = Capture();
        Assert.True((await new SqliteSessionCaptureWriter(
            store, universeContext: Prehistory).WriteAsync(capture)).IsSuccess);

        var decision = await SessionResume.DecideAsync(
            store, expectedContentVersions: null, expectedUniverseContext: Prehistory);

        Assert.Equal(ResumeOutcome.Resumable, decision.Outcome);
        Assert.Equal(capture.SessionId, decision.Capture?.SessionId);
    }

    [Fact]
    public async Task DifferentUniverseContext_IsRefusedWithoutReturningTheCapture()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        Assert.True((await new SqliteSessionCaptureWriter(
            store, universeContext: Prehistory).WriteAsync(Capture())).IsSuccess);

        var decision = await SessionResume.DecideAsync(
            store, expectedContentVersions: null, expectedUniverseContext: Neolithic);

        Assert.Equal(ResumeOutcome.Refused, decision.Outcome);
        Assert.Equal("composition.universe_context_mismatch", decision.Reason?.Code);
        Assert.Null(decision.Capture);
    }

    [Fact]
    public async Task LegacySaveWithoutContext_RemainsReadableAtTheCompositionLayer()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        Assert.True((await new SqliteSessionCaptureWriter(store)
            .WriteAsync(Capture())).IsSuccess);

        var decision = await SessionResume.DecideAsync(
            store, expectedContentVersions: null, expectedUniverseContext: Neolithic);

        Assert.Equal(ResumeOutcome.Resumable, decision.Outcome);
        Assert.Null(decision.Capture?.ContentVersions);
    }

    [Fact]
    public async Task LegacySave_CanBeRefusedWhenTheRequestedEraCannotBeIdentified()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        Assert.True((await new SqliteSessionCaptureWriter(store)
            .WriteAsync(Capture())).IsSuccess);

        var decision = await SessionResume.DecideAsync(
            store, expectedContentVersions: null, expectedUniverseContext: Neolithic,
            allowLegacyUniverseContext: false);

        Assert.Equal(ResumeOutcome.Refused, decision.Outcome);
        Assert.Equal("composition.universe_context_mismatch", decision.Reason?.Code);
        Assert.Null(decision.Capture);
    }

    [Fact]
    public async Task OmittingTheExpectedContext_KeepsTheOriginalDecisionContract()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        Assert.True((await new SqliteSessionCaptureWriter(
            store, universeContext: Prehistory).WriteAsync(Capture())).IsSuccess);

        var decision = await SessionResume.DecideAsync(store);

        Assert.Equal(ResumeOutcome.Resumable, decision.Outcome);
    }

    private static SessionCapture Capture()
        => new(
            SessionId.New(), SnapshotKind.Manual, SessionState.Paused,
            new SimulationInstant(20), 1, new SimulationDuration(10),
            new SimulationSpeed(1m), new SimulationDuration(0), 0m);
}
