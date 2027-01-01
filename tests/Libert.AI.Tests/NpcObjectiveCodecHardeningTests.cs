namespace Libert.AI.Tests;

public sealed class NpcObjectiveCodecHardeningTests
{
    private const string ValidObjective =
        "{\"kind\":2,\"habitId\":\"npc.habit.wander\",\"target\":{\"x\":12,\"y\":-4},\"durationTicks\":4,\"remainingTicks\":3}";

    [Theory]
    [InlineData("{\"kind\":2,\"kind\":2,\"habitId\":\"npc.habit.wander\",\"target\":{\"x\":12,\"y\":-4},\"durationTicks\":4,\"remainingTicks\":3}")]
    [InlineData("{\"kind\":2,\"habitId\":\"npc.habit.wander\",\"target\":{\"x\":12,\"y\":-4},\"durationTicks\":4,\"remainingTicks\":3,\"extra\":1}")]
    [InlineData("{\"kind\":2,\"habitId\":\"npc.habit.wander\",\"target\":{\"x\":12,\"x\":13,\"y\":-4},\"durationTicks\":4,\"remainingTicks\":3}")]
    [InlineData("{\"kind\":2,\"habitId\":\"npc.habit.wander\",\"target\":{\"x\":12,\"y\":-4,\"extra\":1},\"durationTicks\":4,\"remainingTicks\":3}")]
    public void Objective_ReadRefusesDuplicateOrUnknownFields(string json)
        => Assert.True(new NpcObjectiveCodec().Read(json).IsFailure, json);

    [Theory]
    [InlineData("{\"needs\":{\"hunger\":42,\"energy\":17},\"needs\":{\"hunger\":42,\"energy\":17},\"objective\":null}")]
    [InlineData("{\"needs\":{\"hunger\":42,\"energy\":17},\"objective\":null,\"extra\":1}")]
    [InlineData("{\"needs\":{\"hunger\":42,\"hunger\":42,\"energy\":17},\"objective\":null}")]
    [InlineData("{\"needs\":{\"hunger\":42,\"energy\":17,\"extra\":1},\"objective\":null}")]
    public void State_ReadRefusesDuplicateOrUnknownFieldsAtEveryLevel(string json)
        => Assert.True(new NpcObjectiveStateCodec().Read(json).IsFailure, json);

    [Theory]
    [InlineData("{\"objective\":null,\"objective\":null,\"level\":0,\"pendingTicks\":0,\"engineRemainder\":0}")]
    [InlineData("{\"objective\":{\"kind\":2,\"habitId\":\"npc.habit.wander\",\"target\":{\"x\":12,\"x\":13,\"y\":-4},\"durationTicks\":4,\"remainingTicks\":3},\"level\":0,\"pendingTicks\":0,\"engineRemainder\":0}")]
    [InlineData("{\"objective\":{\"kind\":2,\"habitId\":\"npc.habit.wander\",\"target\":{\"x\":12,\"y\":-4,\"extra\":1},\"durationTicks\":4,\"remainingTicks\":3},\"level\":0,\"pendingTicks\":0,\"engineRemainder\":0}")]
    public void RuntimeState_ReadRefusesDuplicateOrUnknownNestedFields(string json)
        => Assert.True(new NpcObjectiveRuntimeStateCodec().Read(json).IsFailure, json);

    [Fact]
    public void ObjectiveAndState_RoundTripRemainValid()
    {
        var objective = new NpcObjectiveCodec().Read(ValidObjective);
        Assert.True(objective.IsSuccess, objective.Error?.Message);

        var stateJson = "{\"needs\":{\"hunger\":42,\"energy\":17},\"objective\":"
            + ValidObjective + "}";
        var state = new NpcObjectiveStateCodec().Read(stateJson);
        Assert.True(state.IsSuccess, state.Error?.Message);
        Assert.Equal(objective.Value, state.Value.Objective);
    }
}
