using Libert.Core.Time;

namespace Libert.Simulation.Time;

/// <summary>Observable outcome and workload metrics for one loop update.</summary>
/// <param name="ElapsedUpdateDuration">Computing time spent by this update.</param>
/// <param name="RequestedSpeed">Speed asked by the host.</param>
/// <param name="EffectiveSpeedFactor">
/// Speed really achieved over about the last second of host time. It equals the
/// requested one while the loop keeps up, and is null before any host time.
/// </param>
public readonly record struct SimulationLoopUpdateResult(
    int TicksExecuted,
    SimulationDuration PendingDuration,
    bool IsBehind,
    bool TickLimitReached,
    bool TimeBudgetReached,
    TimeSpan ElapsedUpdateDuration,
    SimulationSpeed RequestedSpeed,
    decimal? EffectiveSpeedFactor);
