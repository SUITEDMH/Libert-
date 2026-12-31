using Libert.Core.Activities;
using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Core.Tests.Activities;

public sealed class ActivityContractTests
{
    private static readonly ActivityDefinition Definition =
        new(ContentId.Parse("activity.forge"), 1);

    [Fact]
    public void Definition_RequiresAStableIdAndPositiveVersion()
    {
        Assert.Equal("activity.forge", Definition.Id.Value);
        Assert.Equal(1, Definition.Version);
        Assert.Throws<ArgumentException>(() => new ActivityDefinition(default, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ActivityDefinition(ContentId.Parse("activity.forge"), 0));
    }

    [Fact]
    public void Context_CarriesDefinitionActorTargetAndSimulationTime()
    {
        var session = SessionId.New();
        var actor = EntityId.New();
        var target = EntityId.New();
        var context = new ActivityContext(
            Definition, session, actor, new SimulationInstant(42), target);

        Assert.Same(Definition, context.Definition);
        Assert.Equal(session, context.SessionId);
        Assert.Equal(actor, context.Actor);
        Assert.Equal(target, context.Target);
        Assert.Equal(42, context.Instant.Ticks);
    }

    [Fact]
    public void Context_RefusesMissingIdentityAndNegativeTime()
    {
        var session = SessionId.New();
        var actor = EntityId.New();
        Assert.Throws<ArgumentException>(() =>
            new ActivityContext(Definition, default, actor, SimulationInstant.Zero));
        Assert.Throws<ArgumentException>(() =>
            new ActivityContext(Definition, session, default, SimulationInstant.Zero));
        Assert.Throws<ArgumentException>(() =>
            new ActivityContext(Definition, session, actor, SimulationInstant.Zero,
                default(EntityId)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ActivityContext(Definition, session, actor, new SimulationInstant(-1)));
    }

    [Fact]
    public void CompletedResult_CopiesProducedEvents()
    {
        var events = new List<IDomainEvent> { NewEvent() };
        var result = ActivityResult.Completed(events);
        events.Clear();

        Assert.Equal(ActivityResultStatus.Completed, result.Status);
        Assert.Null(result.Error);
        Assert.Single(result.Events);
    }

    [Fact]
    public void RefusedAndFailedResults_RequireAnError()
    {
        var error = new Error("activity.refused", "Not now.", ErrorSeverity.Warning);

        Assert.Equal(ActivityResultStatus.Refused, ActivityResult.Refused(error).Status);
        Assert.Same(error, ActivityResult.Refused(error).Error);
        Assert.Equal(ActivityResultStatus.Failed, ActivityResult.Failed(error).Status);
        Assert.Throws<ArgumentNullException>(() => ActivityResult.Refused(null!));
        Assert.Throws<ArgumentNullException>(() => ActivityResult.Failed(null!));
    }

    private static IDomainEvent NewEvent()
        => new TestEvent(
            EventId.New(), 1, SimulationInstant.Zero, SessionId.New(), Guid.NewGuid());

    private sealed record TestEvent(
        EventId Id,
        int Version,
        SimulationInstant OccurredAt,
        SessionId SessionId,
        Guid CorrelationId) : IDomainEvent;
}
