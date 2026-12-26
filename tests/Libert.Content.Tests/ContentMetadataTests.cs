using System.Text.Json.Nodes;
using Libert.Content;
using Libert.Core.Identity;
using Xunit;

namespace Libert.Content.Tests;

public sealed class ContentMetadataTests
{
    private const string DocumentWithMetadata = """
        {
          "version": 1,
          "date": "2026-12-24",
          "contents": [
            {
              "id": "prehistoire.item.stone",
              "category": "item",
              "metadata": {
                "version": 3,
                "status": "validated",
                "provenance": {
                  "kind": "primary_source",
                  "source": "  Source primaire de test  "
                },
                "labels": {
                  "fr": "La pierre",
                  "en-US": "The stone"
                }
              }
            }
          ]
        }
        """;

    [Fact]
    public void Load_WithMetadata_PreservesDefinitionMetadataAndLocalizedLabels()
    {
        var result = ContentCatalog.Load(DocumentWithMetadata);

        Assert.True(result.IsSuccess, result.Error?.Message);
        var entry = result.Value.Get(ContentId.Parse("prehistoire.item.stone")).Value;
        Assert.NotNull(entry.Metadata);
        Assert.Equal(3, entry.Metadata.Version);
        Assert.Equal(ContentStatus.Validated, entry.Metadata.Status);
        Assert.Equal(ContentProvenanceKind.PrimarySource, entry.Metadata.Provenance.Kind);
        Assert.Equal("Source primaire de test", entry.Metadata.Provenance.Source);
        Assert.Equal("La pierre", entry.Metadata.Labels["fr"]);
        Assert.Equal("The stone", entry.Metadata.Labels["en-US"]);
    }

    [Fact]
    public void Load_WithoutMetadata_KeepsLegacyEntryReadableButUndeclared()
    {
        var result = ContentCatalog.Load("""
            {
              "version": 1, "date": "2026-12-24",
              "contents": [{ "id": "prehistoire.item.stone", "category": "item" }]
            }
            """);

        Assert.True(result.IsSuccess, result.Error?.Message);
        var entry = result.Value.Get(ContentId.Parse("prehistoire.item.stone")).Value;
        Assert.Null(entry.Metadata);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("null")]
    public void Load_InvalidMetadataVersion_IsRefused(string version)
    {
        var result = ContentCatalog.Load(DocumentWithMetadata.Replace(
            "\"version\": 3", $"\"version\": {version}"));

        Assert.True(result.IsFailure);
        Assert.Equal("content.invalid_document", result.Error?.Code);
    }

    [Fact]
    public void Load_UnknownStatus_IsRefused()
    {
        var result = ContentCatalog.Load(DocumentWithMetadata.Replace(
            "\"status\": \"validated\"", "\"status\": \"approved\""));

        Assert.True(result.IsFailure);
        Assert.Equal("content.invalid_document", result.Error?.Code);
    }

    [Theory]
    [InlineData("rumor", "Source de test")]
    [InlineData("primary_source", "   ")]
    public void Load_InvalidProvenance_IsRefused(string kind, string source)
    {
        var result = ContentCatalog.Load(DocumentWithMetadata
            .Replace("\"kind\": \"primary_source\"", $"\"kind\": \"{kind}\"")
            .Replace("\"source\": \"  Source primaire de test  \"",
                $"\"source\": \"{source}\""));

        Assert.True(result.IsFailure);
        Assert.Equal("content.invalid_document", result.Error?.Code);
    }

    [Theory]
    [InlineData("fr_FR", "La pierre")]
    [InlineData("fr", "   ")]
    public void Load_InvalidLocalization_IsRefused(string locale, string label)
    {
        var result = ContentCatalog.Load(DocumentWithMetadata.Replace(
            "\"fr\": \"La pierre\"", $"\"{locale}\": \"{label}\""));

        Assert.True(result.IsFailure);
        Assert.Equal("content.invalid_document", result.Error?.Code);
    }

    [Fact]
    public void Load_ExplicitNullMetadata_IsNotSilentlyTreatedAsLegacy()
    {
        var result = ContentCatalog.Load("""
            {
              "version": 1, "date": "2026-12-24",
              "contents": [{
                "id": "prehistoire.item.stone",
                "category": "item",
                "metadata": null
              }]
            }
            """);

        Assert.True(result.IsFailure);
        Assert.Equal("content.invalid_document", result.Error?.Code);
    }

    [Fact]
    public void Editor_Upsert_PreservesMetadataAndSetMetadataCanRemoveItExplicitly()
    {
        var editor = ContentEditor.Load(DocumentWithMetadata).Value;
        var id = "prehistoire.item.stone";

        Assert.True(editor.UpsertEntry(id, "item").IsSuccess);
        var preserved = ContentCatalog.Load(editor.Serialize());
        Assert.True(preserved.IsSuccess, preserved.Error?.Message);
        Assert.NotNull(preserved.Value.Get(ContentId.Parse(id)).Value.Metadata);

        Assert.True(editor.SetMetadata(id, null).IsSuccess);
        var removed = ContentCatalog.Load(editor.Serialize());
        Assert.True(removed.IsSuccess, removed.Error?.Message);
        Assert.Null(removed.Value.Get(ContentId.Parse(id)).Value.Metadata);
        Assert.False(editor.Serialize().Contains("\"metadata\"", StringComparison.Ordinal));
    }

    [Fact]
    public void Editor_AddEntry_AcceptsAnExplicitMetadataObject()
    {
        var editor = ContentEditor.Load("""
            { "version": 1, "date": "2026-12-24", "contents": [] }
            """).Value;
        var metadata = JsonNode.Parse("""
            {
              "version": 1,
              "status": "draft",
              "provenance": { "kind": "fiction", "source": "Prototype" },
              "labels": { "fr": "Objet de test" }
            }
            """)!.AsObject();

        Assert.True(editor.AddEntry("prehistoire.item.test", "item", metadata: metadata).IsSuccess);
        var loaded = ContentCatalog.Load(editor.Serialize());
        Assert.True(loaded.IsSuccess, loaded.Error?.Message);
        var entry = loaded.Value.Get(ContentId.Parse("prehistoire.item.test")).Value;
        Assert.Equal(ContentStatus.Draft, entry.Metadata?.Status);
        Assert.Equal("Objet de test", entry.Metadata?.Labels["fr"]);
    }
}
