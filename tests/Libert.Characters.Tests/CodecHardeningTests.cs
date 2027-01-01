using Libert.Core.Identity;

namespace Libert.Characters.Tests;

/// <summary>
/// Component payloads are part of the save format. Unknown or duplicate
/// fields must not be silently accepted as a different, ambiguous state.
/// </summary>
public sealed class CodecHardeningTests
{
    [Fact]
    public void SocialRelations_ReadRefusesAmbiguousPayloads()
    {
        var codec = new SocialRelationsCodec();
        var target = EntityId.New();

        AssertFailure(codec.Read(null!));
        AssertFailure(codec.Read("{\"links\":[],\"extra\":true}"));
        AssertFailure(codec.Read("{\"links\":[],\"links\":[]}"));
        AssertFailure(codec.Read(
            $"{{\"links\":[{{\"other\":\"{target}\",\"kind\":1,\"strength\":5,\"extra\":true}}]}}"));
        AssertFailure(codec.Read(
            $"{{\"links\":[{{\"other\":\"{target}\",\"other\":\"{target}\",\"kind\":1,\"strength\":5}}]}}"));
    }

    [Fact]
    public void History_ReadRefusesAmbiguousPayloads()
    {
        var codec = new HistoryCodec();

        AssertFailure(codec.Read(null!));
        AssertFailure(codec.Read("{\"entries\":[],\"extra\":true}"));
        AssertFailure(codec.Read("{\"entries\":[],\"entries\":[]}"));
        AssertFailure(codec.Read(
            "{\"entries\":[{\"when\":1,\"kind\":\"event.birth\",\"extra\":true}]}"));
        AssertFailure(codec.Read(
            "{\"entries\":[{\"when\":1,\"when\":2,\"kind\":\"event.birth\"}]}"));
    }

    [Fact]
    public void InheritancePlan_ReadRefusesAmbiguousPayloads()
    {
        var codec = new InheritancePlanCodec();
        var recipient = EntityId.New();

        AssertFailure(codec.Read(null!));
        AssertFailure(codec.Read(
            "{\"mode\":\"Equal\",\"beneficiaries\":[],\"extra\":true}"));
        AssertFailure(codec.Read(
            $"{{\"mode\":\"Equal\",\"beneficiaries\":[{{\"recipient\":\"{recipient}\",\"weight\":1,\"extra\":true}}]}}"));
        AssertFailure(codec.Read(
            $"{{\"mode\":\"Equal\",\"beneficiaries\":[{{\"recipient\":\"{recipient}\",\"recipient\":\"{recipient}\",\"weight\":1}}]}}"));
    }

    [Fact]
    public void FamilyLinks_ReadRefuseAmbiguousPayloads()
    {
        var target = EntityId.New();
        var alliances = new FamilyAlliancesCodec();
        var conflicts = new FamilyConflictsCodec();

        AssertFailure(alliances.Read("{\"alliances\":[],\"extra\":true}"));
        AssertFailure(alliances.Read(
            $"{{\"alliances\":[{{\"other\":\"{target}\",\"formedAt\":1,\"extra\":true}}]}}"));
        AssertFailure(conflicts.Read("{\"conflicts\":[],\"extra\":true}"));
        AssertFailure(conflicts.Read(
            $"{{\"conflicts\":[{{\"other\":\"{target}\",\"level\":1,\"declaredAt\":1,\"extra\":true}}]}}"));
        AssertFailure(alliances.Read(null!));
        AssertFailure(conflicts.Read(null!));
    }

    [Fact]
    public void Write_RefusesUninitializedImmutableArrays()
    {
        Assert.Throws<InvalidOperationException>(() =>
            new SocialRelationsCodec().Write(new SocialRelations(default)));
        Assert.Throws<InvalidOperationException>(() =>
            new HistoryCodec().Write(new LifeHistory(default)));
        Assert.Throws<InvalidOperationException>(() =>
            new FamilyAlliancesCodec().Write(new FamilyAlliances(default)));
        Assert.Throws<InvalidOperationException>(() =>
            new FamilyConflictsCodec().Write(new FamilyConflicts(default)));
    }

    private static void AssertFailure(Libert.Core.Results.Result<Libert.Characters.SocialRelations> result)
        => Assert.True(result.IsFailure);

    private static void AssertFailure(Libert.Core.Results.Result<Libert.Characters.LifeHistory> result)
        => Assert.True(result.IsFailure);

    private static void AssertFailure(Libert.Core.Results.Result<Libert.Characters.InheritancePlan> result)
        => Assert.True(result.IsFailure);

    private static void AssertFailure(Libert.Core.Results.Result<Libert.Characters.FamilyAlliances> result)
        => Assert.True(result.IsFailure);

    private static void AssertFailure(Libert.Core.Results.Result<Libert.Characters.FamilyConflicts> result)
        => Assert.True(result.IsFailure);
}
