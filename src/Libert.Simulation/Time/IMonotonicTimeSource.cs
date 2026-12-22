namespace Libert.Simulation.Time;

/// <summary>Provides monotonic timestamps for measuring update work budgets.</summary>
public interface IMonotonicTimeSource
{
    long GetTimestamp();

    TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp);
}
