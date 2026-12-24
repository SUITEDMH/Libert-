using System.Collections.Immutable;
using System.Text.Json;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;

namespace Libert.Characters.Tests;

public sealed class WorkshopAppearanceTests
{
    private static readonly SimulationInstant BornAt =
        new(TimeSpan.TicksPerSecond);

    private static string StateJson(
        string age = "adulte",
        string lignee = "sapiens",
        string sexe = "homme",
        int mois = 60,
        string texture = "boucles",
        string barbe = "temps",
        string pagne = "court",
        string haut = "epaule",
        string collier = "coquillage",
        string ocre = "rouge",
        string teint = "#7b4c31",
        string cheveux = "#17110e",
        string cPagne = "#a87444",
        string cHaut = "#a87444",
        string periode = "paleo_moyen")
        => JsonSerializer.Serialize(new
        {
            periode, age, lignee, sexe, teint, mois, texture, cheveux,
            barbe, pagne, c_pagne = cPagne, haut, c_haut = cHaut,
            collier, ocre
        });

    private static string ValueOf(
        ImmutableArray<AppearanceFeature> features, string key)
        => features.First(feature => feature.Feature.Value == key).Value;

    private static bool HasLayer(
        ImmutableArray<AppearanceFeature> features, string layer)
        => features.Any(feature =>
            feature.Feature.Value == $"appearance.layer.{layer}");

    [Fact]
    public void Parse_ValidExport_ReturnsTheState()
    {
        var parsed = WorkshopAppearance.Parse(StateJson());

        Assert.True(parsed.IsSuccess);
        Assert.Equal("paleo_moyen", parsed.Value.Periode);
        Assert.Equal("adulte", parsed.Value.Age);
        Assert.Equal("sapiens", parsed.Value.Lignee);
        Assert.Equal("homme", parsed.Value.Sexe);
        Assert.Equal(60, parsed.Value.Mois);
        Assert.Equal("rouge", parsed.Value.Ocre);
    }

    [Theory]
    [InlineData("{not json")]
    [InlineData("[]")]
    [InlineData("")]
    public void Parse_RefusesMalformedJson(string json)
    {
        Assert.Equal("workshop.invalid_json",
            WorkshopAppearance.Parse(json).Error?.Code);
    }

    [Fact]
    public void Parse_RefusesAMissingField()
    {
        var json = StateJson().Replace(",\"ocre\":\"rouge\"", string.Empty);

        Assert.Equal("workshop.invalid_state",
            WorkshopAppearance.Parse(json).Error?.Code);
    }

    [Fact]
    public void Parse_RefusesValuesOutsideTheWorkshopRules()
    {
        Assert.Equal("workshop.invalid_value",
            WorkshopAppearance.Parse(StateJson(age: "vieux")).Error?.Code);
        Assert.Equal("workshop.invalid_value",
            WorkshopAppearance.Parse(StateJson(periode: "mesozoique"))
                .Error?.Code);
        Assert.Equal("workshop.invalid_value",
            WorkshopAppearance.Parse(StateJson(ocre: "verte")).Error?.Code);
    }

    [Fact]
    public void Parse_RefusesBadColorsAndNegativeMonths()
    {
        Assert.Equal("workshop.invalid_state",
            WorkshopAppearance.Parse(StateJson(teint: "brown")).Error?.Code);
        Assert.Equal("workshop.invalid_state",
            WorkshopAppearance.Parse(StateJson(mois: -1)).Error?.Code);
    }

