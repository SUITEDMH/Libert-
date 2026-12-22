namespace Libert.Simulation.Time;

/// <summary>
/// Measures the speed a session really achieves, against the host time it received
/// and not against the time spent computing. The average covers the last half
/// second at least and about one second at most.
/// </summary>
internal sealed class SimulationSpeedMeter
{
    private const long HalfWindowTicks = TimeSpan.TicksPerSecond / 2;

    private Position _now;
    private Position _recent;
    private Position _start;

    /// <param name="simulatedTicks">Simulated time already reached by the clock.</param>
    public SimulationSpeedMeter(decimal simulatedTicks)
        => _start = _recent = _now = new Position(0m, simulatedTicks);

    /// <summary>Null until some host time has been received.</summary>
    public decimal? Factor
        => _now.HostTicks > _start.HostTicks
            ? Math.Max(0m, (_now.SimulatedTicks - _start.SimulatedTicks)
                / (_now.HostTicks - _start.HostTicks))
            : null;

    /// <summary>Records the simulated time reached after some more host time.</summary>
    public void Record(TimeSpan hostElapsed, decimal simulatedTicks)
    {
        _now = new Position(_now.HostTicks + hostElapsed.Ticks, simulatedTicks);
        if (_now.HostTicks - _recent.HostTicks >= HalfWindowTicks)
            (_start, _recent) = (_recent, _now);
    }

    /// <summary>Forgets the past, for instance when the requested speed changes.</summary>
    public void Restart() => _start = _recent = _now;

    private readonly record struct Position(decimal HostTicks, decimal SimulatedTicks);
}
