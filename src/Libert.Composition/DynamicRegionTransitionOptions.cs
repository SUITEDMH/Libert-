namespace Libert.Composition;

/// <summary>
/// The proposed atomic commit, before any active-store mutation. The estimator
/// can use these counts to account for both loading and unloading work.
/// </summary>
public sealed record DynamicRegionTransitionWork(int LoadedEntities, int UnloadedEntities)
{
    public int EntityCount => LoadedEntities + UnloadedEntities;
}

/// <summary>
/// Optional admission control for one atomic dynamic-region transition.
///
/// <see cref="MaxEntities"/> is a hard work-unit limit. A duration limit requires
/// an estimator because the commit must be accepted or deferred before it starts;
/// the measured duration is still reported when the limit is only a diagnostic.
/// Null options preserve the original, always-apply projection behavior.
/// </summary>
public sealed class DynamicRegionTransitionOptions
{
    public int? MaxEntities { get; }

    public TimeSpan? MaxDuration { get; }

    /// <summary>Estimates main-thread commit time from the proposed work units.</summary>
    public Func<DynamicRegionTransitionWork, TimeSpan>? EstimateDuration { get; }

    public DynamicRegionTransitionOptions(
        int? maxEntities = null,
        TimeSpan? maxDuration = null,
        Func<DynamicRegionTransitionWork, TimeSpan>? estimateDuration = null)
    {
        if (maxEntities is <= 0)
            throw new ArgumentOutOfRangeException(
                nameof(maxEntities), "The transition entity budget must be positive.");
        if (maxDuration.HasValue && maxDuration.Value <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(
                nameof(maxDuration), "The transition duration budget must be positive.");
        if (maxDuration is not null && estimateDuration is null)
            throw new ArgumentException(
                "A duration budget needs an estimator so an over-budget commit can be deferred before mutation.",
                nameof(estimateDuration));
        if (maxDuration is null && estimateDuration is not null)
            throw new ArgumentException(
                "An estimator is used only together with a duration budget.",
                nameof(estimateDuration));

        MaxEntities = maxEntities;
        MaxDuration = maxDuration;
        EstimateDuration = estimateDuration;
    }
}