    [Fact]
    public void ToFeatures_AdultMan_FollowsTheWorkshopRules()
    {
        var features = WorkshopAppearance
            .ToFeatures(WorkshopAppearance.Parse(StateJson()).Value).Value;

        var expected = new[]
        {
            ("appearance.period", "paleo_moyen"),
            ("appearance.lineage", "sapiens"),
            ("appearance.sex", "homme"),
            ("appearance.age_stage", "adulte"),
            ("appearance.skin_tone", "#7b4c31"),
            ("appearance.hair_growth_months", "60"),
            ("appearance.hair_color", "#17110e"),
            ("appearance.hair_length", "taille"),
            ("appearance.hair_texture", "boucles"),
            ("appearance.layer.corps", "#7b4c31"),
            ("appearance.layer.yeux", "#1b100b"),
            ("appearance.layer.ocre", "#c4461f"),
            ("appearance.layer.pagne_court", "#a87444"),
            ("appearance.layer.haut_epaule", "#a87444"),
            ("appearance.layer.collier", "#f4e4c4"),
            ("appearance.layer.barbe_tres_longue", "#17110e"),
            ("appearance.layer.cheveux_taille_boucles", "#17110e"),
        };
        Assert.Equal(expected.Length, features.Length);
        for (var index = 0; index < expected.Length; index++)
        {
            Assert.Equal(expected[index].Item1, features[index].Feature.Value);
            Assert.Equal(expected[index].Item2, features[index].Value);
        }
    }

    [Fact]
    public void ToFeatures_NewbornIsLockedToSwaddlingAndDown()
    {
        var features = WorkshopAppearance.ToFeatures(
            WorkshopAppearance.Parse(StateJson(
                age: "nouveau_ne", lignee: "denisovien", sexe: "femme",
                mois: 0, texture: "lisses", barbe: "temps", pagne: "long",
                haut: "cape", collier: "pierre", ocre: "jaune")).Value).Value;

        Assert.DoesNotContain(features,
            feature => feature.Feature.Value is "appearance.lineage"
                or "appearance.sex" or "appearance.hair_texture");
        Assert.Equal("duvet", ValueOf(features, "appearance.hair_length"));
        Assert.Equal(
            ["corps", "yeux", "lange", "duvet"],
            features.Where(feature =>
                    feature.Feature.Value.StartsWith("appearance.layer.",
                        StringComparison.Ordinal))
                .Select(feature => feature.Feature.Value[
                    "appearance.layer.".Length..])
                .ToArray());
        Assert.Equal("#a87444", ValueOf(features, "appearance.layer.lange"));
    }

    [Fact]
    public void ToFeatures_CrawlingBaby_UsesTheFixedShortGarment()
    {
        var features = WorkshopAppearance.ToFeatures(
            WorkshopAppearance.Parse(StateJson(
                age: "quatre_pattes", pagne: "long", haut: "cape",
                collier: "os", ocre: "rouge")).Value).Value;

        Assert.Equal(
            ["corps", "yeux", "pagne_court", "duvet"],
            features.Where(feature =>
                    feature.Feature.Value.StartsWith("appearance.layer.",
                        StringComparison.Ordinal))
                .Select(feature => feature.Feature.Value[
                    "appearance.layer.".Length..])
                .ToArray());
    }

    [Theory]
    [InlineData(2, "homme", "adulte", "temps", null)]
    [InlineData(3, "homme", "adulte", "temps", "barbe_courte")]
    [InlineData(11, "homme", "adulte", "temps", "barbe_courte")]
    [InlineData(12, "homme", "adulte", "temps", "barbe_longue")]
    [InlineData(47, "homme", "adulte", "temps", "barbe_longue")]
    [InlineData(48, "homme", "adulte", "temps", "barbe_tres_longue")]
    [InlineData(60, "femme", "adulte", "temps", null)]
    [InlineData(60, "homme", "enfant", "temps", null)]
    [InlineData(60, "homme", "adulte", "aucune", null)]
    [InlineData(60, "homme", "ancien", "temps", "barbe_tres_longue")]
    public void ToFeatures_BeardFollowsAgeSexAndMonths(
        int mois, string sexe, string age, string barbe, string? layer)
    {
        var features = WorkshopAppearance.ToFeatures(
            WorkshopAppearance.Parse(StateJson(
                age: age, sexe: sexe, mois: mois, barbe: barbe)).Value).Value;

        if (layer is null)
            Assert.DoesNotContain(features,
                feature => feature.Feature.Value.Contains("barbe_",
                    StringComparison.Ordinal));
        else
            Assert.True(HasLayer(features, layer));
    }

