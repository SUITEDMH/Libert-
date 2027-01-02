using Libert.Content;
using Libert.Core.Identity;

namespace Libert.Robustness.Tests;

/// <summary>
/// Adversarial cases for the content loader: the shapes a tampered or
/// malformed document can take that ordinary fixtures never produce.
/// Every case must carry a stable content.* code, never crash and never
/// be interpreted silently.
/// </summary>
public sealed class AbsurdContentTests
{
    [Fact]
    public void Version_AtIntMax_IsRefusedAsTooHigh()
    {
        var result = ContentCatalog.Load("""
            { "version": 2147483647, "date": "2026-12-24", "contents": [] }
            """);

        Assert.True(result.IsFailure);
        Assert.Equal("content.version_too_high", result.Error?.Code);
    }

    [Fact]
    public void Parameters_ANumberBeyondDecimal_IsRefused()
    {
        var result = ContentCatalog.Load("""
            {
              "version": 1, "date": "2026-12-24",
              "contents": [
                {
                  "id": "prehistoire.era.base", "category": "era",
                  "parameters": { "reach": { "value": 1e40 } }
                }
              ]
            }
            """);

        Assert.True(result.IsFailure);
        Assert.Equal("content.invalid_parameter", result.Error?.Code);
    }

    [Fact]
    public void Parameters_BooleanValues_AreRefused()
    {
        var result = ContentCatalog.Load("""
            {
              "version": 1, "date": "2026-12-24",
              "contents": [
                {
                  "id": "prehistoire.item.stone", "category": "item",
                  "parameters": { "shiny": { "value": true } }
                }
              ]
            }
            """);

        Assert.True(result.IsFailure);
        Assert.Equal("content.invalid_parameter", result.Error?.Code);
    }

    [Fact]
    public void Parameters_TextWithBounds_IsRefused()
    {
        var result = ContentCatalog.Load("""
            {
              "version": 1, "date": "2026-12-24",
              "contents": [
                {
                  "id": "prehistoire.item.stone", "category": "item",
                  "parameters": { "label": { "value": "la pierre", "min": 1 } }
                }
              ]
            }
            """);

        Assert.True(result.IsFailure);
        Assert.Equal("content.invalid_parameter", result.Error?.Code);
    }

    [Fact]
    public void Parameters_MinAboveMax_IsRefused()
    {
        var result = ContentCatalog.Load("""
            {
              "version": 1, "date": "2026-12-24",
              "contents": [
                {
                  "id": "prehistoire.era.base", "category": "era",
                  "parameters": { "reach": { "value": 3, "min": 5, "max": 1 } }
                }
              ]
            }
            """);

        Assert.True(result.IsFailure);
        Assert.Equal("content.invalid_parameter", result.Error?.Code);
    }

    [Fact]
    public void References_ASelfReference_IsACycle()
    {
        var result = ContentCatalog.Load("""
            {
              "version": 1, "date": "2026-12-24",
              "contents": [
                {
                  "id": "prehistoire.item.stone", "category": "item",
                  "references": ["prehistoire.item.stone"]
                }
              ]
            }
            """);

        Assert.True(result.IsFailure);
        Assert.Equal("content.cycle", result.Error?.Code);
    }

    [Fact]
    public void References_ANullReference_IsRefused()
    {
        var result = ContentCatalog.Load("""
            {
              "version": 1, "date": "2026-12-24",
              "contents": [
                {
                  "id": "prehistoire.era.base", "category": "era",
                  "references": [null]
                }
              ]
            }
            """);

        Assert.True(result.IsFailure);
        Assert.Equal("content.invalid_id", result.Error?.Code);
    }

    [Fact]
    public void Era_AnEraEntryCannotDeclareAnEra()
    {
        var result = ContentCatalog.Load("""
            {
              "version": 1, "date": "2026-12-24",
              "contents": [
                {
                  "id": "prehistoire.era.base", "category": "era",
                  "era": "prehistoire.era.base"
                }
              ]
            }
            """);

        Assert.True(result.IsFailure);
        Assert.Equal("content.era_on_era", result.Error?.Code);
    }

    [Fact]
    public void Era_AnEraChainBetweenTwoEras_IsRefused()
    {
        var result = ContentCatalog.Load("""
            {
              "version": 1, "date": "2026-12-24",
              "contents": [
                { "id": "prehistoire.era.a", "category": "era" },
                {
                  "id": "prehistoire.era.b", "category": "era",
                  "era": "prehistoire.era.a"
                }
              ]
            }
            """);

        Assert.True(result.IsFailure);
        Assert.Equal("content.era_on_era", result.Error?.Code);
    }

    [Fact]
    public void Contents_ANullEntry_IsRefused()
    {
        var result = ContentCatalog.Load("""
            { "version": 1, "date": "2026-12-24", "contents": [null] }
            """);

        Assert.True(result.IsFailure);
        Assert.Equal("content.invalid_document", result.Error?.Code);
    }

    [Fact]
    public void Id_OnlySpaces_IsRefused()
    {
        var result = ContentCatalog.Load("""
            {
              "version": 1, "date": "2026-12-24",
              "contents": [{ "id": "   ", "category": "item" }]
            }
            """);

        Assert.True(result.IsFailure);
        Assert.Equal("content.invalid_id", result.Error?.Code);
    }

    [Fact]
    public void TheShippedDocument_StillLoadsAfterEveryRule()
    {
        // The hardening must not reject the real prehistoric document.
        var json = File.ReadAllText(RepoFile("godot/content/prehistoire.json"));
        var result = ContentCatalog.Load(json);

        Assert.True(result.IsSuccess, result.Error?.Message);
        // The shipped document also carries the legacy activities and the 25 J06 entries.
        Assert.Equal(76, result.Value.Count);
    }

    private static string RepoFile(string relative)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, relative);
            if (File.Exists(candidate))
                return candidate;
            directory = directory.Parent!;
        }

        throw new InvalidOperationException($"Fichier introuvable : {relative}");
    }
}
