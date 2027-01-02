using Libert.Content;
using Libert.Core.Identity;

namespace Libert.Content.Tests;

/// <summary>
/// The loader contract from ARCH-001 §11 and the docs/README versioning
/// rules: higher versions are refused, duplicates, malformed ids,
/// missing references, cycles, out-of-range values and unknown eras all
/// carry stable content.* codes, and the shipped prehistoric document
/// loads as a whole.
/// </summary>
public sealed class ContentCatalogTests
{
    [Fact]
    public void Load_ValidDocument_QueriesWork()
    {
        var result = ContentCatalog.Load("""
            {
              "version": 1,
              "date": "2026-12-24",
              "contents": [
                {
                  "id": "prehistoire.era.base",
                  "category": "era",
                  "parameters": {
                    "reach": { "value": 2, "min": 0, "max": 10 }
                  },
                  "references": ["prehistoire.item.stone"]
                },
                {
                  "id": "prehistoire.item.stone",
                  "category": "item",
                  "era": "prehistoire.era.base",
                  "parameters": { "label": { "value": "la pierre" } }
                }
              ]
            }
            """);

        Assert.True(result.IsSuccess, result.Error?.Message);
        var catalog = result.Value;
        Assert.Equal(1, catalog.Version);
        Assert.Equal(2, catalog.Count);

        var stone = catalog.Get(ContentId.Parse("prehistoire.item.stone"));
        Assert.True(stone.IsSuccess);
        Assert.Equal(ContentCategory.Item, stone.Value.Category);
        Assert.Equal(ContentId.Parse("prehistoire.era.base"), stone.Value.Era);
        Assert.Equal("la pierre",
            stone.Value.Parameter("label").Value.AsText("label").Value);

        var era = catalog.Get(ContentId.Parse("prehistoire.era.base"));
        Assert.Equal(2m, era.Value.Parameter("reach").Value.Number);

        Assert.Single(catalog.OfCategory(ContentCategory.Era));
        Assert.Single(catalog.OfEra(ContentId.Parse("prehistoire.era.base")));
    }

    [Fact]
    public void Load_VersionAboveKnown_IsRefused()
    {
        var result = ContentCatalog.Load("""
            { "version": 99, "date": "2026-12-24", "contents": [] }
            """);

        Assert.True(result.IsFailure);
        Assert.Equal("content.version_too_high", result.Error?.Code);
    }

    [Theory]
    [InlineData("""{ "version": 0, "date": "2026-12-24", "contents": [] }""")]
    [InlineData("""{ "date": "2026-12-24", "contents": [] }""")]
    [InlineData("""{ "version": 1, "contents": [] }""")]
    [InlineData("""{ "version": 1, "date": "pas-une-date", "contents": [] }""")]
    [InlineData("""{ "version": 1, "date": "2026-12-24" }""")]
    public void Load_BrokenHeaders_AreRefused(string json)
    {
        var result = ContentCatalog.Load(json);

        Assert.True(result.IsFailure);
        Assert.Equal("content.invalid_document", result.Error?.Code);
    }

    [Fact]
    public void Load_MalformedJson_IsRefused()
    {
        var result = ContentCatalog.Load("{ pas du json");

        Assert.True(result.IsFailure);
        Assert.Equal("content.parse_error", result.Error?.Code);
    }

    [Fact]
    public void Load_DuplicateId_IsRefused()
    {
        var result = ContentCatalog.Load("""
            {
              "version": 1, "date": "2026-12-24",
              "contents": [
                { "id": "prehistoire.item.stone", "category": "item" },
                { "id": "prehistoire.item.stone", "category": "item" }
              ]
            }
            """);

        Assert.True(result.IsFailure);
        Assert.Equal("content.duplicate_id", result.Error?.Code);
    }

    [Theory]
    [InlineData("UPPER.id")]
    [InlineData("a..b")]
    [InlineData("")]
    public void Load_MalformedId_IsRefused(string id)
    {
        var result = ContentCatalog.Load($$"""
            {
              "version": 1, "date": "2026-12-24",
              "contents": [{ "id": "{{id}}", "category": "item" }]
            }
            """);

        Assert.True(result.IsFailure);
        Assert.Equal("content.invalid_id", result.Error?.Code);
    }

    [Fact]
    public void Load_UnknownCategory_IsRefused()
    {
        var result = ContentCatalog.Load("""
            {
              "version": 1, "date": "2026-12-24",
              "contents": [{ "id": "prehistoire.item.x", "category": "gizmo" }]
            }
            """);

        Assert.True(result.IsFailure);
        Assert.Equal("content.unknown_category", result.Error?.Code);
    }

    [Fact]
    public void Load_MissingReference_IsRefused()
    {
        var result = ContentCatalog.Load("""
            {
              "version": 1, "date": "2026-12-24",
              "contents": [
                {
                  "id": "prehistoire.era.base", "category": "era",
                  "references": ["prehistoire.item.absent"]
                }
              ]
            }
            """);

        Assert.True(result.IsFailure);
        Assert.Equal("content.missing_reference", result.Error?.Code);
    }

    [Fact]
    public void Load_CyclicReferences_AreRefused()
    {
        var result = ContentCatalog.Load("""
            {
              "version": 1, "date": "2026-12-24",
              "contents": [
                {
                  "id": "prehistoire.item.a", "category": "item",
                  "references": ["prehistoire.item.b"]
                },
                {
                  "id": "prehistoire.item.b", "category": "item",
                  "references": ["prehistoire.item.a"]
                }
              ]
            }
            """);

        Assert.True(result.IsFailure);
        Assert.Equal("content.cycle", result.Error?.Code);
    }

