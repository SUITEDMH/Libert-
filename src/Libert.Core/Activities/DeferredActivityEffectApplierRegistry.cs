using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Core.Activities;

/// <summary>
/// Explicit registry of the application ports used by a deferred-effect runtime.
/// Registering an effect id is a composition decision: Core never discovers or
/// invokes an application implicitly.
/// </summary>
public sealed class DeferredActivityEffectApplierRegistry
{
    private readonly Dictionary<ContentId, IDeferredActivityEffectApplier> _appliers = [];

    public Result Register(
        ContentId effectId, IDeferredActivityEffectApplier applier)
    {
        ArgumentNullException.ThrowIfNull(applier);
        if (!ContentId.TryParse(effectId.Value, out _))
            return Failure("activity.effect_invalid_id",
                "A deferred effect needs a valid content id.");
        if (_appliers.ContainsKey(effectId))
            return Failure("activity.effect_duplicate_applier",
                $"An applier is already registered for '{effectId}'.");

        _appliers.Add(effectId, applier);
        return Result.Success();
    }

    public Result<IDeferredActivityEffectApplier> Resolve(ContentId effectId)
    {
        if (!ContentId.TryParse(effectId.Value, out _))
            return Result<IDeferredActivityEffectApplier>.Failure(new Error(
                "activity.effect_invalid_id",
                "A deferred effect needs a valid content id.", ErrorSeverity.Error));
        return _appliers.TryGetValue(effectId, out var applier)
            ? Result<IDeferredActivityEffectApplier>.Success(applier)
            : Result<IDeferredActivityEffectApplier>.Failure(new Error(
                "activity.effect_applier_missing",
                $"No applier is registered for '{effectId}'.", ErrorSeverity.Error));
    }

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));
}
