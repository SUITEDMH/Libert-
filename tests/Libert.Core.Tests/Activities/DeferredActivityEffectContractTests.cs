using Libert.Core.Activities;
using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Results;
using Libert.Core.Time;
using Xunit;

namespace Libert.Core.Tests.Activities;

public sealed class DeferredActivityEffectContractTests
{
    [Fact]
    public void Effect_CopiesParametersAndRejectsInvalidConstruction()
    {
        var source = new Dictionary<string, string> { ["amount"] = "2" };
        var effect = Effect(parameters: source);
        source["amount"] = "99";
        source["new"] = "value";

        Assert.Equal("2", effect.Parameters["amount"]);
        Assert.False(effect.Parameters.ContainsKey("new"));
        Assert.Throws<ArgumentException>(() => Effect(id: default(EventId)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Effect(version: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Effect(dueAt: new SimulationInstant(9)));
        Assert.Throws<ArgumentException>(() => Effect(correlationId: Guid.Empty));
        Assert.Throws<ArgumentException>(() => Effect(effect: default(ContentId)));
        Assert.Throws<ArgumentException>(() => Effect(context: default(ActivityContext)));
        Assert.Throws<ArgumentException>(() => Effect(parameters: new Dictionary<string, string>
        {
            [" "] = "invalid"
        }));
        Assert.Throws<ArgumentException>(() => Effect(parameters: new Dictionary<string, string>
        {
            ["amount"] = null!
        }));
    }

    [Fact]
    public void Schedule_DueAtReturnsCodedFailures()
    {
        var due = DeferredActivityEffectSchedule.DueAt(
            Context(10), new SimulationDuration(5));
        var immediate = DeferredActivityEffectSchedule.DueAt(
            Context(10), SimulationDuration.Zero);
        var negative = DeferredActivityEffectSchedule.DueAt(
            Context(10), new SimulationDuration(-1));
        var overflow = DeferredActivityEffectSchedule.DueAt(
            Context(long.MaxValue), new SimulationDuration(1));
        var invalidContext = DeferredActivityEffectSchedule.DueAt(
            default, new SimulationDuration(1));

        Assert.True(due.IsSuccess);
        Assert.Equal(15, due.Value.Ticks);
        Assert.True(immediate.IsSuccess);
        Assert.Equal(10, immediate.Value.Ticks);
        Assert.True(negative.IsFailure);
        Assert.Equal("activity.effect_invalid_delay", negative.Error?.Code);
        Assert.True(overflow.IsFailure);
        Assert.Equal("activity.effect_deadline_overflow", overflow.Error?.Code);
        Assert.True(invalidContext.IsFailure);
        Assert.Equal("activity.invalid_context", invalidContext.Error?.Code);
    }

    [Fact]
    public void GetDue_FiltersAndOrdersWithoutMutatingInput()
    {
        var context = Context(0);
        var first = Effect(
            id: Id(1), context: context, dueAt: new SimulationInstant(10));
        var second = Effect(
            id: Id(2), context: context, dueAt: new SimulationInstant(10));
        var later = Effect(
            id: Id(3), context: context, dueAt: new SimulationInstant(20));
        var future = Effect(
            id: Id(4), context: context, dueAt: new SimulationInstant(30));
        var input = new List<DeferredActivityEffect> { later, second, future, first };

        var selected = DeferredActivityEffectSchedule.GetDue(
            input, new SimulationInstant(20));

        Assert.True(selected.IsSuccess);
        Assert.Equal(
            new[] { first.Id, second.Id, later.Id },
            selected.Value.Select(effect => effect.Id).ToArray());
        Assert.Equal(4, input.Count);
        Assert.Same(later, input[0]);
    }

    [Fact]
    public void GetDue_RejectsDuplicateIdsMalformedEntriesAndNegativeTime()
    {
        var first = Effect(id: Id(1));
        var duplicate = Effect(id: Id(1), dueAt: new SimulationInstant(20));
        var input = new List<DeferredActivityEffect> { first, duplicate };

        var duplicated = DeferredActivityEffectSchedule.GetDue(
            input, new SimulationInstant(20));
        var negative = DeferredActivityEffectSchedule.GetDue(
            new[] { first }, new SimulationInstant(-1));
        var malformed = DeferredActivityEffectSchedule.GetDue(
            new DeferredActivityEffect[] { first, null! }, new SimulationInstant(20));

        Assert.True(duplicated.IsFailure);
        Assert.Equal("activity.effect_duplicate_id", duplicated.Error?.Code);
        Assert.Equal(2, input.Count);
        Assert.True(negative.IsFailure);
        Assert.Equal("activity.effect_invalid_instant", negative.Error?.Code);
        Assert.True(malformed.IsFailure);
        Assert.Equal("activity.effect_invalid_entry", malformed.Error?.Code);
    }

    [Fact]
    public void Application_BeforeDue_IsRefusedWithoutCallingApplier()
    {
        var effect = Effect(dueAt: new SimulationInstant(20));
        var applier = new FakeApplier();

        var result = DeferredActivityEffectApplication.Apply(
            effect, new SimulationInstant(19), applier);

        Assert.Equal(ActivityResultStatus.Refused, result.Status);
        Assert.Equal("activity.effect_not_due", result.Error?.Code);
        Assert.Equal(0, applier.Calls);
    }

    [Fact]
    public void Application_CancelledBeforeCall_IsRefusedWithoutCallingApplier()
    {
        var effect = Effect(dueAt: new SimulationInstant(20));
        var applier = new FakeApplier();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var result = DeferredActivityEffectApplication.Apply(
            effect, new SimulationInstant(20), applier, cancellation.Token);

        Assert.Equal(ActivityResultStatus.Refused, result.Status);
        Assert.Equal("activity.effect_cancelled", result.Error?.Code);
        Assert.Equal(0, applier.Calls);
    }

    [Fact]
    public void Application_AtDue_PropagatesTheApplierResult()
    {
        var effect = Effect(dueAt: new SimulationInstant(20));
        var expected = ActivityResult.Completed(new IDomainEvent[] { NewEvent() });
        var applier = new FakeApplier { Result = expected };

        var result = DeferredActivityEffectApplication.Apply(
            effect, new SimulationInstant(20), applier);

        Assert.Same(expected, result);
        Assert.Equal(1, applier.Calls);
    }

    [Fact]
    public void Application_PropagatesMissingReferenceRefusal()
    {
        var effect = Effect(dueAt: new SimulationInstant(20));
        var expected = ActivityResult.Refused(new Error(
            "content.not_found", "The effect content is absent.", ErrorSeverity.Error));
        var applier = new FakeApplier { Result = expected };

        var result = DeferredActivityEffectApplication.Apply(
            effect, new SimulationInstant(20), applier);

        Assert.Same(expected, result);
        Assert.Equal("content.not_found", result.Error?.Code);
        Assert.Equal(1, applier.Calls);
    }

    [Fact]
    public void Application_ContainsApplierExceptions()
    {
        var effect = Effect(dueAt: new SimulationInstant(20));
        var applier = new FakeApplier
        {
            Exception = new InvalidOperationException("boom")
        };

        var result = DeferredActivityEffectApplication.Apply(
            effect, new SimulationInstant(20), applier);

        Assert.Equal(ActivityResultStatus.Failed, result.Status);
        Assert.Equal("activity.effect_application_failed", result.Error?.Code);
        Assert.Contains("boom", result.Error?.Details ?? string.Empty);
    }

    [Fact]
    public void Application_ContainsCancellationRaisedByApplier()
    {
        var effect = Effect(dueAt: new SimulationInstant(20));
        using var cancellation = new CancellationTokenSource();
        var applier = new FakeApplier
        {
            Exception = new OperationCanceledException(),
            CancellationDuringApply = cancellation
        };

        var result = DeferredActivityEffectApplication.Apply(
            effect, new SimulationInstant(20), applier, cancellation.Token);

        Assert.Equal(ActivityResultStatus.Refused, result.Status);
        Assert.Equal("activity.effect_cancelled", result.Error?.Code);
        Assert.Equal(1, applier.Calls);
    }

    [Fact]
    public void Application_RefusesANullApplierResult()
    {
        var effect = Effect(dueAt: new SimulationInstant(20));
        var applier = new FakeApplier { ReturnNull = true };

        var result = DeferredActivityEffectApplication.Apply(
            effect, new SimulationInstant(20), applier);

        Assert.Equal(ActivityResultStatus.Failed, result.Status);
        Assert.Equal("activity.effect_application_failed", result.Error?.Code);
    }

    [Fact]
    public void Application_RejectsNegativeTimeAndMissingArguments()
    {
        var effect = Effect(dueAt: new SimulationInstant(20));
        var applier = new FakeApplier();

        var negative = DeferredActivityEffectApplication.Apply(
            effect, new SimulationInstant(-1), applier);

        Assert.Equal(ActivityResultStatus.Refused, negative.Status);
        Assert.Equal("activity.effect_invalid_instant", negative.Error?.Code);
        Assert.Equal(0, applier.Calls);
        Assert.Throws<ArgumentNullException>(() =>
            DeferredActivityEffectApplication.Apply(effect, SimulationInstant.Zero, null!));
        Assert.Throws<ArgumentNullException>(() =>
            DeferredActivityEffectApplication.Apply(null!, SimulationInstant.Zero, applier));
    }

    private static ActivityContext Context(long instant = 10)
        => new(
            new ActivityDefinition(ContentId.Parse("activity.forge"), 1),
            SessionId.New(), EntityId.New(), new SimulationInstant(instant), EntityId.New());

    private static DeferredActivityEffect Effect(
        EventId? id = null,
        int version = 1,
        ActivityContext? context = null,
        SimulationInstant? dueAt = null,
        Guid? correlationId = null,
        ContentId? effect = null,
        IReadOnlyDictionary<string, string>? parameters = null)
    {
        var actualContext = context ?? Context();
        return new DeferredActivityEffect(
            id ?? EventId.New(), version, actualContext,
            dueAt ?? new SimulationInstant(actualContext.Instant.Ticks + 5),
            correlationId ?? Guid.NewGuid(),
            effect ?? ContentId.Parse("effect.forge"), parameters);
    }

    private static EventId Id(int value)
        => new(new Guid(value, 0, 0, new byte[8]));

    private static IDomainEvent NewEvent()
        => new TestEvent(
            EventId.New(), 1, SimulationInstant.Zero, SessionId.New(), Guid.NewGuid());

    private sealed record TestEvent(
        EventId Id,
        int Version,
        SimulationInstant OccurredAt,
        SessionId SessionId,
        Guid CorrelationId) : IDomainEvent;

    private sealed class FakeApplier : IDeferredActivityEffectApplier
    {
        public int Calls { get; private set; }
        public ActivityResult? Result { get; init; }
        public Exception? Exception { get; init; }
        public bool ReturnNull { get; init; }
        public CancellationTokenSource? CancellationDuringApply { get; init; }

        public ActivityResult Apply(
            DeferredActivityEffect effect,
            SimulationInstant appliedAt,
            CancellationToken cancellationToken)
        {
            Calls++;
            CancellationDuringApply?.Cancel();
            if (Exception is not null)
                throw Exception;
            return ReturnNull ? null! : Result ?? ActivityResult.Completed();
        }
    }
}
