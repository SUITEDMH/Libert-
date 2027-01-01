using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.AI;

/// <summary>One append-only recollection of a completed NPC habit.</summary>
public readonly record struct NpcMemoryEntry(
    ContentId HabitId,
    int Importance,
    int Utility,
    long RecordedAtTicks,
    long Sequence);

/// <summary>
/// Persistent NPC memory. Entries are never deduplicated or rewritten: a new
/// completion appends one entry with a strictly increasing sequence number.
/// </summary>
public sealed record NpcMemory(ImmutableArray<NpcMemoryEntry> Entries) : IEntityComponent
{
    public const int DefaultImportance = 50;
    public const int DefaultUtility = 50;
    public const int MaxImportance = 100;
    public const int MaxUtility = 100;

    public static NpcMemory Empty { get; } = new(ImmutableArray<NpcMemoryEntry>.Empty);

    public Result<NpcMemory> Append(
        ContentId habitId,
        long recordedAtTicks,
        int importance = DefaultImportance,
        int utility = DefaultUtility)
    {
        var valid = Validate();
        if (valid.IsFailure)
            return Result<NpcMemory>.Failure(valid.Error!);
        if (string.IsNullOrEmpty(habitId.Value) || recordedAtTicks < 0
            || importance is < 0 or > MaxImportance
            || utility is < 0 or > MaxUtility)
            return Failure("ai.npc_memory_entry_invalid", "The memory entry is invalid.");

        var entries = Entries.IsDefaultOrEmpty
            ? ImmutableArray<NpcMemoryEntry>.Empty
            : Entries;
        long sequence = 1;
        foreach (var entry in entries)
        {
            if (entry.Sequence >= sequence)
            {
                if (entry.Sequence == long.MaxValue)
                    return Failure("ai.npc_memory_sequence_overflow",
                        "The memory sequence is exhausted.");
                sequence = entry.Sequence + 1;
            }
        }

        return Result<NpcMemory>.Success(this with
        {
            Entries = entries.Add(new NpcMemoryEntry(
                habitId, importance, utility, recordedAtTicks, sequence))
        });
    }

    public Result Validate()
    {
        var entries = Entries.IsDefaultOrEmpty
            ? ImmutableArray<NpcMemoryEntry>.Empty
            : Entries;
        long previousSequence = 0;
        foreach (var entry in entries)
        {
            if (string.IsNullOrEmpty(entry.HabitId.Value)
                || entry.Importance is < 0 or > MaxImportance
                || entry.Utility is < 0 or > MaxUtility
                || entry.RecordedAtTicks < 0 || entry.Sequence <= previousSequence)
                return FailureResult("ai.npc_memory_invalid", "The memory entries are invalid.");
            previousSequence = entry.Sequence;
        }
        return Result.Success();
    }

    private static Result<NpcMemory> Failure(string code, string message)
        => Result<NpcMemory>.Failure(new Error(code, message, ErrorSeverity.Error));

    private static Result FailureResult(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));
}
