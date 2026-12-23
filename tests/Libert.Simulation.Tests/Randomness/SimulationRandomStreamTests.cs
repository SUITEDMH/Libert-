using Libert.Simulation.Randomness;

namespace Libert.Simulation.Tests.Randomness;

public sealed class SimulationRandomStreamTests
{
    [Fact]
    public void SameSeedAndName_GiveTheSameNumbers()
    {
        var first = SimulationRandomStream.Derive(42, "test.roll");
        var second = SimulationRandomStream.Derive(42, "test.roll");

        for (var index = 0; index < 20; index++)
        {
            Assert.Equal(first.NextUInt64(), second.NextUInt64());
            Assert.Equal(first.NextInt32(0, 100), second.NextInt32(0, 100));
            Assert.Equal(first.NextDouble(), second.NextDouble());
        }
    }

    [Fact]
    public void DifferentNames_GiveUnrelatedStreams()
    {
        var first = SimulationRandomStream.Derive(42, "test.left");
        var second = SimulationRandomStream.Derive(42, "test.right");

        Assert.NotEqual(first.NextUInt64(), second.NextUInt64());
    }

    [Fact]
    public void DifferentSeeds_GiveDifferentNumbers()
    {
        var first = SimulationRandomStream.Derive(42, "test.roll");
        var second = SimulationRandomStream.Derive(43, "test.roll");

        Assert.NotEqual(first.NextUInt64(), second.NextUInt64());
    }

    [Fact]
    public void NextInt32_StaysInsideItsBounds()
    {
        var stream = SimulationRandomStream.Derive(1, "test.bounds");

        for (var index = 0; index < 1_000; index++)
        {
            var value = stream.NextInt32(-5, 7);
            Assert.InRange(value, -5, 6);
        }
    }

    [Fact]
    public void NextInt32_WithAnEmptyRange_IsRefused()
    {
        var stream = SimulationRandomStream.Derive(1, "test.bounds");

        Assert.Throws<ArgumentOutOfRangeException>(() => stream.NextInt32(4, 4));
    }

    [Fact]
    public void NextDouble_StaysInTheUnitInterval()
    {
        var stream = SimulationRandomStream.Derive(1, "test.double");

        for (var index = 0; index < 1_000; index++)
        {
            var value = stream.NextDouble();
            Assert.InRange(value, 0d, double.MaxValue);
            Assert.True(value < 1d, "NextDouble must stay below one.");
        }
    }

    [Fact]
    public void State_ResumesTheStreamExactlyWhereItStopped()
    {
        var source = SimulationRandomStream.Derive(42, "test.resume");
        for (var index = 0; index < 5; index++)
            _ = source.NextUInt64();
        var (state0, state1, state2, state3) = source.GetState();

        var resumed = new SimulationRandomStream(state0, state1, state2, state3);

        Assert.Equal(source.NextUInt64(), resumed.NextUInt64());
        Assert.Equal(source.NextUInt64(), resumed.NextUInt64());
    }

    [Fact]
    public void AnAllZeroState_IsRefused()
        => Assert.Throws<ArgumentOutOfRangeException>(
            () => new SimulationRandomStream(0, 0, 0, 0));

    [Fact]
    public void Derive_WithAnEmptyName_IsRefused()
        => Assert.ThrowsAny<ArgumentException>(
            () => SimulationRandomStream.Derive(1, " "));
}
