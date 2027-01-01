using Libert.Composition;
using Libert.Content;
using Libert.Core.Activities;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Simulation.Activities;

namespace Libert.Host;

public partial class Main
{
    /// <summary>
    /// Plans one content activity for the current player on the current world.
    /// The effect is applied by the registered runtime after one simulated second;
    /// this method never executes the activity inline.
    /// </summary>
    public Result<DeferredActivityEffect> ScheduleActivity(
        ContentId activityId, EntityId? target = null)
    {
        var session = _session;
        var catalog = _catalog;
        var runtime = _activityRuntime;
        if (session is null || catalog is null || runtime is null || _habitant.IsEmpty)
            return Result<DeferredActivityEffect>.Failure(new Error(
                "activity.runtime_unavailable",
                "Le runtime d’activités n’est pas disponible pour ce monde.",
                ErrorSeverity.Warning));
        if (target is { IsEmpty: true })
            return Result<DeferredActivityEffect>.Failure(new Error(
                "activity.invalid_context", "La cible de l’activité est invalide.",
                ErrorSeverity.Error));

        var fetched = catalog.Get(activityId);
        if (fetched.IsFailure)
            return Result<DeferredActivityEffect>.Failure(fetched.Error!);
        if (fetched.Value.Category != ContentCategory.Activity)
            return Result<DeferredActivityEffect>.Failure(new Error(
                "activity.invalid_definition",
                $"'{activityId}' n’est pas une activité.", ErrorSeverity.Error));

        var context = new ActivityContext(
            new ActivityDefinition(
                fetched.Value.Id, fetched.Value.Metadata?.Version ?? catalog.Version),
            session.Id, _habitant, session.Clock.CurrentInstant, target);
        return runtime.Schedule(context, ActivityRuntimeComposition.DefaultDelay);
    }
}
