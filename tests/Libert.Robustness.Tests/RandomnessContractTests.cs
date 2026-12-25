using System.Collections.Immutable;
using Libert.Core.Identity;
using Libert.Simulation.Randomness;

namespace Libert.Robustness.Tests;

/// <summary>
/// Third robustness wave, determinism angle: a save is only worth something
/// if the numbers that follow it are the numbers the old session would have
/// drawn. These tests pin that promise, stream by stream, and pin what a
/// restore must refuse so a world never silently changes its dice.
/// </summary>
public sealed class RandomnessContractTests
{
    private static readonly ContentId Wander = ContentId.Parse("ai.wander");
    private static readonly ContentId Needs = ContentId.Parse("ai.needs");

    private static SimulationRandomness Started(ulong seed)
    {
        var randomness = new SimulationRandomness(seed);
        Assert.Equal(seed, randomness.StartSession());
        return randomness;
    }

    private static ulong[] Draw(SimulationRandomStream stream, int count)
        => Enumerable.Range(0, count).Select(_ => stream.NextUInt64()).ToArray();

    [Fact]
    public void TheSameSeedAndStreamName_GiveTheSameNumbers()
    {
        var first = Draw(Started(7ul).ForSystem(Wander), 8);
        var second = Draw(Started(7ul).ForSystem(Wander), 8);
        var otherSeed = Draw(Started(8ul).ForSystem(Wander), 8);

        Assert.Equal(first, second);
        Assert.NotEqual(first, otherSeed);
    }

    [Fact]
    public void TwoSystems_NeverShareTheirStream()
    {
        // A world where two modules draw from the same stream would depend on
        // how often each one was called: one busy system would change the
        // wander of every character.
        var busy = Started(11ul);
        var busyNeeds = busy.ForSystem(Needs);
        for (var index = 0; index < 64; index++)
            busyNeeds.NextUInt64();
        var afterBusyNeighbour = busy.ForSystem(Wander).NextUInt64();

        var quiet = Started(11ul);
        var undisturbed = quiet.ForSystem(Wander).NextUInt64();

        Assert.Equal(undisturbed, afterBusyNeighbour);
    }

    [Fact]
    public void AStreamAskedTwice_IsTheSameSequence()
    {
        // Asking for its stream twice must not hand a system a fresh start:
        // the second reference continues where the first one stopped.
        var randomness = Started(13ul);

        var first = randomness.ForSystem(Wander);
        var firstValue = first.NextUInt64();
        var second = randomness.ForSystem(Wander);
        var secondValue = second.NextUInt64();

        Assert.NotEqual(firstValue, secondValue);
        Assert.Equal(Draw(Started(13ul).ForSystem(Wander), 2),
            new[] { firstValue, secondValue });
    }

    [Fact]
    public void CapturingBeforeTheSessionStarted_IsRefused()
    {
        // A session that never started has no seed to save: writing a save
        // anyway would freeze a randomness that was never drawn from.
        var randomness = new SimulationRandomness();

        var captured = randomness.CaptureState();

        Assert.True(captured.IsFailure);
        Assert.Equal("randomness.not_started", captured.Error!.Code);
    }

    [Fact]
    public void AHostSeedIsReplacedByTheSavedOne_AndTheSequenceResumes()
    {
        // The host picks a seed of its own, then loads a save: the saved seed
        // and the saved stream states must win, and the very next number must
        // be the one the old session would have drawn.
        var original = Started(21ul);
        var stream = original.ForSystem(Wander);
        Draw(stream, 5);

        var captured = original.CaptureState();
        Assert.True(captured.IsSuccess, $"{captured.Error?.Code}");

        var host = Started(999ul);
        var restored = host.RestoreState(captured.Value);
        Assert.True(restored.IsSuccess, $"{restored.Error?.Code}");

        Assert.Equal(21ul, host.SessionSeed!.Value);
        var expectedNext = stream.NextUInt64();
        Assert.Equal(expectedNext, host.ForSystem(Wander).NextUInt64());
    }

