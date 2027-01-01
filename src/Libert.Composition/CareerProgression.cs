using Libert.Characters;
using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Composition;

/// <summary>Applies validated work completion to career state.</summary>
public static class CareerProgression
{
    /// <summary>
    /// Awards XP to the actor's current job and optionally assigns NextJob when
    /// auto_assign is enabled and this job's XP threshold has been reached.
    /// SkillSet and Occupation remain separate components.
    /// </summary>
    public static Result<CareerProgress> CompleteWork(
        EntityStore store,
        EntityId actor,
        ContentJobDefinition job)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(job);
        var occupation = store.Get<Occupation>(actor);
        if (occupation.IsFailure)
            return Result<CareerProgress>.Failure(occupation.Error!);
        if (occupation.Value.Job != job.Id)
            return Failure("career.job_mismatch", "The completed work does not match the occupation.");

        var skills = store.Get<SkillSet>(actor);
        if (skills.IsFailure && skills.Error?.Code != "entity.component_missing")
            return Result<CareerProgress>.Failure(skills.Error!);
        var skillSet = skills.IsSuccess ? skills.Value : SkillSet.Empty;
        if (!CareerRules.MeetsRequirements(
                skillSet, job.RequiredSkill, job.RequiredLevel))
            return Failure("career.requirements", "The required skill or level is not met.");

        var current = store.Get<CareerProgress>(actor);
        if (current.IsFailure && current.Error?.Code != "entity.component_missing")
            return Result<CareerProgress>.Failure(current.Error!);
        var progress = current.IsSuccess ? current.Value : CareerProgress.Empty;
        var updated = progress.AddExperience(job.Id, job.XpGain);
        if (updated.IsFailure)
            return Result<CareerProgress>.Failure(updated.Error!);

        if (job.AutoAssign && job.NextJob is { } nextJob
            && updated.Value.XpFor(job.Id) >= job.XpThreshold)
        {
            var assigned = store.Set(actor, new Occupation(nextJob));
            if (assigned.IsFailure)
                return Result<CareerProgress>.Failure(assigned.Error!);
        }

        var stored = store.Set(actor, updated.Value);
        return stored.IsFailure
            ? Result<CareerProgress>.Failure(stored.Error!)
            : Result<CareerProgress>.Success(updated.Value);
    }

    private static Result<CareerProgress> Failure(string code, string message)
        => Result<CareerProgress>.Failure(new Error(code, message, ErrorSeverity.Error));
}
