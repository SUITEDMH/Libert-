using Libert.Core.Time;

namespace Libert.Simulation.Time;

/// <summary>Observable outcome and workload metrics for one loop update.</summary>
public readonly record struct SimulationLoopUpdateResult(
    int TicksExecuted,
    SimulationDuration PendingDuration,
    bool IsBehind,
    bool TickLimitReached,
    bool TimeBudgetReached,
    TimeSpan ElapsedUpdateDuration,
    SimulationSpeed RequestedSpeed,
    decimal? EffectiveSpeedFactor);
