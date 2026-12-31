using Libert.Content;
using Libert.Core.Identity;
using Xunit;

namespace Libert.Content.Tests;

public sealed class ContentPackTests
{
    private const string Target = """
        {
          "version": 1,
          "date": "2026-12-30",
          "contents": [
            {
              "id": "prehistoire.item.stone",
              "category": "item",
              "parameters": { "label": { "value": "la pierre" } }
            }
          ]
        }
        """;

    private const string Source = """
        {
          "version": 1,
          "date": "2026-12-30",
          "contents": [
            {
              "id": "prehistoire.item.wood",
              "category": "item",
              "parameters": { "label": { "value": "bois" } },
              "metadata": {
                "version": 2,
                "status": "validated",
                "provenance": { "kind": "primary_source", "source": "Source de test" },
                "labels": { "fr": "Bois", "en-US": "Wood" }
              }
            }
          ]
        }
        """;

    [Fact]
    public void Export_ValidDocument_IsCanonicalAndKeepsProvenance()
    {
        var exported = ContentPack.Export(Source);

        Assert.True(exported.IsSuccess, exported.Error?.Message);
        var catalog = ContentCatalog.Load(exported.Value);
        Assert.True(catalog.IsSuccess, catalog.Error?.Message);
        var entry = catalog.Value.Get(ContentId.Parse("prehistoire.item.wood")).Value;
        Assert.Equal("Source de test", entry.Metadata?.Provenance.Source);
        Assert.Equal("Wood", entry.Metadata?.Labels["en-US"]);
        Assert.EndsWith("\n", exported.Value);
    }

    [Fact]
    public void Export_InvalidDocument_IsRefused()
    {
        var exported = ContentPack.Export(Target.Replace("\"item\"", "\"unknown\""));

        Assert.True(exported.IsFailure);
        Assert.Equal("content.unknown_category", exported.Error?.Code);
    }

    [Fact]
    public void Import_Merge_AddsNewEntriesAndPreservesMetadata()
    {
        var imported = ContentPack.Import(Target, Source);

        Assert.True(imported.IsSuccess, imported.Error?.Message);
        var catalog = ContentCatalog.Load(imported.Value);
        Assert.True(catalog.IsSuccess, catalog.Error?.Message);
        Assert.Equal(2, catalog.Value.Count);
        Assert.Equal("Source de test",
            catalog.Value.Get(ContentId.Parse("prehistoire.item.wood")).Value.Metadata?.Provenance.Source);
    }

    [Fact]
    public void Import_SamePackTwice_IsIdempotent()
    {
        var once = ContentPack.Import(Target, Source);
        Assert.True(once.IsSuccess, once.Error?.Message);

        var twice = ContentPack.Import(once.Value, Source);

        Assert.True(twice.IsSuccess, twice.Error?.Message);
        Assert.Equal(2, ContentCatalog.Load(twice.Value).Value.Count);
    }

    [Fact]
    public void Import_ConflictingDuplicate_IsRefusedWithoutACandidateDocument()
    {
        var conflicting = Source.Replace("prehistoire.item.wood", "prehistoire.item.stone")
            .Replace("bois", "autre chose");

        var imported = ContentPack.Import(Target, conflicting);

        Assert.True(imported.IsFailure);
        Assert.Equal("content.import_conflict", imported.Error?.Code);
    }

    [Fact]
    public void Import_InvalidSource_IsRefusedBeforeMerge()
    {
        var imported = ContentPack.Import(Target, Source.Replace("\"item\"", "\"unknown\""));

        Assert.True(imported.IsFailure);
        Assert.Equal("content.unknown_category", imported.Error?.Code);
    }

    [Fact]
    public void Import_ReplaceUsesTheValidatedSource()
    {
        var imported = ContentPack.Import(Target, Source, ContentImportMode.Replace);

        Assert.True(imported.IsSuccess, imported.Error?.Message);
        var catalog = ContentCatalog.Load(imported.Value);
        Assert.Single(catalog.Value.Entries);
        Assert.Equal("prehistoire.item.wood", catalog.Value.Entries[0].Id.ToString());
    }

