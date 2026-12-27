using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Systems;

namespace Libert.AI;

/// <summary>
/// The needs-to-health coupling: every simulated second, a starving or
/// exhausted character loses health, a character under no stress recovers
/// it toward the maximum, and the value never leaves 0..100. Death is not
/// handled here — health at 0 means dying, and the life-cycle rules come
/// with the first universe. The moment a character first drops to 0 the
/// system asks the session to pause (ARCH-005 §6): a dying character is a
/// grave event the host should see before time runs on. Characters without
/// vitals are untouched; a character without needs is never stressed, so it
/// only recovers. The state itself is the Characters module's
/// <see cref="VitalAttributes"/>: this system reads needs, writes health,
/// and the entity store captures the result with everything else.
/// </summary>
public sealed class HealthSystem : ISimulationSystem
{
    public const int HealthLostPerRun = 1;
    public const int HealthGainedPerRun = 1;

    private readonly EntityStore _store;

    public HealthSystem(EntityStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    public SystemDescriptor Descriptor { get; } = new(
        ContentId.Parse("ai.health"),
        contractVersion: 1,
        SimulationPhase.ScheduledSystems,
        SystemPriority.Normal,
        interval: new SimulationDuration(TimeSpan.TicksPerSecond),
        dependencies: new[] { ContentId.Parse("ai.needs") },
        allowMissingFromLegacyCapture: true);

    public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
        => ValueTask.FromResult(Result.Success());

    public SystemExecutionResult Execute(in SimulationStepContext context)
    {
        var pauseRequested = false;
        foreach (var id in _store.With<VitalAttributes>())
        {
            var vitals = _store.Get<VitalAttributes>(id);
            if (vitals.IsFailure)
                return SystemExecutionResult.Failed(vitals.Error!);

            var needs = _store.Get<Needs>(id);
            bool stressed;
            if (needs.IsSuccess)
                stressed = needs.Value.Hunger >= Needs.MaxValue
                    || needs.Value.Energy <= 0;
            else if (needs.Error?.Code == "entity.component_missing")
                stressed = false;
            else
                return SystemExecutionResult.Failed(needs.Error!);

            var current = vitals.Value.Health;

            // A recorded death is final: the needs coupling may not revive
            // it (the life-cycle rules of AgingSystem own that boundary).
            var history = History.Entries(_store, id);
            if (history.IsFailure)
                return SystemExecutionResult.Failed(history.Error!);
            if (history.Value.Any(entry => entry.Kind == AgingSystem.DeathKind))
            {
                if (current != 0)
                {
                    var pinned = _store.Set(id, new VitalAttributes(0));
                    if (pinned.IsFailure)
                        return SystemExecutionResult.Failed(pinned.Error!);
                }

                continue;
            }

            var next = Math.Clamp(
                stressed
                    ? current - HealthLostPerRun
                    : current + HealthGainedPerRun,
                0, VitalAttributes.MaxHealth);
            if (next == current)
                continue;

            var stored = _store.Set(id, new VitalAttributes(next));
            if (stored.IsFailure)
                return SystemExecutionResult.Failed(stored.Error!);

            // Only the crossing to zero asks for the pause: a character that
            // stays at zero must not re-pause the session on every resume.
            if (current > 0 && next == 0)
                pauseRequested = true;
        }

        return pauseRequested
            ? SystemExecutionResult.CompletedWithPauseRequest()
            : SystemExecutionResult.Completed();
    }

    public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
        => ValueTask.FromResult(Result.Success());
}
