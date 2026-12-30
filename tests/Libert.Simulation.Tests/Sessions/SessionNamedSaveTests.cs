using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;

namespace Libert.Simulation.Tests.Sessions;

public sealed class SessionNamedSaveTests
{
    [Fact]
    public async Task SaveNamedAsync_PassesEachNameThroughTheOrderedQueue()
    {
        var writer = new NamedCaptureWriter();
        var coordinator = await StartAsync(writer);

        Assert.True((await coordinator.SaveNamedAsync(SnapshotKind.Manual, "première")).IsSuccess);
        Assert.True((await coordinator.SaveNamedAsync(SnapshotKind.Manual, "seconde")).IsSuccess);

        Assert.Equal(["première", "seconde"], writer.Names);
    }

    [Fact]
    public async Task SaveNamedAsync_RefusesAWriterThatCannotStoreNames()
    {
        var writer = new FakeCaptureWriter();
        var coordinator = await StartAsync(writer);

        var result = await coordinator.SaveNamedAsync(SnapshotKind.Manual, "nom perdu");

        Assert.Equal("session.save_name_not_supported", result.Error?.Code);
        Assert.Empty(writer.Received);
    }

    [Fact]
    public async Task SaveAsync_WithANamedWriter_KeepsTheLegacyUnnamedPath()
    {
        var writer = new NamedCaptureWriter();
        var coordinator = await StartAsync(writer);

        Assert.True((await coordinator.SaveAsync()).IsSuccess);

        Assert.Equal(new string?[] { null }, writer.Names);
    }

    private static async Task<SessionCoordinator> StartAsync(ISessionCaptureWriter writer)
    {
        var coordinator = new SessionCoordinator(
            SessionId.New(),
            new SimulationScheduler(),
            saveOptions: new SessionSaveOptions(writer, automaticInterval: null));
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);
        return coordinator;
    }

    private sealed class NamedCaptureWriter : INamedSessionCaptureWriter
    {
        public List<string?> Names { get; } = [];

        public ValueTask<Result> WriteAsync(
            SessionCapture capture,
            CancellationToken cancellationToken)
        {
            Names.Add(null);
            return ValueTask.FromResult(Result.Success());
        }

        public ValueTask<Result> WriteAsync(
            SessionCapture capture,
            string saveName,
            CancellationToken cancellationToken)
        {
            Names.Add(saveName);
            return ValueTask.FromResult(Result.Success());
        }
    }
}
