using Libert.AI;
using Libert.Content;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Composition;

/// <summary>
/// Composition-only adapter from versioned JSON habits to the AI habit catalog.
/// Libert.Content does not reference Libert.AI, so this dependency stays in one direction.
/// </summary>
public static class NpcHabitContentAdapter
{
    public static Result<NpcHabitCatalog> FromCatalog(ContentCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var entries = catalog.OfCategory(ContentCategory.Habit);
        if (entries.Length == 0)
            return Result<NpcHabitCatalog>.Success(NpcHabitCatalog.Default);

        var habits = new List<NpcHabit>(entries.Length);
        foreach (var entry in entries)
        {
            var parsed = ContentHabitDefinition.FromEntry(entry, catalog.Version, catalog);
            if (parsed.IsFailure)
                return Result<NpcHabitCatalog>.Failure(parsed.Error!);
            var definition = parsed.Value;
            habits.Add(new NpcHabit(
                definition.Id,
                Kind(definition.Kind),
                definition.DurationTicks,
                definition.Target,
                definition.HungerDelta,
                definition.EnergyDelta,
                definition.Priority,
                definition.RelationTarget,
                definition.RelationKind,
                definition.RelationWeight));
        }
        return NpcHabitCatalog.TryCreate(habits);
    }

    private static NpcObjectiveKind Kind(ContentHabitKind kind) => kind switch
    {
        ContentHabitKind.Eat => NpcObjectiveKind.Eat,
        ContentHabitKind.Rest => NpcObjectiveKind.Rest,
        ContentHabitKind.Wander => NpcObjectiveKind.Wander,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}
