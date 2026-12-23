using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Characters;

/// <summary>
/// Reads and changes the trained skills of characters. Skills are keyed:
/// recording a skill that already exists replaces its level, so a key can
/// never appear twice. Only characters exist as targets — an unknown
/// entity refuses before anything is written.
/// </summary>
public static class Skills
{
    /// <summary>Trained skills of a character, in insertion order.</summary>
    public static Result<ImmutableArray<SkillLevel>> LevelsOf(
        EntityStore store, EntityId character)
    {
        ArgumentNullException.ThrowIfNull(store);

        var current = store.Get<SkillSet>(character);
        if (current.IsSuccess)
            return Result<ImmutableArray<SkillLevel>>.Success(
                current.Value.Levels);
        if (current.Error?.Code == "entity.component_missing")
            return Result<ImmutableArray<SkillLevel>>.Success(
                ImmutableArray<SkillLevel>.Empty);
        return Result<ImmutableArray<SkillLevel>>.Failure(current.Error!);
    }

    /// <summary>
    /// Records one skill at a level, replacing the level if the key
    /// already exists. Refuses an unknown entity, an empty skill id and a
    /// level outside 0..<see cref="SkillSet.MaxLevel"/>.
    /// </summary>
    public static Result Set(
        EntityStore store, EntityId character,
        ContentId skill, int level)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (!store.Contains(character))
            return Failure("entity.unknown",
                $"Entity '{character}' does not exist.");
        if (string.IsNullOrWhiteSpace(skill.Value))
            return Failure("skill.invalid_skill",
                "A skill needs a non-empty content id.");
        if (level is < 0 or > SkillSet.MaxLevel)
            return Failure("skill.invalid_level",
                $"A level must be between 0 and {SkillSet.MaxLevel}.");

        var current = LevelsOf(store, character);
        if (current.IsFailure)
            return Result.Failure(current.Error!);

        var levels = current.Value;
        // Match by key: a record equality would compare the levels too.
        var index = -1;
        for (var position = 0; position < levels.Length; position++)
        {
            if (levels[position].Skill == skill)
            {
                index = position;
                break;
            }
        }

        if (index >= 0)
            levels = levels.SetItem(index, new SkillLevel(skill, level));
        else
            levels = levels.Add(new SkillLevel(skill, level));

        return store.Set(character, new SkillSet(levels));
    }

    /// <summary>
    /// Forgets a skill. Refuses an unknown entity; a character without
    /// that skill is `skill.missing`.
    /// </summary>
    public static Result Remove(
        EntityStore store, EntityId character, ContentId skill)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (!store.Contains(character))
            return Failure("entity.unknown",
                $"Entity '{character}' does not exist.");

        var current = LevelsOf(store, character);
        if (current.IsFailure)
            return Result.Failure(current.Error!);
        var remaining = current.Value
            .Where(entry => entry.Skill != skill)
            .ToImmutableArray();
        if (remaining.Length == current.Value.Length)
            return Failure("skill.missing",
                $"Skill '{skill}' is not recorded.");

        return store.Set(character, new SkillSet(remaining));
    }

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));
}
