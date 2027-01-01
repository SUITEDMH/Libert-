using Libert.Core.Identity;

namespace Libert.AI;

/// <summary>A habit and its deterministic selection score.</summary>
public readonly record struct NpcRankedHabit(
    ContentId HabitId,
    int Score,
    int Priority,
    bool HasMemory);

/// <summary>Deterministic memory scoring and habit ranking.</summary>
public static class NpcMemoryRanking
{
    public const long WindowTicks = 3600;
    public const int HabitLimit = 16;

    public static int Recency(long ageTicks)
    {
        if (ageTicks <= 0)
            return 100;
        var age = (Int128)ageTicks;
        var decay = age * 100 / WindowTicks;
        return decay >= 100 ? 0 : (int)(100 - decay);
    }

    public static int Score(
        NpcMemoryEntry entry,
        long nowTicks,
        int relationBonus = 0)
    {
        if (relationBonus is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(relationBonus));
        var age = nowTicks <= entry.RecordedAtTicks
            ? 0
            : nowTicks - entry.RecordedAtTicks;
        return checked(2 * entry.Importance + entry.Utility + Recency(age) + relationBonus);
    }

    /// <summary>
    /// Retains the best entry for each habit, then ranks at most sixteen habits.
    /// Habits without memory remain eligible with their relation bonus and zero
    /// other score. No memory entry is removed or aggregated.
    /// </summary>
    public static IReadOnlyList<NpcRankedHabit> Rank(
        NpcMemory memory,
        NpcHabitCatalog catalog,
        long nowTicks,
        Func<ContentId, int>? relationBonus = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var valid = memory.Validate();
        if (valid.IsFailure)
            throw new InvalidOperationException(valid.Error!.Message);

        var entries = memory.Entries.IsDefaultOrEmpty
            ? System.Collections.Immutable.ImmutableArray<NpcMemoryEntry>.Empty
            : memory.Entries;
        var ranked = new List<NpcRankedHabit>(catalog.Habits.Count);
        foreach (var habit in catalog.Habits)
        {
            var bonus = relationBonus?.Invoke(habit.Id) ?? 0;
            if (bonus is < 0 or > 100)
                throw new ArgumentOutOfRangeException(nameof(relationBonus),
                    "A relation bonus must be between 0 and 100.");
            NpcMemoryEntry? best = null;
            var bestScore = 0;
            foreach (var entry in entries)
            {
                if (entry.HabitId != habit.Id)
                    continue;
                var score = Score(entry, nowTicks, bonus);
                if (best is null || score > bestScore
                    || score == bestScore && entry.Sequence > best.Value.Sequence)
                {
                    best = entry;
                    bestScore = score;
                }
            }
            ranked.Add(new NpcRankedHabit(
                habit.Id, best is null ? bonus : bestScore, habit.Priority, best is not null));
        }

        return ranked
            .OrderByDescending(item => item.Score)
            .ThenByDescending(item => item.Priority)
            .ThenBy(item => item.HabitId.Value, StringComparer.Ordinal)
            .Take(HabitLimit)
            .ToArray();
    }
}
