using Libert.Content;
using Libert.Core.Identity;
using Xunit;

namespace Libert.Content.Tests;

public sealed class ContentDefinitionVersionTests
{
    [Fact]
    public void DefinitionVersions_UseMetadataVersionAndLegacyDocumentVersion()
    {
        var result = ContentCatalog.Load("""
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
                    "provenance": { "kind": "fiction", "source": "Test" },
                    "labels": { "fr": "La pierre" }
                  }
                },
                {
                  "id": "prehistoire.item.fruit",
                  "category": "item"
                }
              ]
            }
            """);

        Assert.True(result.IsSuccess, result.Error?.Message);
        var versions = result.Value.DefinitionVersions;
        Assert.Equal(3, versions[ContentId.Parse("prehistoire.item.stone")]);
        Assert.Equal(1, versions[ContentId.Parse("prehistoire.item.fruit")]);
        Assert.Equal(2, versions.Count);
    }
}
