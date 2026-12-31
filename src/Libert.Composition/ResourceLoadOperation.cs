using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Composition;

/// <summary>States of one asynchronous resource load.</summary>
public enum ResourceLoadState : byte
{
    Pending = 0,
    Loading = 1,
    Loaded = 2,
    Failed = 3,
    Cancelled = 4
}

/// <summary>
/// Pure state contract for one asynchronous resource load. It starts no I/O,
/// knows nothing about Godot and defines no time or concurrency budget.
/// Transitions are serialized so a late completion cannot overwrite a
/// cancellation or a failure.
/// </summary>
public sealed class ResourceLoadOperation
{
    private readonly object _gate = new();
    private ResourceLoadState _status = ResourceLoadState.Pending;
    private Error? _error;

    public ResourceLoadOperation(ContentId resource)
    {
        if (!ContentId.TryParse(resource.Value, out _))
            throw new ArgumentException(
                "A valid resource content ID is required.", nameof(resource));
        Resource = resource;
    }

    public ContentId Resource { get; }

    public ResourceLoadState Status
    {
        get
        {
            lock (_gate)
                return _status;
        }
    }

    public Error? Error
    {
        get
        {
            lock (_gate)
                return _error;
        }
    }

    /// <summary>Moves a pending operation to loading.</summary>
    public Result Start()
    {
        lock (_gate)
        {
            if (_status != ResourceLoadState.Pending)
                return InvalidTransition(_status, ResourceLoadState.Loading);
            _status = ResourceLoadState.Loading;
            _error = null;
            return Result.Success();
        }
    }

    /// <summary>Completes a loading operation successfully.</summary>
    public Result Complete()
    {
        lock (_gate)
        {
            if (_status != ResourceLoadState.Loading)
                return InvalidTransition(_status, ResourceLoadState.Loaded);
            _status = ResourceLoadState.Loaded;
            _error = null;
            return Result.Success();
        }
    }

    /// <summary>Fails a loading operation with the original error.</summary>
    public Result Fail(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        lock (_gate)
        {
            if (_status != ResourceLoadState.Loading)
                return InvalidTransition(_status, ResourceLoadState.Failed);
            _status = ResourceLoadState.Failed;
            _error = error;
            return Result.Success();
        }
    }

    /// <summary>Cancels a pending or loading operation. The state is terminal.</summary>
    public Result Cancel()
    {
        lock (_gate)
        {
            if (_status is not (ResourceLoadState.Pending or ResourceLoadState.Loading))
                return InvalidTransition(_status, ResourceLoadState.Cancelled);
            _status = ResourceLoadState.Cancelled;
            _error = null;
            return Result.Success();
        }
    }

    private Result InvalidTransition(
        ResourceLoadState current,
        ResourceLoadState requested)
        => Result.Failure(new Error(
            "resource_load_invalid_transition",
            $"Resource '{Resource}' cannot transition from '{current}' to '{requested}'.",
            ErrorSeverity.Error));
}
