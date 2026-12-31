using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.AI;

/// <summary>
/// Immutable, deterministically ordered in-memory habit catalogue. Entries
/// are sorted by ContentId so choosing the first habit does not depend on
/// dictionary or caller enumeration order.
/// </summary>
public sealed class NpcHabitCatalog
{
    private readonly IReadOnlyList<NpcHabit> _habits;
    private readonly Dictionary<ContentId, NpcHabit> _byId;

    private NpcHabitCatalog(IReadOnlyList<NpcHabit> habits)
    {
        _habits = habits;
        _byId = habits.ToDictionary(habit => habit.Id);
    }

    public static NpcHabitCatalog Default { get; } = CreateDefault();

    public IReadOnlyList<NpcHabit> Habits => _habits;
    public NpcHabit? First => _habits.Count == 0 ? null : _habits[0];

    public static Result<NpcHabitCatalog> TryCreate(IEnumerable<NpcHabit> habits)
    {
        ArgumentNullException.ThrowIfNull(habits);
        var array = habits.ToArray();
        var ids = new HashSet<ContentId>();

        foreach (var habit in array)
        {
            var valid = NpcObjectiveRules.ValidateHabit(habit);
            if (valid.IsFailure)
                return Result<NpcHabitCatalog>.Failure(valid.Error!);
            if (!ids.Add(habit.Id))
                return Result<NpcHabitCatalog>.Failure(new Error(
                    "ai.npc_habit_duplicate",
                    $"Duplicate habit ContentId '{habit.Id}'.",
                    ErrorSeverity.Error));
        }

        Array.Sort(array, static (left, right) =>
            string.CompareOrdinal(left.Id.Value, right.Id.Value));
        return Result<NpcHabitCatalog>.Success(
            new NpcHabitCatalog(Array.AsReadOnly(array)));
    }

    public bool TryGet(ContentId id, out NpcHabit habit)
        => _byId.TryGetValue(id, out habit!);

    private static NpcHabitCatalog CreateDefault()
    {
        var created = TryCreate([
            new NpcHabit(
                ContentId.Parse("npc.habit.eat"), NpcObjectiveKind.Eat,
                NpcSimulationCadence.TicksPerSecond, Target: null,
                NpcObjectiveRules.EatHungerDelta, EnergyDelta: 0),
            new NpcHabit(
                ContentId.Parse("npc.habit.rest"), NpcObjectiveKind.Rest,
                NpcSimulationCadence.TicksPerSecond, Target: null,
                HungerDelta: 0, NpcObjectiveRules.RestEnergyDelta),
            new NpcHabit(
                ContentId.Parse("npc.habit.wander"), NpcObjectiveKind.Wander,
                NpcSimulationCadence.IntermediateBatchTicks, Target: null,
                HungerDelta: 0, EnergyDelta: 0)
        ]);
        if (created.IsFailure)
            throw new InvalidOperationException(
                $"The built-in NPC habit catalogue is invalid: {created.Error?.Message}");
        return created.Value;
    }
}
