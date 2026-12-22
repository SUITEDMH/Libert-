using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Time;

namespace Libert.Core.Tests.Messaging;

public sealed class DomainEventDispatcherTests
{
    [Fact]
    public void DispatchPending_UsesOrderThenRegistrationSequence()
    {
        var dispatcher = new DomainEventDispatcher();
        var calls = new List<string>();

        using var first = dispatcher.Subscribe<TestDomainEvent>(
            "first", 10, _ => calls.Add("first"));
        using var second = dispatcher.Subscribe<TestDomainEvent>(
            "second", 0, _ => calls.Add("second"));
        using var third = dispatcher.Subscribe<TestDomainEvent>(
            "third", 10, _ => calls.Add("third"));

        dispatcher.Publish(CreateEvent());

        var failures = dispatcher.DispatchPending();

        Assert.Empty(failures);
        Assert.Equal(["second", "first", "third"], calls);
    }

    [Fact]
    public void Subscribe_RejectsDuplicateSubscriberIdForSameEventType()
    {
        var dispatcher = new DomainEventDispatcher();
        using var first = dispatcher.Subscribe<TestDomainEvent>("clock", 0, _ => { });

        Assert.Throws<InvalidOperationException>(() =>
            dispatcher.Subscribe<TestDomainEvent>("clock", 1, _ => { }));
    }

    [Fact]
    public void DispatchPending_DefersEventsPublishedByHandlersToNextPass()
    {
        var dispatcher = new DomainEventDispatcher();
        var calls = new List<Guid>();
        var nestedEvent = CreateEvent();

        using var subscription = dispatcher.Subscribe<TestDomainEvent>(
            "publisher",
            0,
            domainEvent =>
            {
                calls.Add(domainEvent.Id.Value);
                if (domainEvent.Id != nestedEvent.Id)
                    dispatcher.Publish(nestedEvent);
            });

        var firstEvent = CreateEvent();
        dispatcher.Publish(firstEvent);

        dispatcher.DispatchPending();

        Assert.Equal([firstEvent.Id.Value], calls);

        dispatcher.DispatchPending();

        Assert.Equal([firstEvent.Id.Value, nestedEvent.Id.Value], calls);
    }

    [Fact]
    public void DispatchPending_ContinuesAfterSubscriberFailure()
    {
        var dispatcher = new DomainEventDispatcher();
        var laterSubscriberCalled = false;

        using var failing = dispatcher.Subscribe<TestDomainEvent>(
            "failing",
            0,
            _ => throw new InvalidOperationException("Expected test failure."));
        using var succeeding = dispatcher.Subscribe<TestDomainEvent>(
            "succeeding",
            1,
            _ => laterSubscriberCalled = true);

        var publishedEvent = CreateEvent();
        dispatcher.Publish(publishedEvent);

        var failures = dispatcher.DispatchPending();

        Assert.True(laterSubscriberCalled);
        var failure = Assert.Single(failures);
        Assert.Equal(publishedEvent.Id, failure.EventId);
        Assert.Equal("failing", failure.SubscriberId);
        Assert.IsType<InvalidOperationException>(failure.Exception);
    }

    [Fact]
    public void DispatchPending_RefusesANestedCallAndStaysUsable()
    {
        var dispatcher = new DomainEventDispatcher();
        dispatcher.Subscribe<TestDomainEvent>("nested", 0, _ => dispatcher.DispatchPending());

        for (var pass = 0; pass < 2; pass++)
        {
            dispatcher.Publish(CreateEvent());
            Assert.IsType<InvalidOperationException>(Assert.Single(dispatcher.DispatchPending()).Exception);
        }
    }

    [Fact]
    public void DisposeSubscription_DuringADispatchAppliesToTheCurrentEvent()
    {
        var dispatcher = new DomainEventDispatcher();
        var calls = new List<string>();
        IDisposable? second = null;
        IDisposable? itself = null;
        dispatcher.Subscribe<TestDomainEvent>("first", 0, _ =>
        {
            calls.Add("first");
            second!.Dispose();
        });
        second = dispatcher.Subscribe<TestDomainEvent>("second", 1, _ => calls.Add("second"));
        itself = dispatcher.Subscribe<TestDomainEvent>("itself", 2, _ =>
        {
            calls.Add("itself");
            itself!.Dispose();
        });
        dispatcher.Subscribe<TestDomainEvent>("last", 3, _ => calls.Add("last"));

        dispatcher.Publish(CreateEvent());
        Assert.Empty(dispatcher.DispatchPending());
        dispatcher.Publish(CreateEvent());
        Assert.Empty(dispatcher.DispatchPending());

        Assert.Equal(["first", "itself", "last", "first", "last"], calls);
    }

    [Fact]
    public void DisposeSubscription_PreventsFurtherDelivery()
    {
        var dispatcher = new DomainEventDispatcher();
        var calls = 0;
        var subscription = dispatcher.Subscribe<TestDomainEvent>(
            "temporary", 0, _ => calls++);

        subscription.Dispose();
        dispatcher.Publish(CreateEvent());
        dispatcher.DispatchPending();

        Assert.Equal(0, calls);
    }

    private static TestDomainEvent CreateEvent()
        => new(EventId.New(), 1, new SimulationInstant(1),
            SessionId.New(), Guid.NewGuid());

    private sealed record TestDomainEvent(
        EventId Id,
        int Version,
        SimulationInstant OccurredAt,
        SessionId SessionId,
        Guid CorrelationId) : IDomainEvent;
}
