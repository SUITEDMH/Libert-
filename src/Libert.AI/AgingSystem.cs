using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Economy;
using Libert.Simulation.Systems;

namespace Libert.AI;

/// <summary>
/// Life-cycle rules deferred by <see cref="HealthSystem"/>: each simulated
/// second, a character whose age reached the era's lifespan dies once
/// (death fact in the life history, health pinned at0), a character whose
/// health already sits at0 without a fact dies too, and a recorded death
/// is never undone. The lifespan arrives from the era content, so the
/// clock of a life is a rule of the epoch, not a constant of the engine
/// (ARCH-001 §9). One crossing to zero asks for the pause, exactly like
/// the needs coupling, and never re-asks on later runs. When the deceased
/// is a family Head, the same pass also invokes the Characters succession
/// command, including when restoring an already-dead Head. The command uses an
/// eligible explicit heir first and then its descendant fallback. After death
/// and authority, the Economy inheritance command settles any personal stock
/// according to the family patrimony or the persisted testament.
/// </summary>
public sealed class AgingSystem : ISimulationSystem
{
    /// <summary>Kind of the death fact recorded once per life.</summary>
    public static readonly ContentId DeathKind = CharacterLife.DeathKind;

    private readonly EntityStore _store;
    private readonly int _lifespanYears;
    private readonly DomainEventDispatcher? _events;

    public AgingSystem(
        EntityStore store, int lifespanYears,
        DomainEventDispatcher? events = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (lifespanYears < 1)
            throw new ArgumentOutOfRangeException(nameof(lifespanYears),
                "A lifespan needs at least one year.");
        _store = store;
        _lifespanYears = lifespanYears;
        _events = events;
    }

    public SystemDescriptor Descriptor { get; } = new(
        ContentId.Parse("ai.aging"),
        contractVersion: 1,
        SimulationPhase.ScheduledSystems,
        SystemPriority.Normal,
        interval: new SimulationDuration(TimeSpan.TicksPerSecond));

    public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
        => ValueTask.FromResult(Result.Success());

    public SystemExecutionResult Execute(in SimulationStepContext context)
    {
        var pauseRequested = false;
        foreach (var id in _store.With<CharacterIdentity>())
        {
            var identity = _store.Get<CharacterIdentity>(id);
            if (identity.IsFailure)
                return SystemExecutionResult.Failed(identity.Error!);

            var history = History.Entries(_store, id);
            if (history.IsFailure)
                return SystemExecutionResult.Failed(history.Error!);
            var alreadyDead = history.Value.Any(entry =>
                entry.Kind == DeathKind);

            var vitals = _store.Get<VitalAttributes>(id);
            if (vitals.IsFailure)
                return SystemExecutionResult.Failed(vitals.Error!);

            if (alreadyDead)
            {
                // A recorded death is final: whatever raised the health
                // back up is rolled down on every run.
                if (vitals.Value.Health != 0)
                {
                    var pinned = _store.Set(id, new VitalAttributes(0));
                    if (pinned.IsFailure)
                        return SystemExecutionResult.Failed(pinned.Error!);
                }

                // A restored save can contain a dead head whose succession was
                // not resolved yet. Retry the owner command without recording
                // another death or asking for another pause.
                var restoredSuccession = Succession.TransferOnDeath(
                    _store, id, context.Instant, _events, context.SessionId);
                if (restoredSuccession.IsFailure)
                    return SystemExecutionResult.Failed(restoredSuccession.Error!);

                var restoredInheritance = Inheritance.SettleOnDeath(
                    _store, id, context.Instant);
                if (restoredInheritance.IsFailure)
                    return SystemExecutionResult.Failed(restoredInheritance.Error!);

                continue;
            }

            var age = Ages.Years(_store, id, context.Instant);
            if (age.IsFailure)
                return SystemExecutionResult.Failed(age.Error!);

            var overLifespan = age.Value >= _lifespanYears;
            var healthAtZero = vitals.Value.Health == 0;
            if (!overLifespan && !healthAtZero)
                continue;

            var fact = History.Add(_store, id, context.Instant, DeathKind);
            if (fact.IsFailure)
                return SystemExecutionResult.Failed(fact.Error!);

            if (vitals.Value.Health != 0)
            {
                var pinned = _store.Set(id, new VitalAttributes(0));
                if (pinned.IsFailure)
                    return SystemExecutionResult.Failed(pinned.Error!);
            }

            _events?.Publish(CharacterEvents.Died(
                id, identity.Value.Name, age.Value, context.Instant,
                context.SessionId));

            // Death and succession are separate facts. The death event is
            // queued first, then the Characters module performs its explicit
            // transfer command; observers therefore see death before authority.
            var succession = Succession.TransferOnDeath(
                _store, id, context.Instant, _events, context.SessionId);
            if (succession.IsFailure)
                return SystemExecutionResult.Failed(succession.Error!);

            // Inheritance is a separate, retryable fact after death and
            // authority. Its own transaction protects every stock on refusal.
            var inheritance = Inheritance.SettleOnDeath(
                _store, id, context.Instant);
            if (inheritance.IsFailure)
                return SystemExecutionResult.Failed(inheritance.Error!);

            // The first crossing to zero pauses, later runs stay silent.
            pauseRequested = true;
        }

        return pauseRequested
            ? SystemExecutionResult.CompletedWithPauseRequest()
            : SystemExecutionResult.Completed();
    }

    public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
        => ValueTask.FromResult(Result.Success());
}
