using System.Collections.Immutable;
using Libert.Core.Activities;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Simulation.Activities;

/// <summary>
/// Persistent, immutable pending effects owned by one actor entity. The queue is
/// data only; application ports live in the composition root.
/// </summary>
public sealed record DeferredActivityEffectQueue(
    ImmutableArray<DeferredActivityEffect> Effects) : IEntityComponent
{
    public static DeferredActivityEffectQueue Empty { get; } =
        new(ImmutableArray<DeferredActivityEffect>.Empty);

    public DeferredActivityEffectQueue Add(DeferredActivityEffect effect)
    {
        ArgumentNullException.ThrowIfNull(effect);
        var effects = Effects.IsDefaultOrEmpty
            ? ImmutableArray.Create(effect)
            : Effects.Add(effect);
        return new DeferredActivityEffectQueue(effects);
    }

    public DeferredActivityEffectQueue Remove(EventId id)
    {
        if (Effects.IsDefaultOrEmpty)
            return this;
        for (var index = 0; index < Effects.Length; index++)
        {
            if (Effects[index].Id != id)
                continue;
            return new DeferredActivityEffectQueue(Effects.RemoveAt(index));
        }
        return this;
    }

    public Result Validate()
    {
        if (Effects.IsDefault)
            return Failure("activities.queue_invalid",
                "The deferred effect queue is not initialized.");

        var ids = new HashSet<EventId>();
        foreach (var effect in Effects)
        {
            if (effect is null)
                return Failure("activities.queue_invalid",
                    "The deferred effect queue contains a null effect.");
            if (!ids.Add(effect.Id))
                return Failure("activities.queue_duplicate_effect",
                    $"Deferred effect '{effect.Id}' appears twice in one queue.");
            if (effect.Context.Actor.IsEmpty
                || effect.Context.SessionId.IsEmpty
                || effect.Context.Instant.Ticks < 0
                || effect.DueAt.Ticks < effect.Context.Instant.Ticks)
                return Failure("activities.queue_invalid",
                    $"Deferred effect '{effect.Id}' has an invalid context or deadline.");
        }
        return Result.Success();
    }

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));
}
