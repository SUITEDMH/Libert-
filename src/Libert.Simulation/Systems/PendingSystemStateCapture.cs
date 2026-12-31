using System.Collections.Immutable;
using Libert.Core.Results;

namespace Libert.Simulation.Systems;

/// <summary>
/// One system's contribution to a capture, taken under the session lock.
/// Header.State is already filled for a system that encodes immediately and
/// null for a deferred system, whose raw material waits in RawState until
/// <see cref="Materialize"/> runs off the lock (SES-022).
/// </summary>
public sealed record PendingSystemStateCapture(
    SystemStateCapture Header,
    IDeferredStatefulSimulationSystem? DeferredSystem,
    object? RawState)
{
    /// <summary>The finished entry, with its state encoded from the raw material.</summary>
    public SystemStateCapture Materialize()
    {
        if (DeferredSystem is null)
            return Header;

        var state = RawState is null ? null : DeferredSystem.EncodeState(RawState);
        return Header with { State = state };
    }

    /// <summary>Materializes every entry, refusing the capture as a whole on the first problem.</summary>
    public static Result<ImmutableArray<SystemStateCapture>> MaterializeAll(
        IReadOnlyList<PendingSystemStateCapture> pending)
    {
        ArgumentNullException.ThrowIfNull(pending);
        if (pending is ImmutableArray<PendingSystemStateCapture> { IsDefault: true })
            return Result<ImmutableArray<SystemStateCapture>>.Failure(
                new Error("scheduler.capture_state_invalid",
                    "The pending capture list is not initialized.", ErrorSeverity.Error));

        var builder = ImmutableArray.CreateBuilder<SystemStateCapture>(pending.Count);
        foreach (var entry in pending)
        {
            if (entry is null || entry.Header is null)
                return Result<ImmutableArray<SystemStateCapture>>.Failure(
                    new Error("scheduler.capture_state_invalid",
                        "The pending capture list contains an invalid entry.", ErrorSeverity.Error));

            SystemStateCapture materialized;
            try
            {
                materialized = entry.Materialize();
            }
            catch (System.Exception exception)
            {
                return Result<ImmutableArray<SystemStateCapture>>.Failure(
                    Error.FromException("scheduler.capture_state_failed",
                        $"System '{entry.Header.SystemId}' threw while capturing its state",
                        ErrorSeverity.Error, exception));
            }

            if (materialized.State is not null && string.IsNullOrWhiteSpace(materialized.State))
                return Result<ImmutableArray<SystemStateCapture>>.Failure(
                    new Error("scheduler.capture_state_invalid",
                        $"System '{materialized.SystemId}' captured an empty state.",
                        ErrorSeverity.Error));

            builder.Add(materialized);
        }

        return Result<ImmutableArray<SystemStateCapture>>.Success(builder.MoveToImmutable());
    }
}
