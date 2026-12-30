using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Persistence.Snapshots;
using static Libert.Persistence.Tests.TestDatabase;

namespace Libert.Persistence.Tests;

public sealed class NamedSaveTests
{
    [Fact]
    public void SaveName_AcceptsTheDocumentedBoundsAndRejectsInvalidValues()
    {
        Assert.True(SaveName.TryParse("Avant la chasse", out var name));
        Assert.Equal("Avant la chasse", name.Value);
        Assert.True(SaveName.TryParse(new string('x', SaveName.MaxLength), out _));

        foreach (var invalid in new string?[]
                 {
                     null, "", "   ", "ligne\nbreak", new string('x', SaveName.MaxLength + 1)
                 })
        {
            Assert.False(SaveName.TryParse(invalid, out _), $"'{invalid}' must be refused");
        }
        Assert.Throws<ArgumentException>(() => SaveName.Parse(""));
    }

    [Fact]
    public async Task SaveAndList_RoundTripTheOptionalNameWithoutChangingThePayload()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var unnamed = CreateSnapshot();
        var named = CreateSnapshot(name: SaveName.Parse("Avant la chasse"));

        Assert.True((await store.SaveAsync(unnamed)).IsSuccess);
        Assert.True((await store.SaveAsync(named)).IsSuccess);

        var loaded = (await store.LoadAsync(named.Id)).Value;
        Assert.Equal("Avant la chasse", loaded?.Name?.Value);
        Assert.Equal(named.PayloadJson, loaded?.PayloadJson);
        Assert.Null((await store.LoadAsync(unnamed.Id)).Value?.Name);

        var listed = (await store.ListAsync()).Value;
        Assert.Equal("Avant la chasse", listed.Single(info => info.Id == named.Id).Name?.Value);
        Assert.Null(listed.Single(info => info.Id == unnamed.Id).Name);
    }

    [Fact]
    public async Task Rename_ChangesOnlyTheExactSnapshotAndSlotAndAllowsDuplicateNames()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var otherSlot = SaveSlotId.Parse("slot-b");
        var first = CreateSnapshot(name: SaveName.Parse("initial"));
        var second = CreateSnapshot(slotId: otherSlot, name: SaveName.Parse("autre"));
        Assert.True((await store.SaveAsync(first)).IsSuccess);
        Assert.True((await store.SaveAsync(second)).IsSuccess);

        var crossSlot = await store.RenameAsync(first.Id, otherSlot, "mauvais");
        Assert.Equal("persistence.snapshot_not_found", crossSlot.Error?.Code);
        Assert.Equal("initial", (await store.LoadAsync(first.Id)).Value?.Name?.Value);

        Assert.True((await store.RenameAsync(first.Id, SaveSlotId.Default, "renommé")).IsSuccess);
        Assert.True((await store.RenameAsync(second.Id, otherSlot, "renommé")).IsSuccess);
        Assert.Equal("renommé", (await store.LoadAsync(first.Id)).Value?.Name?.Value);
        Assert.Equal("renommé", (await store.LoadAsync(second.Id, otherSlot)).Value?.Name?.Value);
        Assert.Null((await store.LoadAsync(first.Id, otherSlot)).Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ligne\nbreak")]
    public async Task Rename_RejectsAnInvalidNameWithoutChangingTheRow(string invalid)
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var snapshot = CreateSnapshot(name: SaveName.Parse("initial"));
        Assert.True((await store.SaveAsync(snapshot)).IsSuccess);

        var result = await store.RenameAsync(snapshot.Id, SaveSlotId.Default, invalid);

        Assert.Equal("persistence.invalid_save_name", result.Error?.Code);
        Assert.Equal("initial", (await store.LoadAsync(snapshot.Id)).Value?.Name?.Value);
    }

    [Fact]
    public async Task Read_RefusesAWrongSqliteStorageClassForTheName()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var snapshot = CreateSnapshot(name: SaveName.Parse("initial"));
        Assert.True((await store.SaveAsync(snapshot)).IsSuccess);
        database.Query("UPDATE SessionSnapshots SET SaveName = CAST(42 AS BLOB);");

        var loaded = await store.LoadAsync(snapshot.Id);
        var listed = await store.ListAsync();

        Assert.Equal("persistence.snapshot_load_failed", loaded.Error?.Code);
        Assert.Equal("persistence.snapshot_list_failed", listed.Error?.Code);
    }

    [Fact]
    public async Task Read_RefusesAnInvalidNameTextInsteadOfHidingIt()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var snapshot = CreateSnapshot();
        Assert.True((await store.SaveAsync(snapshot)).IsSuccess);
        database.Query("UPDATE SessionSnapshots SET SaveName = '   ';");

        var loaded = await store.LoadAsync(snapshot.Id);

        Assert.Equal("persistence.snapshot_load_failed", loaded.Error?.Code);
    }
}
