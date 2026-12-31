using Libert.Core.Identity;
using Libert.Simulation.Randomness;

namespace Libert.Simulation.Tests.Randomness;

public sealed class SimulationRandomnessTests
{
    [Fact]
    public void StartSession_KeepsASeedTheHostChose()
    {
        var randomness = new SimulationRandomness(7);

        Assert.Equal(7ul, randomness.StartSession());
        Assert.Equal(7ul, randomness.SessionSeed);
    }

    [Fact]
    public void StartSession_MakesASeedAndKeepsIt()
    {
        var randomness = new SimulationRandomness();

        var first = randomness.StartSession();
        var second = randomness.StartSession();

        Assert.Equal(first, second);
        Assert.Equal(first, randomness.SessionSeed);
    }

    [Fact]
    public void ForSystem_BeforeTheSessionStarts_IsRefused()
    {
        var randomness = new SimulationRandomness();

        Assert.Throws<InvalidOperationException>(
            () => randomness.ForSystem(ContentId.Parse("test.roll")));
    }

    [Fact]
    public void ForSystem_WithTheSameSeedAndName_GivesTheSameNumbers()
    {
        var id = ContentId.Parse("test.roll");
        var firstStream = new SimulationRandomness(7).ForSystem(id);
        var secondStream = new SimulationRandomness(7).ForSystem(id);

        Assert.Equal(firstStream.NextUInt64(), secondStream.NextUInt64());
        Assert.Equal(firstStream.NextDouble(), secondStream.NextDouble());
    }

    [Fact]
    public void CaptureState_BeforeTheSessionStarts_IsRefused()
    {
        var randomness = new SimulationRandomness();

        var capture = randomness.CaptureState();

        Assert.True(capture.IsFailure);
        Assert.Equal("randomness.not_started", capture.Error?.Code);
    }

    [Fact]
    public void CaptureState_ListsTheTouchedStreamsInAStableOrder()
    {
        var randomness = new SimulationRandomness(7);
        randomness.StartSession();
        _ = randomness.ForSystem(ContentId.Parse("test.zeta")).NextUInt64();
        _ = randomness.ForSystem(ContentId.Parse("test.alpha")).NextUInt64();

        var capture = randomness.CaptureState();

        Assert.True(capture.IsSuccess);
        Assert.Equal(7ul, capture.Value.SessionSeed);
        Assert.Equal(["test.alpha", "test.zeta"],
            capture.Value.Streams.Select(stream => stream.StreamId.Value));
        Assert.All(capture.Value.Streams, stream =>
        {
            Assert.Equal(SimulationRandomStream.AlgorithmName, stream.Algorithm);
            Assert.Equal(SimulationRandomStream.AlgorithmVersion, stream.AlgorithmVersion);
        });
    }

    [Fact]
    public void RestoreState_ResumesAnExistingStreamExactly()
    {
        var source = new SimulationRandomness(42);
        source.StartSession();
        var id = ContentId.Parse("test.roll");
        var stream = source.ForSystem(id);
        _ = stream.NextUInt64();
        _ = stream.NextUInt64();
        var capture = source.CaptureState();
        var expectedNext = stream.NextUInt64();

        var target = new SimulationRandomness();
        Assert.True(target.RestoreState(capture.Value).IsSuccess);

        Assert.Equal(42ul, target.SessionSeed);
        Assert.Equal(expectedNext, target.ForSystem(id).NextUInt64());
    }

    [Fact]
    public void RestoreState_ReplacesASeedTheHostHadChosen()
    {
        var capture = new SimulationRandomness(42).CaptureState();

        var target = new SimulationRandomness(999);
        Assert.True(target.RestoreState(capture.Value).IsSuccess);

        Assert.Equal(42ul, target.SessionSeed);
    }

    [Fact]
    public void RestoreState_WithAnotherAlgorithmVersion_IsRefused()
    {
        var capture = new SimulationRandomness(42).CaptureState();
        var changed = capture.Value with
        {
            Streams = [new RandomStateCapture(
                ContentId.Parse("test.roll"),
                SimulationRandomStream.AlgorithmName,
                SimulationRandomStream.AlgorithmVersion + 1,
                1, 2, 3, 4)]
        };

        var target = new SimulationRandomness();
        var result = target.RestoreState(changed);

        Assert.True(result.IsFailure);
        Assert.Equal("randomness.restore_version_mismatch", result.Error?.Code);
    }

    [Fact]
    public void RestoreState_WithADuplicateStream_IsRefused()
    {
        var capture = new SimulationRandomness(42).CaptureState();
        var entry = new RandomStateCapture(
            ContentId.Parse("test.roll"),
            SimulationRandomStream.AlgorithmName,
            SimulationRandomStream.AlgorithmVersion,
            1, 2, 3, 4);
        var changed = capture.Value with { Streams = [entry, entry] };

        var target = new SimulationRandomness();
        var result = target.RestoreState(changed);

        Assert.True(result.IsFailure);
        Assert.Equal("randomness.restore_invalid_capture", result.Error?.Code);
    }

    [Fact]
    public void RestoreState_WithAnUninitializedStreamList_IsRefused()
    {
        var target = new SimulationRandomness();

        var result = target.RestoreState(new RandomnessCapture(42, default));

        Assert.True(result.IsFailure);
        Assert.Equal("randomness.restore_invalid_capture", result.Error?.Code);
        Assert.True(target.RestoreState(new SimulationRandomness(42).CaptureState().Value).IsSuccess);
    }

    [Fact]
    public void RestoreState_WithANullStream_IsRefused()
    {
        var target = new SimulationRandomness();

        var result = target.RestoreState(new RandomnessCapture(42, [null!]));

        Assert.True(result.IsFailure);
        Assert.Equal("randomness.restore_invalid_capture", result.Error?.Code);
        Assert.True(target.RestoreState(new SimulationRandomness(42).CaptureState().Value).IsSuccess);
    }

    [Fact]
    public void RestoreState_Twice_IsRefused()
    {
        var capture = new SimulationRandomness(42).CaptureState();
        var target = new SimulationRandomness();
        Assert.True(target.RestoreState(capture.Value).IsSuccess);

        var result = target.RestoreState(capture.Value);

        Assert.True(result.IsFailure);
        Assert.Equal("randomness.already_restored", result.Error?.Code);
    }
}