    [Theory]
    [InlineData(0, "court")]
    [InlineData(5, "court")]
    [InlineData(6, "epaules")]
    [InlineData(17, "epaules")]
    [InlineData(18, "dos")]
    [InlineData(47, "dos")]
    [InlineData(48, "taille")]
    [InlineData(96, "taille")]
    public void ToFeatures_HairLengthFollowsMonthsUncut(int mois, string length)
    {
        var features = WorkshopAppearance.ToFeatures(
            WorkshopAppearance.Parse(StateJson(mois: mois)).Value).Value;

        Assert.Equal(length, ValueOf(features, "appearance.hair_length"));
    }

    [Fact]
    public void ToFeatures_NoOptionalLayersWhenNothingIsChosen()
    {
        var features = WorkshopAppearance.ToFeatures(
            WorkshopAppearance.Parse(StateJson(
                ocre: "aucune", haut: "aucun", collier: "aucun",
                barbe: "aucune")).Value).Value;

        Assert.DoesNotContain(features,
            feature => feature.Feature.Value is "appearance.layer.ocre"
                or "appearance.layer.collier"
                || feature.Feature.Value.Contains("barbe_",
                    StringComparison.Ordinal)
                || feature.Feature.Value.Contains("haut_",
                    StringComparison.Ordinal));
        Assert.True(HasLayer(features, "pagne_court"));
    }

    [Fact]
    public void Parse_IgnoresTheExportedCouchesList()
    {
        var json = StateJson().TrimEnd('}')
            + ",\"couches\":[[\"corps\",\"#ffffff\"]]}";

        var features = WorkshopAppearance.ToFeatures(
            WorkshopAppearance.Parse(json).Value).Value;

        Assert.Equal("#7b4c31", ValueOf(features, "appearance.layer.corps"));
    }

    [Fact]
    public void Apply_RecordsFeaturesAndRefusesUnknownEntities()
    {
        var store = new EntityStore();
        var character = CharacterFactory.Create(store, "Ayla", BornAt).Value;

        Assert.True(WorkshopAppearance.ApplyJson(store, character, StateJson())
            .IsSuccess);
        var features = Appearances.FeaturesOf(store, character).Value;
        Assert.Equal(17, features.Length);
        Assert.Equal("paleo_moyen", ValueOf(features, "appearance.period"));

        Assert.Equal("entity.unknown",
            WorkshopAppearance.ApplyJson(store, new EntityId(Guid.NewGuid()),
                StateJson()).Error?.Code);
        Assert.Equal("workshop.invalid_json",
            WorkshopAppearance.ApplyJson(store, character, "{").Error?.Code);
    }

    [Fact]
    public void Apply_ReplacesFeaturesAndDropsStaleLayersOnly()
    {
        var store = new EntityStore();
        var character = CharacterFactory.Create(store, "Ayla", BornAt).Value;
        var outfit = ContentId.Parse("prehistoire.appearance.outfit");
        Assert.True(Appearances.Set(store, character, outfit, "tenue").IsSuccess);

        Assert.True(WorkshopAppearance.ApplyJson(store, character, StateJson())
            .IsSuccess);
        Assert.True(WorkshopAppearance.ApplyJson(store, character, StateJson(
                age: "enfant", sexe: "femme", mois: 5, ocre: "aucune",
                haut: "aucun", collier: "aucun", barbe: "temps")).IsSuccess);

        var features = Appearances.FeaturesOf(store, character).Value;
        Assert.Equal("tenue", ValueOf(features, "prehistoire.appearance.outfit"));
        Assert.Equal("court", ValueOf(features, "appearance.hair_length"));
        Assert.DoesNotContain(features,
            feature => feature.Feature.Value is "appearance.layer.ocre"
                or "appearance.layer.collier"
                || feature.Feature.Value.Contains("barbe_",
                    StringComparison.Ordinal)
                || feature.Feature.Value.Contains("haut_",
                    StringComparison.Ordinal));
        Assert.True(HasLayer(features, "cheveux_court_boucles"));
    }
}