    [Fact]
    public void RestoringTwice_IsRefused_ButARefusedRestoreChangesNothing()
    {
        var original = Started(23ul);
        original.ForSystem(Wander).NextUInt64();
        var captured = original.CaptureState();
        Assert.True(captured.IsSuccess, $"{captured.Error?.Code}");

        var target = Started(24ul);

        var broken = target.RestoreState(new RandomnessCapture(
            23ul, ImmutableArray.Create(new RandomStateCapture(
                Wander, "autre-algorithme",
                SimulationRandomStream.AlgorithmVersion, 1ul, 2ul, 3ul, 4ul))));
        Assert.True(broken.IsFailure);
        Assert.Equal("randomness.restore_version_mismatch", broken.Error!.Code);

        // The refusal must not burn the single restore.
        Assert.True(target.RestoreState(captured.Value).IsSuccess);

        var second = target.RestoreState(captured.Value);
        Assert.True(second.IsFailure);
        Assert.Equal("randomness.already_restored", second.Error!.Code);
    }

    [Fact]
    public void AStreamSavedWithAnotherVersion_IsRefused()
    {
        var randomness = Started(25ul);

        var refused = randomness.RestoreState(new RandomnessCapture(
            25ul, ImmutableArray.Create(new RandomStateCapture(
                Wander, SimulationRandomStream.AlgorithmName,
                SimulationRandomStream.AlgorithmVersion + 1, 1ul, 2ul, 3ul, 4ul))));

        Assert.True(refused.IsFailure);
        Assert.Equal("randomness.restore_version_mismatch", refused.Error!.Code);
    }

    [Fact]
    public void AStreamWithAnAllZeroState_IsRefused()
    {
        // All-zero is what a truncated or zeroed save looks like, and it is a
        // fixed point of the generator: accepting it would produce an endless
        // run of zeroes instead of a refusal.
        var randomness = Started(27ul);

        var refused = randomness.RestoreState(new RandomnessCapture(
            27ul, ImmutableArray.Create(new RandomStateCapture(
                Wander, SimulationRandomStream.AlgorithmName,
                SimulationRandomStream.AlgorithmVersion, 0ul, 0ul, 0ul, 0ul))));

        Assert.True(refused.IsFailure);
        Assert.Equal("randomness.restore_invalid_capture", refused.Error!.Code);
    }

    [Fact]
    public void TheSameStreamTwiceInACapture_IsRefused()
    {
        var entry = new RandomStateCapture(
            Wander, SimulationRandomStream.AlgorithmName,
            SimulationRandomStream.AlgorithmVersion, 1ul, 2ul, 3ul, 4ul);
        var randomness = Started(29ul);

        var refused = randomness.RestoreState(
            new RandomnessCapture(29ul, ImmutableArray.Create(entry, entry)));

        Assert.True(refused.IsFailure);
        Assert.Equal("randomness.restore_invalid_capture", refused.Error!.Code);
    }

    [Fact]
    public void TheEntityIdsOfARestoredSession_ContinueTheSavedSequence()
    {
        // Entity ids come from a stream of their own: after a restore, the
        // first entity created must receive the id the old session would
        // have given it, otherwise two saves of one world diverge.
        var original = Started(31ul);
        var originalFactory = original.CreateEntityIdFactory();
        for (var index = 0; index < 3; index++)
            originalFactory();

        var captured = original.CaptureState();
        Assert.True(captured.IsSuccess, $"{captured.Error?.Code}");

        var host = Started(32ul);
        Assert.True(host.RestoreState(captured.Value).IsSuccess);
        var restoredFactory = host.CreateEntityIdFactory();

        Assert.Equal(originalFactory(), restoredFactory());
    }

    [Fact]
    public void ACapturedStreamThatWasNeverUsed_NeedsNoEntry()
    {
        // The save only carries the streams that exist; a stream created
        // later is derived again from the seed, so restoring must give it the
        // same numbers as the original would have.
        var original = Started(33ul);
        original.ForSystem(Wander).NextUInt64();
        var captured = original.CaptureState();
        Assert.True(captured.IsSuccess, $"{captured.Error?.Code}");
        Assert.Single(captured.Value.Streams);

        var host = Started(34ul);
        Assert.True(host.RestoreState(captured.Value).IsSuccess);

        Assert.Equal(
            Started(33ul).ForSystem(Needs).NextUInt64(),
            host.ForSystem(Needs).NextUInt64());
    }
}
