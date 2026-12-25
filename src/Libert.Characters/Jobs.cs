using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Characters;

/// <summary>
/// Assigns the job a character currently holds. The job id must be
/// present and the holder a character; reassigning replaces the previous
/// occupation and records a fact on the life history, dated by the
/// caller, so the CV of a life reads back in recording order. What a job
/// produces and the era rules around work belong to the content and the
/// Economy module, not here (ARCH-001 §9).
/// </summary>
public static class Jobs
{
    /// <summary>
    /// Sets the occupation of a character and records the job id as a
    /// life fact at the given instant. A re-record of the same job is
    /// still a fact: the history is append-only and never rewritten.
    /// </summary>
    public static Result Assign(
        EntityStore store, EntityId character, ContentId job,
        SimulationInstant when)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!store.Contains(character))
            return Failure("entity.unknown",
                $"Entity '{character}' does not exist.");
        if (string.IsNullOrWhiteSpace(job.Value))
            return Failure("job.invalid_id", "The job id cannot be empty.");
        if (store.Get<CharacterIdentity>(character).IsFailure)
            return Failure("job.not_a_character",
                $"'{character}' is not a character.");

        var stored = store.Set(character, new Occupation(job));
        if (stored.IsFailure)
            return Failure(stored.Error!.Code, stored.Error.Message);

        var fact = History.Add(store, character, when, job);
        if (fact.IsFailure)
            return Result.Failure(fact.Error!);
        return Result.Success();
    }

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));
}
