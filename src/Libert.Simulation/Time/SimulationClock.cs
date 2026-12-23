using Libert.Core.Time;

namespace Libert.Simulation.Time;

/// <summary>
/// Owns the monotonic simulation instant and the fixed-step time accumulator
/// for one session. It never reads a wall clock or executes simulation systems.
/// Other libraries can only read it: the session coordinator makes it advance.
/// </summary>
public sealed class SimulationClock
{
    public static SimulationDuration DefaultStep { get; } =
        new(TimeSpan.TicksPerSecond);

    private decimal _pendingTicks;

    public SimulationInstant CurrentInstant { get; private set; }
    public SimulationDuration Step { get; }
    public SimulationSpeed Speed { get; private set; }

    /// <summary>
    /// Whole 100-nanosecond ticks waiting to be simulated. Fractional ticks
    /// remain preserved separately and are never rounded away.
    /// </summary>
    public SimulationDuration PendingDuration
        => new(checked((long)decimal.Floor(_pendingTicks)));

    /// <summary>Fractional 100-nanosecond tick retained by the accumulator.</summary>
    public decimal PendingFractionalTicks
        => _pendingTicks - decimal.Floor(_pendingTicks);

    public bool CanCompleteTick => _pendingTicks >= Step.Ticks;

    public SimulationClock(
        SimulationDuration? step = null,
        SimulationSpeed? initialSpeed = null,
        SimulationInstant? initialInstant = null)
    {
        var effectiveStep = step ?? DefaultStep;
        if (effectiveStep.Ticks <= 0)
            throw new ArgumentOutOfRangeException(
                nameof(step), "The fixed simulation step must be positive.");

        var effectiveInstant = initialInstant ?? SimulationInstant.Zero;
        if (effectiveInstant.Ticks < 0)
            throw new ArgumentOutOfRangeException(
                nameof(initialInstant), "The initial simulation instant cannot be negative.");

        Step = effectiveStep;
        CurrentInstant = effectiveInstant;
        Speed = initialSpeed ?? SimulationSpeed.Normal;
    }

    /// <summary>
    /// Changes the multiplier for future elapsed-time contributions.
    /// Time already accumulated is not recalculated.
    /// </summary>
    internal void SetSpeed(SimulationSpeed speed) => Speed = speed;

    /// <summary>
    /// Replaces the instant, the pending time and the speed with the values of a
    /// capture, all at once. Validations happen before any change, so a refused
    /// restore leaves the clock untouched.
    /// </summary>
    internal void Restore(
        SimulationInstant instant,
        SimulationDuration pendingDuration,
        decimal pendingFractionalTicks,
        SimulationSpeed speed)
    {
        if (instant.Ticks < 0)
            throw new ArgumentOutOfRangeException(
                nameof(instant), "The captured simulation instant cannot be negative.");
        if (pendingDuration.IsNegative)
            throw new ArgumentOutOfRangeException(
                nameof(pendingDuration), "The captured pending duration cannot be negative.");
        if (pendingFractionalTicks < 0m || pendingFractionalTicks >= 1m)
            throw new ArgumentOutOfRangeException(
                nameof(pendingFractionalTicks),
                "The captured pending fraction must be at least zero and less than one tick.");

        var pendingTicks = pendingDuration.Ticks + pendingFractionalTicks;
        var remainingTimeline = long.MaxValue - instant.Ticks;
        if (pendingTicks > remainingTimeline)
            throw new OverflowException(
                "The captured simulation time exceeds the supported timeline.");

        CurrentInstant = instant;
        _pendingTicks = pendingTicks;
        Speed = speed;
    }

    /// <summary>
    /// Adds a non-negative monotonic elapsed duration using the current speed.
    /// Decimal arithmetic preserves sub-tick fractions across repeated calls.
    /// </summary>
    internal void Accumulate(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(
                nameof(elapsed), "Elapsed monotonic time cannot be negative.");

        if (elapsed == TimeSpan.Zero || Speed.Factor == 0m)
            return;

        var contribution = checked((decimal)elapsed.Ticks * Speed.Factor);
        var updatedPending = checked(_pendingTicks + contribution);

        var remainingTimeline = long.MaxValue - CurrentInstant.Ticks;
        if (updatedPending > remainingTimeline)
            throw new OverflowException(
                "The accumulated simulation time exceeds the supported timeline.");

        _pendingTicks = updatedPending;
    }

    /// <summary>
    /// Commits exactly one fixed tick after its systems have completed
    /// successfully. Returns false without changing state when no full tick is pending.
    /// </summary>
    internal bool TryCompleteTick(out SimulationInstant completedInstant)
    {
        if (!CanCompleteTick)
        {
            completedInstant = CurrentInstant;
            return false;
        }

        var nextInstant = CurrentInstant + Step;
        _pendingTicks -= Step.Ticks;
        CurrentInstant = nextInstant;
        completedInstant = nextInstant;
        return true;
    }
}