    [Fact]
    public void ProvenanceReport_DistinguishesDeclaredAndLegacyEntries()
    {
        var imported = ContentPack.Import(Target, Source);
        Assert.True(imported.IsSuccess, imported.Error?.Message);

        var report = ContentPack.ProvenanceReport(imported.Value);

        Assert.True(report.IsSuccess, report.Error?.Message);
        Assert.Contains("prehistoire.item.stone\tlegacy\tmétadonnées non déclarées", report.Value);
        Assert.Contains("prehistoire.item.wood", report.Value);
        Assert.Contains("provenance=primary_source", report.Value);
        Assert.Contains("source=Source de test", report.Value);
        Assert.Contains("en-US=Wood", report.Value);
    }

    [Fact]
    public void ProvenanceReport_IncludesDeterministicJobAndActivityTraceability()
    {
        var json = """
            {
              "version": 1,
              "date": "2026-12-30",
              "contents": [
                { "id": "test.item.fruit", "category": "item" },
                { "id": "test.item.wood", "category": "item" },
                {
                  "id": "test.job.gatherer",
                  "category": "job",
                  "references": ["test.item.wood", "test.item.fruit"],
                  "parameters": { "produces": { "value": "test.item.fruit" } }
                },
                {
                  "id": "test.activity.harvest",
                  "category": "activity",
                  "references": ["test.job.gatherer"],
                  "parameters": {
                    "action": { "value": "harvest" },
                    "resource": { "value": "test.item.fruit" },
                    "quantity": { "value": 2 }
                  }
                }
              ]
            }
            """;

        var report = ContentPack.ProvenanceReport(json);

        Assert.True(report.IsSuccess, report.Error?.Message);
        var lines = report.Value.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var job = Assert.Single(lines, line =>
            line.StartsWith("test.job.gatherer\t", StringComparison.Ordinal));
        Assert.Contains("legacy", job);
        Assert.Contains("references={test.item.fruit,test.item.wood}", job);
        Assert.Contains("produces=test.item.fruit", job);

        var activity = Assert.Single(lines, line =>
            line.StartsWith("test.activity.harvest\t", StringComparison.Ordinal));
        Assert.Contains("references={test.item.fruit,test.job.gatherer}", activity);
        Assert.Contains("action=harvest", activity);
        Assert.Contains("resource=test.item.fruit", activity);
        Assert.Contains("quantity=2", activity);
        Assert.Contains("mode=manual", activity);
    }

    [Fact]
    public void Build_KeepsRawTraceabilityForSemanticallyInvalidActivity()
    {
        var loaded = ContentCatalog.Load("""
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
            """);
        Assert.True(loaded.IsSuccess, loaded.Error?.Message);

        var report = ContentProvenanceReport.Build(loaded.Value);

        var activity = Assert.Single(report.Split('\n'), line =>
            line.StartsWith("test.activity.bad\t", StringComparison.Ordinal));
        Assert.Contains("references={test.item.fruit}", activity);
        Assert.Contains("action=unknown_action", activity);
        Assert.Contains("resource=test.item.fruit", activity);
    }

    [Fact]
    public void WriteAtomic_ExistingDestination_IsProtectedWithoutForce()
    {
        var folder = Path.Combine(Path.GetTempPath(), "Libert.ContentPack", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var destination = Path.Combine(folder, "document.json");
        File.WriteAllText(destination, "keep");

        var written = ContentPack.WriteAtomic(destination, "replace");

        Assert.True(written.IsFailure);
        Assert.Equal("content.destination_exists", written.Error?.Code);
        Assert.Equal("keep", File.ReadAllText(destination));
    }

    [Fact]
    public void WriteAtomic_ForceWritesCompleteDocument()
    {
        var folder = Path.Combine(Path.GetTempPath(), "Libert.ContentPack", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var destination = Path.Combine(folder, "document.json");
        File.WriteAllText(destination, "keep");

        var written = ContentPack.WriteAtomic(destination, "replace", overwrite: true);

        Assert.True(written.IsSuccess, written.Error?.Message);
        Assert.Equal("replace", File.ReadAllText(destination));
        Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
    }
}
