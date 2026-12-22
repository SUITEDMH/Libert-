namespace Libert.Simulation.Time;

/// <summary>
/// Exact simulation speed multiplier. Zero disables new time accumulation;
/// pausing the session remains the responsibility of the session lifecycle.
/// </summary>
public readonly record struct SimulationSpeed
{
    public const decimal MaximumFactor = 100m;

    public decimal Factor { get; }

    public static SimulationSpeed Paused { get; } = new(0m);
    public static SimulationSpeed Quarter { get; } = new(0.25m);
    public static SimulationSpeed Normal { get; } = new(1m);
    public static SimulationSpeed Fast { get; } = new(5m);
    public static SimulationSpeed VeryFast { get; } = new(20m);
    public static SimulationSpeed Accelerated { get; } = new(100m);

    public SimulationSpeed(decimal factor)
    {
        if (factor < 0m || factor > MaximumFactor)
            throw new ArgumentOutOfRangeException(
                nameof(factor),
                $"Simulation speed must be between 0 and {MaximumFactor}.");

        Factor = factor;
    }

    public override string ToString() => $"{Factor}x";
}
