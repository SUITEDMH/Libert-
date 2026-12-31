using Libert.AI;
using Libert.Core.Identity;
using Libert.World;

namespace Libert.AI.Tests;

public sealed class NpcObjectiveCodecTests
{
    [Fact]
    public void ObjectiveCodec_RoundTripsHabitAndNeedsDrivenObjectives()
    {
        var codec = new NpcObjectiveCodec();
        var habit = new NpcObjective(
            NpcObjectiveKind.Wander, ContentId.Parse("npc.habit.wander"),
            new WorldPosition(12, -4), 4, 3);
        var needs = NpcObjectiveRules.NeedsObjective(NpcObjectiveKind.Rest);

        Assert.Equal(habit, codec.Read(codec.Write(habit)).Value);
        Assert.Equal(needs, codec.Read(codec.Write(needs)).Value);
        Assert.Equal(ContentId.Parse("ai.npc_objective"), codec.Key);
    }

    [Fact]
    public void StateCodec_RoundTripsNeedsAndObjective()
    {
        var codec = new NpcObjectiveStateCodec();
        var state = new NpcObjectiveState(
            new Needs(42, 17),
            new NpcObjective(
                NpcObjectiveKind.Eat, ContentId.Parse("npc.habit.eat"),
                null, 60, 59));

        var read = codec.Read(codec.Write(state));

        Assert.True(read.IsSuccess);
        Assert.Equal(state, read.Value);
        Assert.Equal(ContentId.Parse("ai.npc_objective_state"), codec.Key);
    }

    [Fact]
    public void Codecs_RefuseMalformedOrImpossibleValues()
    {
        var objectiveCodec = new NpcObjectiveCodec();
        Assert.True(objectiveCodec.Read("{").IsFailure);
        Assert.True(objectiveCodec.Read("null").IsFailure);
        Assert.True(objectiveCodec.Read(
            "{\"kind\":0,\"habitId\":null,\"target\":null,\"durationTicks\":60,\"remainingTicks\":0}"
        ).IsFailure);
        Assert.True(objectiveCodec.Read(
            "{\"kind\":2,\"habitId\":\"Bad Id\",\"target\":null,\"durationTicks\":4,\"remainingTicks\":4}"
        ).IsFailure);

        var invalid = new NpcObjective(
            NpcObjectiveKind.Eat, null, null, 60, 0);
        Assert.Throws<InvalidOperationException>(() => objectiveCodec.Write(invalid));

        var stateCodec = new NpcObjectiveStateCodec();
        Assert.True(stateCodec.Read(
            "{\"needs\":{\"hunger\":101,\"energy\":100},\"objective\":null}"
        ).IsFailure);
    }
}
