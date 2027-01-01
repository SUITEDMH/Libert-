using System.Collections.Immutable;
using Libert.Core.Identity;
using Libert.Core.Time;

namespace Libert.Core.Activities;

/// <summary>
/// An immutable description of an effect scheduled by an activity invocation.
/// The effect contains data only: it never stores an execution callback.
/// </summary>
public sealed record DeferredActivityEffect
{
    public DeferredActivityEffect(
        EventId id,
        int version,
        ActivityContext context,
        SimulationInstant dueAt,
        Guid correlationId,
        ContentId effectId,
        IReadOnlyDictionary<string, string>? parameters = null)
    {
        if (id.IsEmpty)
            throw new ArgumentException("A non-empty effect ID is required.", nameof(id));
        if (version <= 0)
            throw new ArgumentOutOfRangeException(nameof(version),
                "An effect definition version must be positive.");
        if (!IsValidContext(context))
            throw new ArgumentException("A valid activity context is required.", nameof(context));
        if (dueAt.Ticks < context.Instant.Ticks)
            throw new ArgumentOutOfRangeException(nameof(dueAt),
                "An effect cannot be due before its activity invocation.");
        if (correlationId == Guid.Empty)
            throw new ArgumentException("A non-empty correlation ID is required.", nameof(correlationId));
        if (!ContentId.TryParse(effectId.Value, out _))
            throw new ArgumentException("A valid effect content ID is required.", nameof(effectId));

        Id = id;
        Version = version;
        Context = context;
        DueAt = dueAt;
        CorrelationId = correlationId;
        EffectId = effectId;
        Parameters = CopyParameters(parameters);
    }

    public EventId Id { get; }
    public int Version { get; }
    public ActivityContext Context { get; }
    public SimulationInstant DueAt { get; }
    public Guid CorrelationId { get; }
    public ContentId EffectId { get; }
    public ImmutableDictionary<string, string> Parameters { get; }

    private static bool IsValidContext(ActivityContext context)
        => context.Definition is not null
            && !context.SessionId.IsEmpty
            && !context.Actor.IsEmpty
            && context.Instant.Ticks >= 0
            && (context.Target is not { } target || !target.IsEmpty);

    private static ImmutableDictionary<string, string> CopyParameters(
        IReadOnlyDictionary<string, string>? parameters)
    {
        if (parameters is null || parameters.Count == 0)
            return ImmutableDictionary.Create<string, string>(StringComparer.Ordinal);

        var copy = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in parameters)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) || pair.Value is null)
                throw new ArgumentException(
                    "Effect parameter keys must be non-blank and values non-null.",
                    nameof(parameters));
            if (!copy.TryAdd(pair.Key, pair.Value))
                throw new ArgumentException(
                    "Effect parameter keys must be unique.", nameof(parameters));
        }
        return copy.ToImmutableDictionary(StringComparer.Ordinal);
    }
}
