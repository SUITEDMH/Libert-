namespace Libert.Simulation.Time;

/// <summary>Work limits applied independently to each host update.</summary>
public sealed record SimulationLoopOptions
{
    public const int DefaultMaxTicksPerUpdate = 8;
    public static TimeSpan DefaultMaxUpdateDuration { get; } =
        TimeSpan.FromMilliseconds(4);

    public int MaxTicksPerUpdate { get; }
    public TimeSpan MaxUpdateDuration { get; }

    public SimulationLoopOptions(
        int maxTicksPerUpdate = DefaultMaxTicksPerUpdate,
        TimeSpan? maxUpdateDuration = null)
    {
        if (maxTicksPerUpdate <= 0)
            throw new ArgumentOutOfRangeException(
                nameof(maxTicksPerUpdate), "At least one tick must be allowed per update.");

        var effectiveDuration = maxUpdateDuration ?? DefaultMaxUpdateDuration;
        if (effectiveDuration <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(
                nameof(maxUpdateDuration), "The update time budget must be positive.");

        MaxTicksPerUpdate = maxTicksPerUpdate;
        MaxUpdateDuration = effectiveDuration;
    }
}
