using Libert.Content;
using Xunit;

namespace Libert.Content.Tests;

/// <summary>
/// The ordinary content DTOs must not become a second, permissive schema beside
/// the explicitly strict world loader. Unknown fields are refused rather than
/// silently discarded, which could make an author believe an effect or scene
/// was declared when the runtime never saw it.
/// </summary>
public sealed class ContentCatalogStrictShapeTests
{
    private const string Document = """
        {
          "version": 1,
          "date": "2026-12-30",
          "contents": [
            {
              "id": "test.item.stone",
              "category": "item",
              "parameters": {
                "label": { "value": "la pierre" }
              },
              "metadata": {
                "version": 1,
                "status": "draft",
                "provenance": { "kind": "fiction", "source": "Test" },
                "labels": { "fr": "La pierre" }
              }
            }
          ]
        }
        """;

    [Fact]
    public void Load_UnknownDocumentField_IsRefused()
    {
        var json = Document.Replace(
            "\"contents\": [", "\"scene\": \"camp.tscn\", \"contents\": [");

        var loaded = ContentCatalog.Load(json);

        Assert.True(loaded.IsFailure);
        Assert.Equal("content.invalid_document", loaded.Error?.Code);
    }

    [Fact]
    public void Load_UnknownEntryField_IsRefused()
    {
        var json = Document.Replace(
            "\"category\": \"item\"", "\"category\": \"item\", \"effects\": []");

        var loaded = ContentCatalog.Load(json);

        Assert.True(loaded.IsFailure);
        Assert.Equal("content.invalid_document", loaded.Error?.Code);
    }

    [Fact]
    public void Load_UnknownParameterField_IsRefused()
    {
        var json = Document.Replace(
            "\"value\": \"la pierre\"", "\"value\": \"la pierre\", \"unit\": \"m\"");

        var loaded = ContentCatalog.Load(json);

        Assert.True(loaded.IsFailure);
        Assert.Equal("content.invalid_document", loaded.Error?.Code);
    }

    [Fact]
    public void Load_UnknownMetadataField_IsRefused()
    {
        var json = Document.Replace(
            "\"labels\": {", "\"author\": \"Anonyme\", \"labels\": {");

        var loaded = ContentCatalog.Load(json);

        Assert.True(loaded.IsFailure);
        Assert.Equal("content.invalid_document", loaded.Error?.Code);
    }

    [Fact]
    public void Load_UnknownProvenanceField_IsRefused()
    {
        var json = Document.Replace(
            "\"source\": \"Test\"", "\"source\": \"Test\", \"url\": \"https://example.invalid\"");

        var loaded = ContentCatalog.Load(json);

        Assert.True(loaded.IsFailure);
        Assert.Equal("content.invalid_document", loaded.Error?.Code);
    }

    [Fact]
    public void Load_KnownFieldsWithDifferentCase_RemainsReadable()
    {
        var json = Document
            .Replace("\"version\": 1", "\"VERSION\": 1")
            .Replace("\"date\":", "\"DATE\":")
            .Replace("\"contents\":", "\"CONTENTS\":")
            .Replace("\"id\":", "\"ID\":")
            .Replace("\"category\":", "\"CATEGORY\":")
            .Replace("\"parameters\":", "\"PARAMETERS\":")
            .Replace("\"value\":", "\"VALUE\":")
            .Replace("\"metadata\":", "\"METADATA\":")
            .Replace("\"status\":", "\"STATUS\":")
            .Replace("\"provenance\":", "\"PROVENANCE\":")
            .Replace("\"labels\":", "\"LABELS\":")
            .Replace("\"kind\":", "\"KIND\":")
            .Replace("\"source\":", "\"SOURCE\":");

        var loaded = ContentCatalog.Load(json);

        Assert.True(loaded.IsSuccess, loaded.Error?.Message);
    }

    [Theory]
    [InlineData("\"version\": 1", "\"version\": 1, \"VERSION\": 2")]
    [InlineData("\"id\": \"test.item.stone\"", "\"id\": \"test.item.stone\", \"ID\": \"test.item.other\"")]
    [InlineData("\"value\": \"la pierre\"", "\"value\": \"la pierre\", \"VALUE\": \"autre\"")]
    [InlineData("\"source\": \"Test\"", "\"source\": \"Test\", \"SOURCE\": \"Autre\"")]
    public void Load_DuplicatePropertiesWithDifferentCase_AreRefused(
        string original,
        string duplicated)
    {
        var json = Document.Replace(original, duplicated);

        var loaded = ContentCatalog.Load(json);

        Assert.True(loaded.IsFailure, $"Document accepté : {json}");
        Assert.NotNull(loaded.Error);
        Assert.StartsWith("content.", loaded.Error.Code);
    }
}
