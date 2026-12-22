namespace Libert.Core.Time;

public readonly record struct SimulationDuration(long Ticks)
{
    public static SimulationDuration Zero => new(0);
    public bool IsNegative => Ticks < 0;
}
