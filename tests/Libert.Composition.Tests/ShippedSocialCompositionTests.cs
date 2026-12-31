using Libert.Characters;
using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Time;
using Libert.World;

namespace Libert.Composition.Tests;

public sealed class ShippedSocialCompositionTests
{
    [Theory]
    [InlineData("prehistoire.json")]
    [InlineData("neolithique.json")]
    public void ShippedSocialWorld_MaterializesThroughTheRealDocuments(string fileName)
    {
        var catalog = ContentCatalog.Load(File.ReadAllText(RepoFile("godot/content/" + fileName)));
        Assert.True(catalog.IsSuccess, catalog.Error?.Message);
        var world = catalog.Value.WorldContent!;
        var store = new EntityStore();
        var geometry = WorldContentRegionLoader.MaterializeFresh(
            store, world, catalog.Value.Version);
        Assert.True(geometry.IsSuccess, geometry.Error?.Message);
        var player = CharacterFactory.Create(
            store, "player", new SimulationInstant(0)).Value;

        var result = SocialContentFactory.Materialize(
            store, world, player, new SimulationInstant(0),
            definitionVersion: catalog.Value.Version, walkerSpeed: 8);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(world.Families.Length, store.With<Family>().Length);
        Assert.Equal(world.Families.Sum(family => family.Members.Length) + 1,
            store.With<CharacterIdentity>().Length);
        Assert.Equal(FamilyRole.Member, Families.Membership(store, player).Value.Role);
        Assert.Equal(result.Value.PlayerFamily,
            Families.Membership(store, player).Value.Family);
        foreach (var family in world.Families)
        {
            var entity = result.Value.Families[family.Id];
            Assert.Equal(family.Name, store.Get<Family>(entity).Value.Name);
            foreach (var member in family.Members)
            {
                var character = result.Value.Characters[member.Id];
                Assert.Equal(member.Role, Families.Membership(store, character).Value.Role);
                Assert.Equal(member.Position, store.Get<Location>(character).Value.Position);
            }
        }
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
