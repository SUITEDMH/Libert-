using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Characters;

/// <summary>
/// Serialization contract of <see cref="SkillSet"/>: the stable key
/// "character.skills". The strict reader validates ids and levels, refuses
/// duplicate skills and rejects duplicate or unknown object fields.
/// </summary>
public sealed class SkillsCodec : IComponentCodec<SkillSet>
{
    public ContentId Key { get; } = ContentId.Parse("character.skills");

    public string Write(SkillSet component)
    {
        ArgumentNullException.ThrowIfNull(component);
        if (component.Levels.IsDefault)
            throw new InvalidOperationException("The skill levels must be initialized.");

        var seen = new HashSet<ContentId>(component.Levels.Length);
        var levels = new JsonArray();
        foreach (var entry in component.Levels)
        {
            if (string.IsNullOrWhiteSpace(entry.Skill.Value)
                || !ContentId.TryParse(entry.Skill.Value, out _))
                throw new InvalidOperationException(
                    $"Skill '{entry.Skill}' is not a valid content id.");
            if (entry.Level is < 0 or > SkillSet.MaxLevel)
                throw new InvalidOperationException(
                    $"Level {entry.Level} is out of range.");
            if (!seen.Add(entry.Skill))
                throw new InvalidOperationException(
                    $"Skill '{entry.Skill}' appears twice.");
            levels.Add(new JsonObject
            {
                ["skill"] = entry.Skill.Value,
                ["level"] = entry.Level
            });
        }

        return new JsonObject { ["levels"] = levels }.ToJsonString();
    }

    public Result<SkillSet> Read(string json)
    {
        if (!ComponentCodecJson.TryParse(json, out var document) || document is null)
            return Invalid("The skills are not valid, unambiguous JSON.");

        using (document)
        {
            var root = document.RootElement;
            if (!ComponentCodecJson.HasClosedProperties(root, ["levels"])
                || !root.TryGetProperty("levels", out var levelsArray)
                || levelsArray.ValueKind != JsonValueKind.Array)
                return Invalid("The skills must hold only a levels array.");

            var levels = ImmutableArray.CreateBuilder<SkillLevel>(
                levelsArray.GetArrayLength());
            var seen = new HashSet<ContentId>(levelsArray.GetArrayLength());
            foreach (var element in levelsArray.EnumerateArray())
            {
                if (!ComponentCodecJson.HasClosedProperties(element, ["skill", "level"])
                    || !ComponentCodecJson.TryGetString(element, "skill", out var skillText)
                    || skillText is null
                    || !ContentId.TryParse(skillText, out var skill)
                    || !ComponentCodecJson.TryGetInt32(element, "level", out var level)
                    || level is < 0 or > SkillSet.MaxLevel
                    || !seen.Add(skill))
                    return Invalid("Every skill level is invalid or ambiguous.");
                levels.Add(new SkillLevel(skill, level));
            }

            return Result<SkillSet>.Success(new SkillSet(levels.ToImmutable()));
        }
    }

    private static Result<SkillSet> Invalid(string message)
        => Result<SkillSet>.Failure(new Error(
            "character.skills_invalid", message, ErrorSeverity.Error));
}
