namespace Libert.Core.Time;

public readonly record struct SimulationInstant(long Ticks)
{
    public static SimulationInstant Zero => new(0);

    public static SimulationInstant operator +(
        SimulationInstant instant,
        SimulationDuration duration)
    {
        if (duration.IsNegative)
            throw new ArgumentOutOfRangeException(
                nameof(duration), "Simulation duration cannot be negative.");

        return new SimulationInstant(checked(instant.Ticks + duration.Ticks));
    }

    public static SimulationDuration operator -(
        SimulationInstant later,
        SimulationInstant earlier)
    {
        if (later.Ticks < earlier.Ticks)
            throw new ArgumentOutOfRangeException(
                nameof(earlier), "Simulation time cannot move backwards.");

        return new SimulationDuration(checked(later.Ticks - earlier.Ticks));
    }
}
