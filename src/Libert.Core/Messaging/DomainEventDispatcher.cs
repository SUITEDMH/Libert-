namespace Libert.Core.Messaging;

/// <summary>
/// Synchronous, single-threaded dispatcher. Events published during dispatch are
/// retained for the next call to <see cref="DispatchPending"/>.
/// </summary>
public sealed class DomainEventDispatcher
{
    private readonly List<Subscription> _subscriptions = [];
    private readonly Queue<IDomainEvent> _pendingEvents = new();
    private long _nextSequence;
    private bool _isDispatching;

    /// <summary>
    /// Subscribes a handler. Lower order values run first; registration sequence
    /// breaks ties deterministically.
    /// </summary>
    public IDisposable Subscribe<TEvent>(
        string subscriberId,
        int order,
        Action<TEvent> handler)
        where TEvent : IDomainEvent
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subscriberId);
        ArgumentNullException.ThrowIfNull(handler);

        if (_subscriptions.Any(subscription =>
                subscription.EventType == typeof(TEvent) &&
                string.Equals(subscription.SubscriberId, subscriberId, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException(
                $"Subscriber '{subscriberId}' is already registered for {typeof(TEvent).Name}.");
        }

        var subscription = new Subscription(
            typeof(TEvent),
            subscriberId,
            order,
            _nextSequence++,
            domainEvent => handler((TEvent)domainEvent));

        _subscriptions.Add(subscription);
        return new SubscriptionToken(this, subscription);
    }

    /// <summary>
    /// Queues an event for synchronous delivery during a later dispatch pass.
    /// </summary>
    public void Publish(IDomainEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        _pendingEvents.Enqueue(domainEvent);
    }

    /// <summary>
    /// Dispatches only the events pending at the beginning of this pass.
    /// Events published by handlers remain queued for the next pass.
    /// </summary>
    public IReadOnlyList<EventDispatchFailure> DispatchPending()
    {
        if (_isDispatching)
            throw new InvalidOperationException("Event dispatch is not reentrant.");

        var eventCount = _pendingEvents.Count;
        if (eventCount == 0)
            return [];

        var failures = new List<EventDispatchFailure>();
        _isDispatching = true;

        try
        {
            for (var eventIndex = 0; eventIndex < eventCount; eventIndex++)
            {
                var domainEvent = _pendingEvents.Dequeue();
                var handlers = _subscriptions
                    .Where(subscription => subscription.EventType.IsInstanceOfType(domainEvent))
                    .OrderBy(subscription => subscription.Order)
                    .ThenBy(subscription => subscription.Sequence)
                    .ToArray();

                foreach (var subscription in handlers)
                {
                    // A previous handler of this event may have removed it.
                    if (!subscription.IsActive)
                        continue;

                    try
                    {
                        subscription.Invoke(domainEvent);
                    }
                    catch (Exception exception)
                    {
                        failures.Add(new EventDispatchFailure(
                            domainEvent.Id,
                            domainEvent.GetType(),
                            subscription.SubscriberId,
                            exception));
                    }
                }
            }
        }
        finally
        {
            _isDispatching = false;
        }

        return failures;
    }

    private void Unsubscribe(Subscription subscription)
    {
        _subscriptions.Remove(subscription);
        subscription.IsActive = false;
    }

    private sealed record Subscription(
        Type EventType,
        string SubscriberId,
        int Order,
        long Sequence,
        Action<IDomainEvent> Invoke)
    {
        public bool IsActive { get; set; } = true;
    }

    private sealed class SubscriptionToken(
        DomainEventDispatcher dispatcher,
        Subscription subscription) : IDisposable
    {
        private DomainEventDispatcher? _dispatcher = dispatcher;

        public void Dispose()
        {
            _dispatcher?.Unsubscribe(subscription);
            _dispatcher = null;
        }
    }
}
