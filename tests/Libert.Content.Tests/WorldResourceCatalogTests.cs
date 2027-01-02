using Libert.Core.Identity;
using Libert.World;

namespace Libert.Content.Tests;

public sealed class WorldResourceCatalogTests
{
    [Fact]
    public void ValidResource_LoadsItsRegionPositionAndCapacity()
    {
        var result = ContentCatalog.Load(Document(Resource()));

        Assert.True(result.IsSuccess, result.Error?.Message);
        var resource = Assert.Single(result.Value.WorldContent!.Resources);
        Assert.Equal(ContentId.Parse("test.resource.flint"), resource.Id);
        Assert.Equal(ContentId.Parse("test.item.flint"), resource.Item);
        Assert.Equal(ContentId.Parse("test.region.base"), resource.Region);
        Assert.Equal(new WorldPosition(4, 5), resource.Position);
        Assert.Equal(2, resource.Quantity);
        Assert.Equal(4, resource.Capacity);
        Assert.Equal(1, result.Value.DefinitionVersions[resource.Id]);
    }

    [Fact]
    public void MissingCapacity_DefaultsToTheInitialQuantity()
    {
        var withoutCapacity = System.Text.RegularExpressions.Regex.Replace(
            Resource(), @",\s*""capacity""\s*:\s*4", string.Empty);
        var result = ContentCatalog.Load(Document(withoutCapacity));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(2, Assert.Single(result.Value.WorldContent!.Resources).Capacity);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1001")]
    public void InvalidQuantity_IsRefused(string quantity)
    {
        var resource = Resource().Replace("\"quantity\": 2", $"\"quantity\": {quantity}");
        var result = ContentCatalog.Load(Document(resource));

        Assert.True(result.IsFailure);
        Assert.Equal("content.out_of_range", result.Error?.Code);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("1001")]
    public void InvalidCapacity_IsRefused(string capacity)
    {
        var resource = Resource().Replace("\"capacity\": 4", $"\"capacity\": {capacity}");
        var result = ContentCatalog.Load(Document(resource));

        Assert.True(result.IsFailure);
        Assert.Equal("content.out_of_range", result.Error?.Code);
    }

    [Fact]
    public void MissingItemOrRegion_AndWrongItemCategory_AreRefused()
    {
        var missingItem = ContentCatalog.Load(Document(Resource().Replace(
            "\"item\": \"test.item.flint\",", string.Empty)));
        Assert.True(missingItem.IsFailure);
        Assert.Equal("content.invalid_id", missingItem.Error?.Code);

        var missingRegion = ContentCatalog.Load(Document(Resource().Replace(
            "test.region.base", "test.region.absent")));
        Assert.True(missingRegion.IsFailure);
        Assert.Equal("content.missing_reference", missingRegion.Error?.Code);

        var wrongCategory = ContentCatalog.Load(Document(
            Resource().Replace("test.item.flint", "test.job.gatherer"),
            """{ "id": "test.job.gatherer", "category": "job" }"""));
        Assert.True(wrongCategory.IsFailure);
        Assert.Equal("content.incompatible_content", wrongCategory.Error?.Code);
    }

    [Fact]
    public void ResourceOutsideItsDeclaredRegion_IsRefused()
    {
        var resource = Resource().Replace("\"x\": 4", "\"x\": 50");
        var result = ContentCatalog.Load(Document(resource));

        Assert.True(result.IsFailure);
        Assert.Equal("content.incompatible_content", result.Error?.Code);
    }

    [Fact]
    public void DuplicateResourceIdsAndUnknownFields_AreRefused()
    {
        var duplicate = ContentCatalog.Load(Document(Resource() + "," + Resource()));
        Assert.True(duplicate.IsFailure);
        Assert.Equal("content.duplicate_id", duplicate.Error?.Code);

        var unknown = ContentCatalog.Load(Document(Resource().Replace(
            "\"quantity\": 2", "\"quantity\": 2, \"unknown\": true")));
        Assert.True(unknown.IsFailure);
        Assert.Equal("content.invalid_document", unknown.Error?.Code);
    }

    [Fact]
    public void EditorRoundTrip_PreservesTheWorldBlockAndItsResources()
    {
        var editor = ContentEditor.Load(File.ReadAllText(
            RepoFile("godot/content/neolithique.json")));
        Assert.True(editor.IsSuccess, editor.Error?.Message);
        Assert.True(editor.Value.SetParameter(
            "neolithique.era.base", "wander_speed_per_second", "9").IsSuccess);

        var saved = ContentCatalog.Load(editor.Value.Serialize());

        Assert.True(saved.IsSuccess, saved.Error?.Message);
        Assert.Equal(5, saved.Value.WorldContent!.Resources.Length);
        Assert.Contains(saved.Value.WorldContent.Zones, zone =>
            zone.Id == ContentId.Parse("neolithique.zone.forest"));
        Assert.Contains(saved.Value.WorldContent.Resources, resource =>
            resource.Item == ContentId.Parse("neolithique.item.flint"));
    }

    [Fact]
    public void EditorRemoveItemUsedByResource_IsRefusedBeforeWrite()
    {
        var target = Path.Combine(Path.GetTempPath(),
            "Libert-neolithic-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.Copy(RepoFile("godot/content/neolithique.json"), target);
            var before = File.ReadAllText(target);
            var editor = ContentEditor.Load(before);
            Assert.True(editor.IsSuccess, editor.Error?.Message);
            Assert.True(editor.Value.RemoveEntry("neolithique.item.flint").IsSuccess);

            var saved = editor.Value.Save(target);

            Assert.True(saved.IsFailure);
            Assert.Equal("content.missing_reference", saved.Error?.Code);
            Assert.Equal(before, File.ReadAllText(target));
        }
        finally
        {
            if (File.Exists(target))
                File.Delete(target);
        }
    }

    [Fact]
    public void ShippedDocumentsContainTheForestAndTheNeolithicFlint()
    {
        var prehistory = ContentCatalog.Load(File.ReadAllText(
            RepoFile("godot/content/prehistoire.json")));
        Assert.True(prehistory.IsSuccess, prehistory.Error?.Message);
        Assert.Contains(prehistory.Value.WorldContent!.Zones, zone =>
            zone.Id == ContentId.Parse("prehistoire.zone.forest")
            && zone.Terrain == TerrainKind.Forest);
        Assert.Contains(prehistory.Value.WorldContent.Regions, region =>
            region.Id == ContentId.Parse("prehistoire.region.forest")
            && region.Parent == ContentId.Parse("prehistoire.region.base"));
        Assert.Equal(19, prehistory.Value.WorldContent.Resources.Length);
        Assert.Contains(prehistory.Value.WorldContent.Resources, resource =>
            resource.Item == ContentId.Parse("prehistoire.item.flint")
            && resource.Region == ContentId.Parse("prehistoire.region.forest"));
        Assert.Contains(prehistory.Value.OfCategory(ContentCategory.Item), item =>
            item.Id == ContentId.Parse("prehistoire.item.flint"));

        var neolithic = ContentCatalog.Load(File.ReadAllText(
            RepoFile("godot/content/neolithique.json")));
        Assert.True(neolithic.IsSuccess, neolithic.Error?.Message);
        Assert.Equal(ContentId.Parse("neolithique.era.base"),
            Assert.Single(neolithic.Value.OfCategory(ContentCategory.Era)).Id);
        Assert.Contains(neolithic.Value.WorldContent!.Resources, resource =>
            resource.Item == ContentId.Parse("neolithique.item.flint")
            && resource.Region == ContentId.Parse("neolithique.region.forest")
            && resource.Capacity > resource.Quantity);
        Assert.Contains(neolithic.Value.OfCategory(ContentCategory.Item), item =>
            item.Id == ContentId.Parse("neolithique.item.flint"));
    }

    private static string Resource() => """
        {
          "id": "test.resource.flint",
          "item": "test.item.flint",
          "region": "test.region.base",
          "position": { "x": 4, "y": 5 },
          "quantity": 2,
          "capacity": 4
        }
        """;

    private static string Document(string resources, string? contents = null)
        => $$"""
            {
              "version": 1,
              "date": "2026-12-23",
              "contents": [
                { "id": "test.era.base", "category": "era" },
                { "id": "test.item.flint", "category": "item", "era": "test.era.base" }
                {{(string.IsNullOrWhiteSpace(contents) ? string.Empty : "," + contents)}}
              ],
              "world": {
                "zones": [
                  { "id": "test.zone.root", "name": "root",
                    "bounds": { "min_x": 0, "min_y": 0, "max_x": 10, "max_y": 10 } }
                ],
                "regions": [
                  { "id": "test.region.base", "name": "base",
                    "bounds": { "min_x": 0, "min_y": 0, "max_x": 10, "max_y": 10 },
                    "zones": [ "test.zone.root" ] }
                ],
                "resources": [ {{resources}} ]
              }
            }
            """;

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