    [Theory]
    [InlineData("""{ "value": 5, "min": 1, "max": 3 }""")]
    [InlineData("""{ "value": 0, "min": 1, "max": 10 }""")]
    public void Load_ParameterOutOfDeclaredBounds_IsRefused(string parameter)
    {
        var result = ContentCatalog.Load($$"""
            {
              "version": 1, "date": "2026-12-24",
              "contents": [
                {
                  "id": "prehistoire.era.base", "category": "era",
                  "parameters": { "reach": {{parameter}} }
                }
              ]
            }
            """);

        Assert.True(result.IsFailure);
        Assert.Equal("content.out_of_range", result.Error?.Code);
    }

    [Fact]
    public void Load_UnknownEra_IsRefused()
    {
        var result = ContentCatalog.Load("""
            {
              "version": 1, "date": "2026-12-24",
              "contents": [
                {
                  "id": "prehistoire.item.stone", "category": "item",
                  "era": "prehistoire.era.absent"
                }
              ]
            }
            """);

        Assert.True(result.IsFailure);
        Assert.Equal("content.unknown_era", result.Error?.Code);
    }

    [Fact]
    public void Load_EraTargetThatIsNotAnEraEntry_IsRefused()
    {
        var result = ContentCatalog.Load("""
            {
              "version": 1, "date": "2026-12-24",
              "contents": [
                { "id": "prehistoire.item.stone", "category": "item" },
                {
                  "id": "prehistoire.item.other", "category": "item",
                  "era": "prehistoire.item.stone"
                }
              ]
            }
            """);

        Assert.True(result.IsFailure);
        Assert.Equal("content.unknown_era", result.Error?.Code);
    }

    [Fact]
    public void ShippedPrehistoryDocument_LoadsAndDeclaresItsRules()
    {
        var json = File.ReadAllText(RepoFile("godot/content/prehistoire.json"));
        var result = ContentCatalog.Load(json);

        Assert.True(result.IsSuccess, result.Error?.Message);
        var catalog = result.Value;

        var era = catalog.Get(ContentId.Parse("prehistoire.era.base"));
        Assert.True(era.IsSuccess);
        Assert.Equal(ContentCategory.Era, era.Value.Category);
        Assert.Equal(2m,
            era.Value.Parameter("interaction_reach_cells").Value.Number);
        Assert.Equal(8m,
            era.Value.Parameter("wander_speed_per_second").Value.Number);
        Assert.Equal(12m,
            era.Value.Parameter("simulation_radius_cells").Value.Number);

        var stone = catalog.Get(ContentId.Parse("prehistoire.item.stone"));
        Assert.True(stone.IsSuccess);
        Assert.Equal("la pierre",
            stone.Value.Parameter("label").Value.AsText("label").Value);

        var outfit = catalog.Get(ContentId.Parse("prehistoire.appearance.outfit"));
        Assert.True(outfit.IsSuccess);
        Assert.Equal(4, outfit.Value.References.Length);
        Assert.Equal(72, catalog.OfEra(ContentId.Parse("prehistoire.era.base")).Length);

        // The era declares its systems in document order: the host builds
        // its registration list from exactly this sequence.
        var eraId = ContentId.Parse("prehistoire.era.base");
        var systems = catalog.OfCategory(ContentCategory.Simulation)
            .Where(entry => entry.Era == eraId)
            .Select(entry => entry.Parameter("system_id").Value
                .AsText("system_id").Value)
            .ToArray();
        Assert.Equal(
            new[] { "ai.needs", "ai.health", "ai.wander", "ai.aging", "ai.weather", "ai.incidents",
                    "world.regrowth" },
            systems);
        Assert.Equal(1, catalog.Version);
        Assert.NotNull(catalog.WorldContent);
        Assert.Equal(8, catalog.WorldContent.Zones.Length);
        Assert.Equal(2, catalog.WorldContent.Regions.Length);

        var activities = catalog.OfCategory(ContentCategory.Activity).ToArray();
        Assert.Equal(29, activities.Length);
        Assert.Contains(activities, entry =>
            entry.Id == ContentId.Parse("prehistoire.activity.assign_gatherer"));
        Assert.Contains(activities, entry =>
            entry.Id == ContentId.Parse("prehistoire.activity.harvest_fruit"));
        Assert.Contains(activities, entry =>
            entry.Id == ContentId.Parse("prehistoire.activity.add_fruit"));
        Assert.Equal(25, activities.Count(entry => entry.Id.Value.StartsWith(
            "prehistoire.activity.j06_a", StringComparison.Ordinal)));
        foreach (var activity in activities)
        {
            var parsed = ContentActivityDefinition.FromEntry(
                activity, catalog.Version, catalog);
            Assert.True(parsed.IsSuccess, parsed.Error?.Message);
        }

        // The jobs and resources of the base economy travel with the era.
        var jobs = catalog.OfCategory(ContentCategory.Job).ToArray();
        Assert.Equal(3, jobs.Length);
        Assert.Contains(jobs, job =>
            job.Parameter("label").Value.AsText("label").Value == "cueilleur");
        Assert.Contains(jobs, job => job.Id == ContentId.Parse("prehistoire.job.collector"));
        Assert.Equal(28, catalog.OfCategory(ContentCategory.Item).Length);
    }

    /// <summary>Walks up from the test bin directory to the repository
    /// root, where the shipped content documents live.</summary>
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
