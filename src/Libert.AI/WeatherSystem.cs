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
/// Season and weather of the session: the season turns with the
/// simulated clock every era-defined number of days, the weather is
/// drawn once a day from the session's own random stream (no global
/// generator), and both turns are published as domain events for whoever
/// listens (ARCH-001 §12). Views read the climate component; the rules
/// that will make weather matter come with their era systems.
/// </summary>
public sealed class WeatherSystem : ISimulationSystem
{
    private const double RainShare = 0.30;
    private const double StormShare = 0.10;

    private readonly EntityStore _store;
    private readonly SimulationRandomness _randomness;
    private readonly DomainEventDispatcher? _events;
    private readonly int _daysPerSeason;

    public WeatherSystem(
        EntityStore store,
        SimulationRandomness randomness,
        DomainEventDispatcher? events = null,
        int daysPerSeason = 3)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(randomness);
        if (daysPerSeason < 1)
            throw new ArgumentOutOfRangeException(nameof(daysPerSeason),
                "A season needs at least one day.");
        _store = store;
        _randomness = randomness;
        _events = events;
        _daysPerSeason = daysPerSeason;
    }

    public SystemDescriptor Descriptor { get; } = new(
        ContentId.Parse("ai.weather"),
        contractVersion: 1,
        SimulationPhase.ScheduledSystems,
        SystemPriority.Normal,
        interval: new SimulationDuration(TimeSpan.TicksPerDay));

    public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
        => ValueTask.FromResult(Result.Success());

    public SystemExecutionResult Execute(in SimulationStepContext context)
    {
        var dayIndex = context.Instant.Ticks / TimeSpan.TicksPerDay;
        var season = (Season)((dayIndex / _daysPerSeason) % 4);

        var random = _randomness.ForSystem(Descriptor.Id);
        var roll = random.NextDouble();
        var weather = roll < RainShare
            ? WeatherKind.Rain
            : roll < RainShare + StormShare
                ? WeatherKind.Storm
                : WeatherKind.Clear;

        foreach (var id in _store.With<Climate>())
        {
            var current = _store.Get<Climate>(id);
            if (current.IsFailure)
                return SystemExecutionResult.Failed(current.Error!);
            if (current.Value.Season == season
                && current.Value.Weather == weather)
                continue;

            var updated = _store.Set(id, new Climate(season, weather));
            if (updated.IsFailure)
                return SystemExecutionResult.Failed(updated.Error!);

            if (current.Value.Season != season)
                _events?.Publish(ClimateEvents.SeasonTurn(
                    current.Value.Season, season, context.Instant,
                    context.SessionId));
            if (current.Value.Weather != weather)
                _events?.Publish(ClimateEvents.WeatherTurn(
                    current.Value.Weather, weather, context.Instant,
                    context.SessionId));
        }

        return SystemExecutionResult.Completed();
    }

    public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
        => ValueTask.FromResult(Result.Success());
}
