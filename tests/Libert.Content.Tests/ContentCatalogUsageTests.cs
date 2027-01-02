using Libert.Content;
using Libert.Core.Identity;
using Xunit;

namespace Libert.Content.Tests;

/// <summary>
/// Who points at whom. The editor shows this before a removal, so it has to be
/// right about both ways an entry can depend on another: an explicit reference,
/// and belonging to an era.
/// </summary>
public sealed class ContentCatalogUsageTests
{
    private static ContentCatalog Shipped()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName,
                "godot/content/prehistoire.json");
            if (File.Exists(candidate))
            {
                var catalog = ContentCatalog.Load(File.ReadAllText(candidate));
                Assert.True(catalog.IsSuccess, catalog.Error?.Message);
                return catalog.Value;
            }

            directory = directory.Parent!;
        }

        throw new InvalidOperationException("Document du depot introuvable.");
    }

    [Fact]
    public void TheEra_IsUsedByEverythingThatBelongsToIt()
    {
        var catalog = Shipped();
        var era = ContentId.Parse("prehistoire.era.base");

        var users = catalog.UsedBy(era);

        Assert.Equal(catalog.OfEra(era).Length, users.Length);
        Assert.All(users, entry => Assert.Equal(era, entry.Era));
    }

    [Fact]
    public void AnExplicitReference_CountsAsUsage()
    {
        var catalog = Shipped();

        var users = catalog.UsedBy(ContentId.Parse("prehistoire.appearance.outfit_red"));

        var ids = users.Select(entry => entry.Id.ToString()).ToArray();
        Assert.Contains("prehistoire.appearance.outfit", ids);
        Assert.Contains("prehistoire.era.base", ids);
    }

    [Fact]
    public void AnUnknownEntry_HasNoUser()
        => Assert.Empty(Shipped().UsedBy(ContentId.Parse("prehistoire.item.ghost")));

    [Fact]
    public void NoEntryIsItsOwnUser()
    {
        var catalog = Shipped();
        foreach (var entry in catalog.OfCategory(ContentCategory.Appearance))
            Assert.DoesNotContain(catalog.UsedBy(entry.Id), user => user.Id == entry.Id);
    }
}
