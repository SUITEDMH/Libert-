using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Time;

namespace Libert.Core.Tests.Messaging;

public sealed class DomainEventContractTests
{
    [Fact]
    public void DomainEvent_ExposesTraceableImmutableMetadata()
    {
        IDomainEvent domainEvent = new TestDomainEvent(
            EventId.New(),
            1,
            new SimulationInstant(42),
            SessionId.New(),
            Guid.NewGuid());

        Assert.False(domainEvent.Id.IsEmpty);
        Assert.Equal(1, domainEvent.Version);
        Assert.Equal(new SimulationInstant(42), domainEvent.OccurredAt);
        Assert.False(domainEvent.SessionId.IsEmpty);
        Assert.NotEqual(Guid.Empty, domainEvent.CorrelationId);
    }

    private sealed record TestDomainEvent(
        EventId Id,
        int Version,
        SimulationInstant OccurredAt,
        SessionId SessionId,
        Guid CorrelationId) : IDomainEvent;
}
