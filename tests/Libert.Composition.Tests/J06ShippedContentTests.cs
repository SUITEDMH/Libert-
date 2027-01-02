using Libert.Content;
using Libert.Core.Identity;
using Xunit;

namespace Libert.Composition.Tests;

/// <summary>Checks the shipped J06 document, not just the synthetic test pack.</summary>
public sealed class J06ShippedContentTests
{
    [Fact]
    public void PrehistoryDocument_LoadsAndPassesSemanticValidation()
    {
        var loaded = ContentCatalog.Load(File.ReadAllText(
            RepoFile("godot/content/prehistoire.json")));

        Assert.True(loaded.IsSuccess, loaded.Error?.Message);
        var semantic = ContentSemanticValidator.Validate(loaded.Value);
        Assert.True(semantic.IsSuccess, semantic.Error?.Message);
    }

    [Fact]
    public void PrehistoryDocument_ContainsExactlyThe25SequentialJ06Activities()
    {
        var loaded = ContentCatalog.Load(File.ReadAllText(
            RepoFile("godot/content/prehistoire.json")));
        Assert.True(loaded.IsSuccess, loaded.Error?.Message);
        var ids = loaded.Value.Entries
            .Where(entry => entry.Id.Value.StartsWith(
                "prehistoire.activity.j06_a", StringComparison.Ordinal))
            .Select(entry => entry.Id.Value)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(25, ids.Length);
        Assert.Equal(Enumerable.Range(1, 25)
            .Select(number => $"prehistoire.activity.j06_a{number:00}")
            .ToArray(), ids);

        foreach (var id in ids)
        {
            var entry = loaded.Value.Get(ContentId.Parse(id));
            Assert.True(entry.IsSuccess, entry.Error?.Message);
            var parsed = ContentActivityDefinition.FromEntry(
                entry.Value, loaded.Value.Version, loaded.Value);
            Assert.True(parsed.IsSuccess, $"{id}: {parsed.Error?.Message}");
        }
    }

    [Fact]
    public void TransportFiches_DeclareTheirTargetsAndDestinationExplicitly()
    {
        var loaded = ContentCatalog.Load(File.ReadAllText(
            RepoFile("godot/content/prehistoire.json")));
        Assert.True(loaded.IsSuccess, loaded.Error?.Message);

        foreach (var number in new[] { 22, 23, 24, 25 })
        {
            var id = $"prehistoire.activity.j06_a{number:00}";
            var entry = loaded.Value.Get(ContentId.Parse(id));
            Assert.True(entry.IsSuccess, entry.Error?.Message);
            var parsed = ContentActivityDefinition.FromEntry(
                entry.Value, loaded.Value.Version, loaded.Value);
            Assert.True(parsed.IsSuccess, $"{id}: {parsed.Error?.Message}");
            Assert.Equal("camp", parsed.Value.Destination);
        }

        var wood = ContentActivityDefinition.FromEntry(
            loaded.Value.Get(ContentId.Parse("prehistoire.activity.j06_a23")).Value,
            loaded.Value.Version, loaded.Value);
        Assert.Equal(
            new[] { "prehistoire.item.bois" },
            wood.Value.AcceptedResources.Select(resource => resource.Value).ToArray());
        Assert.True(wood.Value.Resource is null);
        Assert.Equal(ContentActivityAction.Transport, wood.Value.Action);

        var meatOrPrey = ContentActivityDefinition.FromEntry(
            loaded.Value.Get(ContentId.Parse("prehistoire.activity.j06_a24")).Value,
            loaded.Value.Version, loaded.Value);
        Assert.Equal(
            new[] { "prehistoire.item.meat", "prehistoire.item.proie_abattue" },
            meatOrPrey.Value.AcceptedResources.Select(resource => resource.Value).ToArray());

        var delivery = ContentActivityDefinition.FromEntry(
            loaded.Value.Get(ContentId.Parse("prehistoire.activity.j06_a25")).Value,
            loaded.Value.Version, loaded.Value);
        Assert.Equal("deliver_stock", delivery.Value.Mode);
        Assert.True(delivery.Value.Resource is null);
        Assert.True(delivery.Value.AcceptedResources.IsEmpty);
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
