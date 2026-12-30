using Libert.Core.Entities;

namespace Libert.Composition;

/// <summary>
/// Opt-in settings for asynchronous dynamic-region preparation. A fresh codec
/// registry is required for each worker because registries are mutable and the
/// codecs used on this path must be safe to call concurrently. Supplying the
/// factory is also the explicit assertion of that thread-safety contract.
/// </summary>
public sealed class DynamicRegionAsyncOptions
{
    public DynamicRegionAsyncOptions(
        Func<ComponentCodecRegistry> codecFactory,
        int? workerCount = null,
        int maxQueuedItems = 32,
        int maxEntitiesPerPreparation = 2_000)
    {
        CodecFactory = codecFactory ?? throw new ArgumentNullException(nameof(codecFactory));
        if (maxQueuedItems <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxQueuedItems));
        if (maxEntitiesPerPreparation <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxEntitiesPerPreparation));
        WorkerCount = workerCount;
        MaxQueuedItems = maxQueuedItems;
        MaxEntitiesPerPreparation = maxEntitiesPerPreparation;
    }

    public Func<ComponentCodecRegistry> CodecFactory { get; }

    public int? WorkerCount { get; }

    public int MaxQueuedItems { get; }

    /// <summary>Maximum archive size accepted by one background preparation.</summary>
    public int MaxEntitiesPerPreparation { get; }
}
