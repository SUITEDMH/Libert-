using Libert.Core.Identity;

namespace Libert.Content.Tests;

public sealed class ContentHabitAndCareerDefinitionTests
{
    [Fact]
    public void JobAndHabitDefinitions_AcceptValidatedNullReferencesAndDefaults()
    {
        var catalog = ContentCatalog.Load(Document("""
            {
              "id": "test.job.a",
              "category": "job",
              "parameters": {
                "xp_gain": { "value": 1 },
                "xp_threshold": { "value": 10 },
                "required_skill": { "value": null },
                "required_level": { "value": 0 },
                "next_job": { "value": null },
                "auto_assign": { "value": 0 }
              }
            },
            {
              "id": "npc.habit.eat",
              "category": "habit",
              "parameters": {
                "kind": { "value": "eat" },
                "duration_ticks": { "value": 60 },
                "hunger_delta": { "value": -50 },
                "energy_delta": { "value": 0 },
                "priority": { "value": 0 }
              }
            }
            """)).Value;

        Assert.True(ContentSemanticValidator.Validate(catalog).IsSuccess);
        var job = ContentJobDefinition.FromEntry(
            catalog.Get(Id("test.job.a")).Value, catalog.Version, catalog);
        Assert.True(job.IsSuccess, job.Error?.Message);
        Assert.Null(job.Value.RequiredSkill);
        Assert.Null(job.Value.NextJob);
        Assert.Equal(1, job.Value.XpGain);
        Assert.Equal(10, job.Value.XpThreshold);
        var habit = ContentHabitDefinition.FromEntry(
            catalog.Get(Id("npc.habit.eat")).Value, catalog.Version, catalog);
        Assert.True(habit.IsSuccess, habit.Error?.Message);
        Assert.Equal(ContentHabitKind.Eat, habit.Value.Kind);
        Assert.Equal(60, habit.Value.DurationTicks);
        Assert.Equal(-50, habit.Value.HungerDelta);
        Assert.Equal(100, habit.Value.RelationWeight);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    public void HabitDuration_MustBePositive(string duration)
    {
        var json = Document($$"""
            {
              "id": "npc.habit.eat",
              "category": "habit",
              "parameters": {
                "kind": { "value": "eat" },
                "duration_ticks": { "value": {{duration}} }
              }
            }
            """);
        var catalog = ContentCatalog.Load(json);
        Assert.True(catalog.IsSuccess, catalog.Error?.Message);
        var parsed = ContentHabitDefinition.FromEntry(
            catalog.Value.Get(Id("npc.habit.eat")).Value, catalog.Value.Version, catalog.Value);
        Assert.True(parsed.IsFailure);
        Assert.Equal("content.out_of_range", parsed.Error?.Code);
    }

    [Fact]
    public void HabitRelationTarget_MustResolveToAWorldCharacter()
    {
        var json = Document("""
            {
              "id": "npc.habit.help",
              "category": "habit",
              "parameters": {
                "kind": { "value": "wander" },
                "duration_ticks": { "value": 4 },
                "relation_target": { "value": "test.character.missing" }
              }
            }
            """);
        var catalog = ContentCatalog.Load(json);
        Assert.True(catalog.IsSuccess, catalog.Error?.Message);
        var parsed = ContentHabitDefinition.FromEntry(
            catalog.Value.Get(Id("npc.habit.help")).Value, catalog.Value.Version, catalog.Value);
        Assert.True(parsed.IsFailure);
        Assert.Equal("content.missing_reference", parsed.Error?.Code);
    }

    private static string Document(string entries) => $$"""
        {
          "version": 1,
          "date": "2026-12-30",
          "contents": [
            {{entries}}
          ]
        }
        """;

    private static ContentId Id(string value) => ContentId.Parse(value);
}
