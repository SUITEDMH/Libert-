using Libert.Core.Identity;

namespace Libert.Characters;

/// <summary>Pure career level rules; no occupation or skill mutation occurs here.</summary>
public static class CareerRules
{
    public const int MaxLevel = SkillSet.MaxLevel;

    public static int Level(long xp, long xpThreshold)
    {
        if (xp < 0)
            throw new ArgumentOutOfRangeException(nameof(xp));
        if (xpThreshold <= 0)
            throw new ArgumentOutOfRangeException(nameof(xpThreshold));
        var level = (Int128)xp / xpThreshold;
        return level >= MaxLevel ? MaxLevel : (int)level;
    }

    public static bool MeetsRequirements(
        SkillSet skills,
        ContentId? requiredSkill,
        int requiredLevel)
    {
        if (requiredLevel < 0 || requiredLevel > MaxLevel
            || requiredLevel > 0 && requiredSkill is null)
            return false;
        if (requiredSkill is null)
            return true;
        if (skills.Levels.IsDefaultOrEmpty)
            return requiredLevel == 0;
        foreach (var skill in skills.Levels)
            if (skill.Skill == requiredSkill)
                return skill.Level >= requiredLevel;
        return requiredLevel == 0;
    }
}
