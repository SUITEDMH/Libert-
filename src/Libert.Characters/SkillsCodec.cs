using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Characters;

/// <summary>
/// Serialization contract of <see cref="SkillSet"/>: the stable key
/// "character.skills" and a reader that re-checks every entry — a valid
/// id, a level inside 0..<see cref="SkillSet.MaxLevel"/> and no
/// duplicated key — so a tampered save cannot carry a skill set the rules
/// would not allow.
/// </summary>
public sealed class SkillsCodec : IComponentCodec<SkillSet>
{
    public ContentId Key { get; } = ContentId.Parse("character.skills");

    public string Write(SkillSet component)
    {
        var seen = new HashSet<ContentId>();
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
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return Invalid("The skills are not valid JSON.");
        }

        if (node is not JsonObject obj)
            return Invalid("The skills must be a JSON object.");
        if (obj["levels"] is not JsonArray levelsArray)
            return Invalid("The skills need a levels array.");

        var levels = ImmutableArray.CreateBuilder<SkillLevel>();
        var seen = new HashSet<ContentId>();
        foreach (var element in levelsArray)
        {
            if (element is not JsonObject entry)
                return Invalid("Every skill must be an object.");
            if (entry["skill"] is not JsonValue skillValue
                || !skillValue.TryGetValue<string>(out var skillText)
                || !ContentId.TryParse(skillText, out var skill))
                return Invalid("Every skill needs a valid content id.");
            if (entry["level"] is not JsonValue levelValue
                || !levelValue.TryGetValue<int>(out var level)
                || level is < 0 or > SkillSet.MaxLevel)
                return Invalid(
                    $"Level of '{skill}' must be between 0 and " +
                    $"{SkillSet.MaxLevel}.");
            if (!seen.Add(skill))
                return Invalid($"Skill '{skill}' appears twice.");
            levels.Add(new SkillLevel(skill, level));
        }

        return Result<SkillSet>.Success(new SkillSet(levels.ToImmutable()));
    }

    private static Result<SkillSet> Invalid(string message)
        => Result<SkillSet>.Failure(new Error(
            "character.skills_invalid", message, ErrorSeverity.Error));
}
