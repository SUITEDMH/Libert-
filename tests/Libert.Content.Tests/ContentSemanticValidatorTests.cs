using Libert.Content;
using Xunit;

namespace Libert.Content.Tests;

public sealed class ContentSemanticValidatorTests
{
    [Fact]
    public void Validate_AcceptsTheSupportedActivityAndJobDefinitions()
    {
        var catalog = Load("""
            {
              "version": 1,
              "date": "2026-12-30",
              "contents": [
                { "id": "test.item.fruit", "category": "item" },
                {
                  "id": "test.job.gatherer",
                  "category": "job",
                  "parameters": { "produces": { "value": "test.item.fruit" } }
                },
                {
                  "id": "test.activity.harvest",
                  "category": "activity",
                  "parameters": {
                    "action": { "value": "harvest" },
                    "resource": { "value": "test.item.fruit" },
                    "quantity": { "value": 1 }
                  }
                }
              ]
            }
            """);

        var result = ContentSemanticValidator.Validate(catalog);

        Assert.True(result.IsSuccess, result.Error?.Message);
    }

    [Theory]
    [InlineData("unknown_action")]
    [InlineData("automatic")]
    public void Validate_RefusesAnUnsupportedActionOrMode(string action)
    {
        var catalog = Load($$"""
            {
              "version": 1,
              "date": "2026-12-30",
              "contents": [
                { "id": "test.item.fruit", "category": "item" },
                {
                  "id": "test.activity.bad",
                  "category": "activity",
                  "parameters": {
                    "action": { "value": "{{action}}" },
                    "resource": { "value": "test.item.fruit" }
                  }
                }
              ]
            }
            """);

        var result = ContentSemanticValidator.Validate(catalog);

        Assert.True(result.IsFailure);
        Assert.Equal("content.unsupported_activity", result.Error?.Code);
    }

    [Fact]
    public void Validate_RefusesAnUnsupportedParameterInsteadOfIgnoringIt()
    {
        var catalog = Load("""
            {
              "version": 1,
              "date": "2026-12-30",
              "contents": [
                { "id": "test.item.fruit", "category": "item" },
                {
                  "id": "test.activity.bad",
                  "category": "activity",
                  "parameters": {
                    "action": { "value": "harvest" },
                    "resource": { "value": "test.item.fruit" },
                    "scene": { "value": "camp.tscn" }
                  }
                }
              ]
            }
            """);

        var result = ContentSemanticValidator.Validate(catalog);

        Assert.True(result.IsFailure);
        Assert.Equal("content.unsupported_activity", result.Error?.Code);
    }

    [Fact]
    public void Validate_RefusesAJobWhoseProductionIsNotAnItem()
    {
        var catalog = Load("""
            {
              "version": 1,
              "date": "2026-12-30",
              "contents": [
                {
                  "id": "test.job.bad",
                  "category": "job",
                  "parameters": { "produces": { "value": "test.job.gatherer" } }
                },
                {
                  "id": "test.job.gatherer",
                  "category": "job"
                }
              ]
            }
            """);

        var result = ContentSemanticValidator.Validate(catalog);

        Assert.True(result.IsFailure);
        Assert.Equal("content.incompatible_content", result.Error?.Code);
    }

    [Fact]
    public void Validate_RefusesAMissingSemanticReference()
    {
        var catalog = Load("""
            {
              "version": 1,
              "date": "2026-12-30",
              "contents": [
                { "id": "test.item.fruit", "category": "item" },
                {
                  "id": "test.activity.bad",
                  "category": "activity",
                  "parameters": {
                    "action": { "value": "harvest" },
                    "resource": { "value": "test.item.absent" }
                  }
                }
              ]
            }
            """);

        var result = ContentSemanticValidator.Validate(catalog);

        Assert.True(result.IsFailure);
        Assert.Equal("content.missing_reference", result.Error?.Code);
    }

    [Fact]
    public void Validate_RefusesAQuantityOutsideTheSupportedRange()
    {
        var catalog = Load("""
            {
              "version": 1,
              "date": "2026-12-30",
              "contents": [
                { "id": "test.item.fruit", "category": "item" },
                {
                  "id": "test.activity.bad",
                  "category": "activity",
                  "parameters": {
                    "action": { "value": "harvest" },
                    "resource": { "value": "test.item.fruit" },
                    "quantity": { "value": 0 }
                  }
                }
              ]
            }
            """);

        var result = ContentSemanticValidator.Validate(catalog);

        Assert.True(result.IsFailure);
        Assert.Equal("content.out_of_range", result.Error?.Code);
    }

    [Fact]
    public void ContentPackExport_AppliesTheSemanticValidation()
    {
        var json = """
            {
              "version": 1,
              "date": "2026-12-30",
              "contents": [
                { "id": "test.item.fruit", "category": "item" },
                {
                  "id": "test.activity.bad",
                  "category": "activity",
                  "parameters": {
                    "action": { "value": "unknown_action" },
                    "resource": { "value": "test.item.fruit" }
                  }
                }
              ]
            }
            """;

        var exported = ContentPack.Export(json);

        Assert.True(exported.IsFailure);
        Assert.Equal("content.unsupported_activity", exported.Error?.Code);
    }

    private static ContentCatalog Load(string json)
    {
        var loaded = ContentCatalog.Load(json);
        Assert.True(loaded.IsSuccess, loaded.Error?.Message);
        return loaded.Value;
    }
}
