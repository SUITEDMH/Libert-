using Libert.Core.Identity;
using Libert.World;

namespace Libert.AI.Tests;

public sealed class NpcObjectiveRuntimeStateCodecTests
{
    [Fact]
    public void RoundTrip_KeepsObjectiveLevelAndExactTimeState()
    {
        var codec = new NpcObjectiveRuntimeStateCodec();
        var state = new NpcObjectiveRuntimeState(
            new NpcObjective(
                NpcObjectiveKind.Wander, ContentId.Parse("npc.habit.wander"),
                new WorldPosition(12, -4), 4, 3),
            NpcSimulationLevel.Intermediate, PendingTicks: 3, EngineRemainder: 9_999_999);

        var read = codec.Read(codec.Write(state));

        Assert.True(read.IsSuccess);
        Assert.Equal(state, read.Value);
        Assert.Equal(ContentId.Parse("ai.npc_objective_runtime"), codec.Key);
    }

    [Fact]
    public void RoundTrip_AllowsNoObjective()
    {
        var codec = new NpcObjectiveRuntimeStateCodec();
        var state = NpcObjectiveRuntimeState.Create(NpcSimulationLevel.Aggregated);

        Assert.Equal(state, codec.Read(codec.Write(state)).Value);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{")]
    [InlineData("{\"objective\":null,\"level\":0,\"pendingTicks\":0}")]
    [InlineData("{\"objective\":null,\"level\":0,\"pendingTicks\":0,\"engineRemainder\":0,\"extra\":1}")]
    [InlineData("{\"objective\":null,\"level\":9,\"pendingTicks\":0,\"engineRemainder\":0}")]
    [InlineData("{\"objective\":null,\"level\":0,\"pendingTicks\":-1,\"engineRemainder\":0}")]
    [InlineData("{\"objective\":null,\"level\":0,\"pendingTicks\":0,\"engineRemainder\":10000000}")]
    [InlineData("{\"objective\":{\"kind\":0,\"habitId\":null,\"target\":null,\"durationTicks\":60,\"remainingTicks\":60,\"extra\":1},\"level\":0,\"pendingTicks\":0,\"engineRemainder\":0}")]
    [InlineData("{\"objective\":{\"kind\":2,\"habitId\":\"npc.habit.wander\",\"target\":{\"x\":1,\"y\":2,\"extra\":3},\"durationTicks\":4,\"remainingTicks\":4},\"level\":0,\"pendingTicks\":0,\"engineRemainder\":0}")]
    public void InvalidPayloads_AreRefused(string json)
    {
        Assert.True(new NpcObjectiveRuntimeStateCodec().Read(json).IsFailure);
    }

    [Fact]
    public void Write_RefusesAnImpossibleValue()
    {
        var codec = new NpcObjectiveRuntimeStateCodec();
        var invalid = new NpcObjectiveRuntimeState(
            null, NpcSimulationLevel.Detailed, PendingTicks: -1, EngineRemainder: 0);

        Assert.Throws<InvalidOperationException>(() => codec.Write(invalid));
    }
}
