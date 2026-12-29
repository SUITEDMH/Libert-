using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Economy;
using Libert.World;

namespace Libert.Composition.Tests;

public sealed class ShippedWorldCompositionTests
{
    [Theory]
    [InlineData("prehistoire.json", "prehistoire")]
    [InlineData("neolithique.json", "neolithique")]
    public void ShippedWorld_MaterializesThroughTheRegionLoader(
        string fileName, string era)
    {
        var catalog = ContentCatalog.Load(File.ReadAllText(
            RepoFile("godot/content/" + fileName)));
        Assert.True(catalog.IsSuccess, catalog.Error?.Message);
        var world = catalog.Value.WorldContent!;
        var store = new EntityStore();

        var result = WorldContentRegionLoader.MaterializeFresh(
            store, world, catalog.Value.Version);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(world.Zones.Length, store.With<Zone>().Length);
        Assert.Equal(world.Regions.Length, store.With<WorldRegion>().Length);
        Assert.Equal(world.Resources.Length, store.With<ResourceNode>().Length);
        foreach (var definition in world.Resources)
        {
            var id = result.Value.Resources[definition.Id];
            var location = store.Get<Location>(id);
            var node = store.Get<ResourceNode>(id);
            Assert.True(location.IsSuccess, location.Error?.Message);
            Assert.True(node.IsSuccess, node.Error?.Message);
            Assert.Equal(definition.Position, location.Value.Position);
            Assert.Equal(definition.Item, node.Value.Item);
            Assert.Equal(definition.Quantity, node.Value.Quantity);
            Assert.Equal(definition.Capacity, node.Value.Capacity);
            Assert.Equal(definition.Id,
                store.GetEntity(id).Value.DefinitionId);
            Assert.Equal(catalog.Value.Version,
                store.GetEntity(id).Value.DefinitionVersion);
            Assert.True(world.Regions.Single(region =>
                region.Id == definition.Region).Bounds.Contains(definition.Position));
        }
        Assert.Contains(store.With<Zone>(), id =>
            store.GetEntity(id).Value.DefinitionId
                == ContentId.Parse($"{era}.zone.forest"));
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
