using Libert.Core.Activities;
using Libert.Core.Identity;
using Libert.Core.Time;
using Libert.Simulation.Activities;

namespace Libert.Simulation.Tests.Activities;

public sealed class DeferredActivityEffectQueueTests
{
    [Fact]
    public void Codec_RoundTripsTheCompleteEffectAndCanonicalParameters()
    {
        var context = Context();
        var effect = new DeferredActivityEffect(
            new EventId(Guid.Parse("00000000-0000-0000-0000-000000000001")),
            1,
            context,
            new SimulationInstant(25),
            Guid.Parse("00000000-0000-0000-0000-000000000002"),
            ContentId.Parse("activity.harvest"),
            new Dictionary<string, string>
            {
                ["z"] = "last",
                ["a"] = "first"
            });
        var queue = DeferredActivityEffectQueue.Empty.Add(effect);
        var codec = new DeferredActivityEffectQueueCodec();

        var json = codec.Write(queue);
        var read = codec.Read(json);

        Assert.True(read.IsSuccess, read.Error?.Message);
        var restored = Assert.Single(read.Value.Effects);
        Assert.Equal(effect.Id, restored.Id);
        Assert.Equal(effect.Context, restored.Context);
        Assert.Equal(effect.DueAt, restored.DueAt);
        Assert.Equal(effect.CorrelationId, restored.CorrelationId);
        Assert.Equal(effect.EffectId, restored.EffectId);
        Assert.Equal(effect.Parameters, restored.Parameters);
        Assert.True(json.IndexOf("\"a\"", StringComparison.Ordinal)
            < json.IndexOf("\"z\"", StringComparison.Ordinal));
        Assert.Equal(json, codec.Write(read.Value));
    }

    [Fact]
    public void Codec_RefusesUnknownDuplicateAndInvalidFieldsWithoutThrowing()
    {
        var codec = new DeferredActivityEffectQueueCodec();
        var valid = codec.Write(DeferredActivityEffectQueue.Empty.Add(Effect()));

        Assert.True(codec.Read("not json").IsFailure);
        Assert.True(codec.Read(valid.Replace("\"version\":1", "\"version\":1,\"extra\":true",
            StringComparison.Ordinal)).IsFailure);
        Assert.True(codec.Read(valid.Replace("\"effectId\":\"activity.harvest\"",
            "\"effectId\":\"activity.harvest\",\"effectId\":\"activity.harvest\"",
            StringComparison.Ordinal)).IsFailure);
        Assert.True(codec.Read(valid.Replace("\"dueAtTicks\":15", "\"dueAtTicks\":9",
            StringComparison.Ordinal)).IsFailure);
        Assert.True(codec.Read(valid.Replace(
            "00000000-0000-0000-0000-000000000007", "not-a-guid",
            StringComparison.Ordinal)).IsFailure);
    }

    [Fact]
    public void Queue_ValidatesInitializationAndGlobalEffectIdentityWithinTheQueue()
    {
        var effect = Effect();
        var queue = DeferredActivityEffectQueue.Empty.Add(effect);

        Assert.True(queue.Validate().IsSuccess);
        Assert.True(new DeferredActivityEffectQueue(default).Validate().IsFailure);
        Assert.True(queue.Add(effect).Validate().IsFailure);
        Assert.Same(queue, queue.Remove(EventId.New()));
        Assert.Empty(queue.Remove(effect.Id).Effects);
    }

    private static DeferredActivityEffect Effect()
        => new(
            new EventId(Guid.Parse("00000000-0000-0000-0000-000000000003")),
            1,
            Context(),
            new SimulationInstant(15),
            Guid.Parse("00000000-0000-0000-0000-000000000004"),
            ContentId.Parse("activity.harvest"));

    private static ActivityContext Context()
        => new(
            new ActivityDefinition(ContentId.Parse("test.activity.harvest"), 1),
            new SessionId(Guid.Parse("00000000-0000-0000-0000-000000000005")),
            new EntityId(Guid.Parse("00000000-0000-0000-0000-000000000006")),
            new SimulationInstant(10),
            new EntityId(Guid.Parse("00000000-0000-0000-0000-000000000007")));
}
