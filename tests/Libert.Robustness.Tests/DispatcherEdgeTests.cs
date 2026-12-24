using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Time;

namespace Libert.Robustness.Tests;

/// <summary>
/// Second robustness wave, dispatcher angle: inheritance, subscriptions made
/// or removed while a dispatch is running. The snapshot taken per event
/// decides who may hear it; later subscriptions must wait for the next event.
/// </summary>
public sealed class DispatcherEdgeTests
{
    private static BaseEvent CreateEvent() => new();

    private sealed record BaseEvent(
        EventId Id = default,
        int Version = 1,
        SimulationInstant OccurredAt = default,
        SessionId SessionId = default,
        Guid CorrelationId = default) : IDomainEvent;

    private sealed record DerivedEvent(
        EventId Id = default,
        int Version = 1,
        SimulationInstant OccurredAt = default,
        SessionId SessionId = default,
        Guid CorrelationId = default) : BaseEvent(Id, Version, OccurredAt, SessionId, CorrelationId);

    [Fact]
    public void DerivedEvent_ReachesBaseTypeAndDerivedSubscribers()
    {
        var dispatcher = new DomainEventDispatcher();
        var calls = new List<string>();

        using var baseSubscriber = dispatcher.Subscribe<BaseEvent>(
            "base", 10, _ => calls.Add("base"));
        using var derivedSubscriber = dispatcher.Subscribe<DerivedEvent>(
            "derived", 0, _ => calls.Add("derived"));

        dispatcher.Publish(new DerivedEvent());
        dispatcher.Publish(new BaseEvent());
        dispatcher.DispatchPending();

        // Derived event first (both, by order), then the plain base event
        // reaches only the base subscriber.
        Assert.Equal(["derived", "base", "base"], calls);
    }

    [Fact]
    public void SubscriptionAddedDuringDispatch_WaitsForTheNextEvent()
    {
        var dispatcher = new DomainEventDispatcher();
        var lateCalls = 0;
        IDisposable? late = null;

        using var first = dispatcher.Subscribe<BaseEvent>("first", 0, _ =>
        {
            late ??= dispatcher.Subscribe<BaseEvent>("late", 1, _ => lateCalls++);
        });

        dispatcher.Publish(CreateEvent());
        dispatcher.DispatchPending();

        Assert.Equal(0, lateCalls);

        dispatcher.Publish(CreateEvent());
        dispatcher.DispatchPending();

        Assert.Equal(1, lateCalls);
        late?.Dispose();
    }

    [Fact]
    public void SelfUnsubscribeDuringDispatch_StopsOnlyFutureEvents()
    {
        var dispatcher = new DomainEventDispatcher();
        var calls = 0;
        IDisposable? self = null;

        self = dispatcher.Subscribe<BaseEvent>("self", 0, _ =>
        {
            calls++;
            self?.Dispose();
        });

        dispatcher.Publish(CreateEvent());
        dispatcher.DispatchPending();
        Assert.Equal(1, calls);

        dispatcher.Publish(CreateEvent());
        dispatcher.DispatchPending();
        Assert.Equal(1, calls);
    }

    [Fact]
    public void SameSubscriberId_IsAllowedForDifferentEventTypes()
    {
        var dispatcher = new DomainEventDispatcher();

        using var baseSubscription = dispatcher.Subscribe<BaseEvent>("shared", 0, _ => { });
        using var derivedSubscription = dispatcher.Subscribe<DerivedEvent>("shared", 0, _ => { });

        dispatcher.Publish(new DerivedEvent());
        Assert.Empty(dispatcher.DispatchPending());
    }
}
