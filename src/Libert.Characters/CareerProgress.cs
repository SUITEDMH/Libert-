using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Characters;

/// <summary>Experience accumulated for one stable job definition.</summary>
public readonly record struct CareerExperience(ContentId Job, long Xp);

/// <summary>
/// Persistent career experience keyed by job ContentId. Occupation and SkillSet
/// remain separate; changing jobs never erases experience already earned.
/// </summary>
public sealed record CareerProgress(ImmutableArray<CareerExperience> Experience)
    : IEntityComponent
{
    public static CareerProgress Empty { get; } = new(ImmutableArray<CareerExperience>.Empty);

    public Result<CareerProgress> AddExperience(ContentId job, long amount)
    {
        var valid = Validate();
        if (valid.IsFailure)
            return Result<CareerProgress>.Failure(valid.Error!);
        if (string.IsNullOrEmpty(job.Value) || amount < 0)
            return Failure("character.career_invalid", "Career experience is invalid.");
        var entries = Experience.IsDefaultOrEmpty
            ? ImmutableArray<CareerExperience>.Empty
            : Experience;
        for (var index = 0; index < entries.Length; index++)
        {
            if (entries[index].Job != job)
                continue;
            if (entries[index].Xp > long.MaxValue - amount)
                return Failure("character.career_overflow", "Career experience overflowed.");
            var updated = entries.ToBuilder();
            updated[index] = entries[index] with { Xp = entries[index].Xp + amount };
            return Result<CareerProgress>.Success(this with { Experience = updated.ToImmutable() });
        }
        return Result<CareerProgress>.Success(this with
        {
            Experience = entries.Add(new CareerExperience(job, amount))
        });
    }

    public long XpFor(ContentId job)
    {
        if (Experience.IsDefaultOrEmpty)
            return 0;
        foreach (var entry in Experience)
            if (entry.Job == job)
                return entry.Xp;
        return 0;
    }

    public Result Validate()
    {
        if (Experience.IsDefault)
            return Result.Success();
        var seen = new HashSet<ContentId>();
        foreach (var entry in Experience)
        {
            if (string.IsNullOrEmpty(entry.Job.Value) || entry.Xp < 0 || !seen.Add(entry.Job))
                return Result.Failure(new Error(
                    "character.career_invalid", "The career entries are invalid.",
                    ErrorSeverity.Error));
        }
        return Result.Success();
    }

    private static Result<CareerProgress> Failure(string code, string message)
        => Result<CareerProgress>.Failure(new Error(code, message, ErrorSeverity.Error));
}
