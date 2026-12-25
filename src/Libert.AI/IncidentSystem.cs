using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Randomness;
using Libert.Simulation.Systems;
using Libert.World;

namespace Libert.AI;

/// <summary>
/// Incidents of the weather: once a day, if the climate still carries a
/// storm, one roll of the session's stream decides whether the storm
/// strikes every living target (entities with vitality). A strike costs
/// a fixed number of health points, publishes an incident fact for the
/// listeners, and the first crossing to zero asks for the pause exactly
/// like the life-cycle rules do. The strike chance arrives from the era
/// content, so how dangerous a storm is belongs to the epoch
/// (ARCH-001 §12).
/// </summary>
public sealed class IncidentSystem : ISimulationSystem
{
    public const int DamagePerStrike = 5;

    private readonly EntityStore _store;
    private readonly SimulationRandomness _randomness;
    private readonly DomainEventDispatcher? _events;
    private readonly double _stormChance;

    public IncidentSystem(
        EntityStore store,
        SimulationRandomness randomness,
        DomainEventDispatcher? events = null,
        double stormChance = 0.5)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(randomness);
        if (stormChance is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(stormChance),
                "The strike chance lives between0 and1.");
        _store = store;
        _randomness = randomness;
        _events = events;
        _stormChance = stormChance;
    }

    public SystemDescriptor Descriptor { get; } = new(
        ContentId.Parse("ai.incidents"),
        contractVersion: 1,
        SimulationPhase.ScheduledSystems,
        SystemPriority.Normal,
        interval: new SimulationDuration(TimeSpan.TicksPerDay));

    public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
        => ValueTask.FromResult(Result.Success());

    public SystemExecutionResult Execute(in SimulationStepContext context)
    {
        // One climate per world: read its weather before rolling anything.
        var stormy = false;
        foreach (var climateId in _store.With<Climate>())
        {
            var climate = _store.Get<Climate>(climateId);
            if (climate.IsFailure)
                return SystemExecutionResult.Failed(climate.Error!);
            stormy = climate.Value.Weather == WeatherKind.Storm;
            break;
        }

        if (!stormy || _stormChance <= 0)
            return SystemExecutionResult.Completed();

        var random = _randomness.ForSystem(Descriptor.Id);
        if (random.NextDouble() >= _stormChance)
            return SystemExecutionResult.Completed();

        var pauseRequested = false;
        foreach (var id in _store.With<VitalAttributes>())
        {
            var vitals = _store.Get<VitalAttributes>(id);
            if (vitals.IsFailure)
                return SystemExecutionResult.Failed(vitals.Error!);
            if (vitals.Value.Health == 0)
                continue;

            var next = Math.Max(0, vitals.Value.Health - DamagePerStrike);
            var stored = _store.Set(id, new VitalAttributes(next));
            if (stored.IsFailure)
                return SystemExecutionResult.Failed(stored.Error!);

            _events?.Publish(IncidentEvents.Struck(
                IncidentEvents.StormDamage, id, vitals.Value.Health - next,
                context.Instant, context.SessionId));

            if (vitals.Value.Health > 0 && next == 0)
                pauseRequested = true;
        }

        return pauseRequested
            ? SystemExecutionResult.CompletedWithPauseRequest()
            : SystemExecutionResult.Completed();
    }

    public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
        => ValueTask.FromResult(Result.Success());
}
